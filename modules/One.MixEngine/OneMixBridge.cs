using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DynamicIsland.Services;
using System.Collections.Generic;

// Requests from One reach only this user's running Mix and only the limited mixer operations below.
internal sealed class OneMixBridge : IDisposable {
    static readonly UTF8Encoding Wire=new UTF8Encoding(false,true);
    readonly MixForm form;
    readonly Thread worker;
    readonly object gate=new object();
    readonly string name;
    readonly SecurityIdentifier user;
    NamedPipeServerStream current;
    bool stopped;

    public OneMixBridge(MixForm f,string nonce){
        form=f;
        using(var id=WindowsIdentity.GetCurrent())user=id.User;
        using(var self=Process.GetCurrentProcess())name="uvi0n.OneMix.engine.v1."+user.Value+"."+self.SessionId+"."+nonce;
        worker=new Thread(Listen){IsBackground=true,Name="One Mix bridge"};
        worker.Start();
    }
    void Listen(){
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.SetOwner(user);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(user,PipeAccessRights.FullControl,AccessControlType.Allow));
        while(true){
            NamedPipeServerStream pipe;
            lock(gate){
                if(stopped)return;
                try { current=pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,1024,8192,acl); }
                catch(IOException){return;}
                catch(UnauthorizedAccessException){return;}
            }
            try{
                pipe.WaitForConnection();
                string request=ReadRequest(pipe);
                if(request!=null){
                    var answer=new TaskCompletionSource<string>();
                    form.BeginInvoke(new Action(()=>{
                        if(!form.IsDisposed&&!form.Disposing&&!answer.Task.IsCompleted){
                            try { answer.TrySetResult(form.ReplyToOne(request)); }
                            catch { answer.TrySetResult("ERR\n"); }
                        }
                    }));
                    if(answer.Task.Wait(300)){
                        var bytes=Wire.GetBytes(answer.Task.Result);
                        if(bytes.Length<=8192)pipe.WriteAsync(bytes,0,bytes.Length).Wait(200);
                    }else answer.TrySetCanceled();
                }
            }catch(IOException){}catch(InvalidOperationException){}catch(AggregateException){}catch(DecoderFallbackException){}
            finally{
                lock(gate){if(ReferenceEquals(current,pipe))current=null;}
                pipe.Dispose();
            }
        }
    }

    static string ReadRequest(Stream pipe){
        var bytes=new byte[384];
        int count=0;
        var started=Stopwatch.StartNew();
        while(count<bytes.Length){
            int remaining=350-(int)started.ElapsedMilliseconds;
            if(remaining<=0)return null;
            var read=pipe.ReadAsync(bytes,count,bytes.Length-count);
            if(!read.Wait(remaining)||read.Result==0)return null;
            count+=read.Result;
            int newline=Array.IndexOf(bytes,(byte)10,0,count);
            if(newline>=0)return newline==count-1?Wire.GetString(bytes,0,newline):null;
        }
        return null;
    }

    public void Dispose(){
        lock(gate){
            stopped=true;
            if(current!=null)current.Dispose(); // interrupts WaitForConnection; no app action is performed here
        }
    }

    internal static bool IsAppName(string value){
        return value.Length>0&&value.Length<=100&&value.All(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'||c=='.'||c==' '||c=='+'||c=='('||c==')');
    }
}

sealed partial class MixForm {
    long oneBridgeUntil, oneLastScanAt, oneMeterUntil;
    bool OneMeterDemand {get{return NowMs()<oneMeterUntil;}}
    bool oneHasSpare;
    readonly Dictionary<string,double> oneHeadTargets=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);

    readonly Dictionary<string,int> oneObservedInputs=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,int> oneObservedGains=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);

    int OneObserveVolume(string key,int requested,int? source){
        if(!source.HasValue)return OneUpdateHeadGain(key,requested,null);
        int last, gain;
        if(source.Value>0 && oneObservedInputs.TryGetValue(key,out last) && last!=source.Value &&
            oneObservedGains.TryGetValue(key,out gain)){
            // Slot, Windows and One's music slider are ordinary source faders.
            // Keep the headphone multiplier, rather than cancelling their audible effect.
            oneHeadTargets[key]=OneVolumeCompensation.Target(source.Value,gain);
        }
        return OneTrackVolume(key,requested,source);
    }

    int OneTrackVolume(string key,int requested,int? source){
        var gain=OneUpdateHeadGain(key,requested,source);
        if(source.HasValue){
            oneObservedInputs[key]=source.Value;
            if(source.Value>0)oneObservedGains[key]=gain;
        }
        return gain;
    }

    int? OneRoutedVolume(string key,int? set=null){
        List<AppMirror> list;
        EarLease lease;
        if(!mirrors.TryGetValue(key,out list)||list.Count!=1||!leases.TryGetValue(key,out lease))return null;
        try{return WindowsMix.RoutedVolume(lease.EndpointId,key,list[0].Pid,set);}
        catch{return null;}
    }

    int OneApplyHeadGain(string key,AppMirror mirror,int requested,int? source){
        double target;
        if(!oneHeadTargets.TryGetValue(key,out target)){
            if(!source.HasValue||source.Value==0){mirror.SetPercent(0,100);return requested;}
            target=OneVolumeCompensation.Target(source.Value,requested);
            oneHeadTargets[key]=target;
        }
        if(!source.HasValue||source.Value==0){mirror.SetPercent(0,100);return requested;}
        var effective=OneVolumeCompensation.Gain(source.Value,target);
        mirror.SetPercent(effective,100);
        return effective;
    }

    int OneUpdateHeadGain(string key,int requested,int? source){
        List<AppMirror> list;
        return mirrors.TryGetValue(key,out list)&&list.Count==1
            ? OneApplyHeadGain(key,list[0],requested,source) : requested;
    }
    internal bool OneEngineHasWork { get {return OneBridgeDemand || BranchCount()>0;} }
    bool OneBridgeDemand { get {return NowMs()<oneBridgeUntil;} }

    static string OneProcessName(AppSource row){return Path.GetFileNameWithoutExtension(row.Path)??"";}

    internal string ReplyToOne(string request){
        if(preview||appTimer==null)return "ERR\n";
        if(request=="LIST"||request=="LIST\tMETER"){
            if(request.EndsWith("METER",StringComparison.Ordinal))oneMeterUntil=NowMs()+3800;
            else oneMeterUntil=0;
            long now=NowMs();
            oneBridgeUntil=now+3800;
            if(!appTimer.Enabled)appTimer.Start();
            if(now-oneLastScanAt>=1500){
                oneLastScanAt=now;
                RefreshApps();
                oneHasSpare=false;
                if(Id(ears)!="")try{
                    using(var devices=new NAudio.CoreAudioApi.MMDeviceEnumerator()){
                        string packed;
                        oneHasSpare=EarLease.SpareName(devices,Id(ears),out packed)!=null;
                    }
                }catch{}
            }
            var reply=new StringBuilder("OK\n");
            int replyBytes=3;
            bool headphonesReady=route==null&&Id(ears)!="";
            foreach(var group in appData.Where(x=>!String.IsNullOrEmpty(x.Path)&&OneMixBridge.IsAppName(OneProcessName(x)))
                .GroupBy(OneProcessName,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()==1)
                .OrderByDescending(g=>mirrors.ContainsKey(g.First().Key)||pendingSplits.ContainsKey(g.First().Key)).Take(45)){
                // More than one executable path with the same basename cannot be safely mapped to a One row.

                var row=group.First();
                bool active=mirrors.ContainsKey(row.Key);
                PendingSplit pending;
                bool pendingEar=pendingSplits.TryGetValue(row.Key,out pending)&&pending.WantHead;
                bool can=headphonesReady&&row.CanAdjust&&(active||pendingEar||(oneHasSpare&&row.Active&&row.Pids.Length==1));
                int level;
                if(pendingEar)level=pending.Ear;
                else if(!earLevels.TryGetValue(row.Key,out level))level=SavedLevel(row,true);
                int? desk=active?OneRoutedVolume(row.Key):(int?)null;
                if(active)level=OneObserveVolume(row.Key,level,desk);
                int flags=(can?1:0)|(active||pendingEar?2:0)|(pendingEar?4:0)|(row.CanAdjust?8:0)|(OneMeterDemand&&row.Signal?16:0);
                string line=group.Key+"\t"+level.ToString(CultureInfo.InvariantCulture)+"\t"+
                    flags.ToString(CultureInfo.InvariantCulture)+"\t"+(desk.HasValue?desk.Value.ToString(CultureInfo.InvariantCulture):"-")+"\n";
                int lineBytes=Encoding.UTF8.GetByteCount(line);
                if(replyBytes+lineBytes>8192)break;
                reply.Append(line);
                replyBytes+=lineBytes;
            }
            return reply.ToString();
        }

        string[] fields=request.Split('\t');
        int percent;
        if(fields.Length!=3||!OneMixBridge.IsAppName(fields[1])||
            !int.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out percent)||percent<0||percent>MixSlider.MaxPercent)
            return "ERR\n";
        if(!OneBridgeDemand||route!=null)return "ERR\n";
        var rows=appData.Where(x=>x.CanAdjust&&String.Equals(OneProcessName(x),fields[1],StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if(rows.Length!=1)return "ERR\n";
        var target=rows[0];
        if(fields[0]=="HEAD"){
            PendingSplit pending;
            if(Id(ears)==""||!(mirrors.ContainsKey(target.Key)||
                (pendingSplits.TryGetValue(target.Key,out pending)&&pending.WantHead)||
                (oneHasSpare&&target.Active&&target.Pids.Length==1)))return "ERR\n";
            if(mirrors.ContainsKey(target.Key)){
                var input=OneRoutedVolume(target.Key);
                if(!input.HasValue||input.Value==0)return "ERR\n";
                oneHeadTargets[target.Key]=OneVolumeCompensation.Target(input.Value,percent);
            }
            SetEar(target,percent);
            return "OK\n";
        }
        if(fields[0]=="PC"&&percent<=100){
            // Adjust only the original Windows session on the leased source endpoint. No PC mirror.
            var previous=OneRoutedVolume(target.Key);
            if(!previous.HasValue)return "ERR\n";
            int requested;
            bool matched=earLevels.TryGetValue(target.Key,out requested);
            if(matched){
                OneObserveVolume(target.Key,requested,previous);
                // Lower the private gain before raising the Windows source, to avoid a loud transient.
                if(percent>previous.Value&&oneHeadTargets.ContainsKey(target.Key))
                    OneUpdateHeadGain(target.Key,requested,percent);
            }
            var input=OneRoutedVolume(target.Key,percent);
            if(matched)OneTrackVolume(target.Key,requested,input??previous);
            if(!input.HasValue)return "ERR\n";
            return "OK\n";
        }
        return "ERR\n";
    }
}

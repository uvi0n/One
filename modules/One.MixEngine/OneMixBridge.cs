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
    long oneBridgeUntil, oneLastScanAt;
    bool oneHasSpare;
    internal bool OneEngineHasWork { get {return OneBridgeDemand || BranchCount()>0;} }
    bool OneBridgeDemand { get {return NowMs()<oneBridgeUntil;} }

    static string OneProcessName(AppSource row){return Path.GetFileNameWithoutExtension(row.Path)??"";}

    internal string ReplyToOne(string request){
        if(preview||appTimer==null)return "ERR\n";
        if(request=="LIST"){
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
                int desk=-1;
                bool pc=winBoosts.ContainsKey(row.Key)&&winLevels.TryGetValue(row.Key,out desk);
                if(!pc)desk=-1;
                int flags=(can?1:0)|(active||pendingEar?2:0)|(pendingEar?4:0);
                string line=group.Key+"\t"+level.ToString(CultureInfo.InvariantCulture)+"\t"+
                    flags.ToString(CultureInfo.InvariantCulture)+"\t"+(pc?desk.ToString(CultureInfo.InvariantCulture):"-")+"\n";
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
            !int.TryParse(fields[2],NumberStyles.None,CultureInfo.InvariantCulture,out percent)||percent<0||percent>100)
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
            SetEar(target,percent);
            return "OK\n";
        }
        if(fields[0]=="PC"&&mirrors.ContainsKey(target.Key)&&winBoosts.ContainsKey(target.Key)&&AllowAppCopy(target,false)){
            // Never make a second PC copy here: this control can only adjust an existing independent branch.
            SetBranch(target,percent,false);
            return "OK\n";
        }
        return "ERR\n";
    }
}

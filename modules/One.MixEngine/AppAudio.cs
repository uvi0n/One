
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

sealed class AppSource {
    public readonly string Key,Name,Path;
    public readonly uint[] Pids;
    public readonly int Volume;
    public readonly bool OnHeadphones,SystemSounds,OnBoostOutput,Active,Signal;
    public bool CanAdjust {get{return !SystemSounds&&!String.IsNullOrEmpty(Path);}}
    public AppSource(string key,string name,string path,uint[] p,int volume,bool hp,bool sys,bool boost=false,bool active=false,bool signal=false){
        Key=key;Name=name;Path=path;Pids=p;Volume=volume;OnHeadphones=hp;SystemSounds=sys;OnBoostOutput=boost;Active=active;Signal=signal;
    }
}
static class WindowsMix {
    sealed class Sample {
        public AudioSessionControl Control; public string Device,Key,Name,Path; public uint Pid;public bool SystemSounds,Active;
    }
    static string Nice(string exe){switch(exe.ToLowerInvariant()){
        case "spotify":return "Spotify";case "brave":return "Brave";case "chrome":return "Google Chrome";case "msedge":return "Microsoft Edge";
        case "discord":return "Discord";case "dota2":return "Dota 2";case "firefox":return "Firefox";case "steam":return "Steam";
        default:return exe;
    }}
    static void Walk(Action<Sample> read){
        using(var en=new MMDeviceEnumerator()){
            foreach(var d in en.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))using(d){
                try{
                    var id=d.ID;var sessions=d.AudioSessionManager.Sessions;
                    for(int i=0;i<Math.Min(256,sessions.Count);i++)using(var sess=sessions[i]){
                        try{
                            if((int)sess.State==2)continue;
                            bool sys=sess.IsSystemSoundsSession;
                            uint pid=sess.GetProcessID;
                            if(!sys&&(pid==0||pid==(uint)self))continue;
                            string file=null,name="Системные звуки";
                            if(!sys){
                                using(var p=Process.GetProcessById((int)pid)){
                                    try{file=p.MainModule.FileName;}catch{}
                                    if(String.Equals(p.ProcessName,"Mix.Demo",StringComparison.OrdinalIgnoreCase)||String.Equals(p.ProcessName,"Mix",StringComparison.OrdinalIgnoreCase))continue;
                                    name=Nice(p.ProcessName);
                                }
                            }
                            var key=sys?"@system":(file??"@"+pid);
                            read(new Sample{Control=sess,Device=id,Pid=pid,Key=key,Name=name,Path=file,SystemSounds=sys,Active=(int)sess.State==1});
                        }catch{}
                    }
                }catch{}
            }
        }
    }
    static readonly int self=Process.GetCurrentProcess().Id;
    public static AppSource[] Scan(string headphones,string boost=null,bool meter=false){
        var rows=new List<AppSource>();
        Walk(s=>{
            var v=s.Control.SimpleAudioVolume;
            bool signal=s.Active;
            if(meter&&s.Active){
                try{signal=s.Control.AudioMeterInformation.MasterPeakValue>0.00015f;}
                catch{signal=s.Active;}
            }
            rows.Add(new AppSource(s.Key,s.Name,s.Path,new[]{s.Pid},(int)Math.Round((v.Mute?0:v.Volume)*100),s.Device==headphones,s.SystemSounds,s.Device==boost&&s.Active,s.Active,signal));
        });
        return rows.GroupBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).Select(g=>{
            var a=g.First();
            return new AppSource(a.Key,a.Name,a.Path,g.SelectMany(x=>x.Pids).Distinct().ToArray(),g.Max(x=>x.Volume),g.Any(x=>x.OnHeadphones),a.SystemSounds,g.Any(x=>x.OnBoostOutput),g.Any(x=>x.Active),g.Any(x=>x.Signal));
        }).OrderByDescending(x=>x.SystemSounds).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).Take(45).ToArray();
    }
    public static string Friendly(MMDevice d){try{return d.FriendlyName;}catch{return "";}}
    public static bool ActiveOn(uint pid,string endpoint){
        bool active=false;Walk(s=>{if(s.Pid==pid&&s.Device==endpoint&&s.Active)active=true;});return active;
    }
    internal static uint[] ActiveSpotifyPids(string target,out bool routeInUse){
        var ids=new HashSet<uint>();bool occupied=false;
        Walk(s=>{
            if(!s.Active||String.IsNullOrEmpty(s.Path)||
               !String.Equals(Path.GetFileName(s.Path),"Spotify.exe",StringComparison.OrdinalIgnoreCase))return;
            ids.Add(s.Pid);if(String.Equals(s.Device,target,StringComparison.OrdinalIgnoreCase))occupied=true;
        });
        routeInUse=occupied;return ids.ToArray();
    }
    public static uint[] ActivePids(string key){
        var ids=new HashSet<uint>();Walk(s=>{if(s.Active&&!s.SystemSounds&&s.Key==key)ids.Add(s.Pid);});return ids.ToArray();
    }
    internal static int? RoutedVolume(string endpoint,string path,uint pid,int? set=null){
        if(String.IsNullOrEmpty(endpoint)||String.IsNullOrEmpty(path)||pid==0)return null;
        int? applied=null;
        using(var en=new MMDeviceEnumerator())
        using(var device=en.GetDevice(endpoint)){
            var sessions=device.AudioSessionManager.Sessions;
            for(int i=0;i<Math.Min(256,sessions.Count);i++) using(var session=sessions[i]){
                try{
                    if((int)session.State!=1||session.IsSystemSoundsSession||session.GetProcessID!=pid)continue;
                    using(var process=Process.GetProcessById((int)pid))
                        if(!String.Equals(process.MainModule.FileName,path,StringComparison.OrdinalIgnoreCase))continue;
                    var volume=session.SimpleAudioVolume;
                    if(set.HasValue){
                        volume.Volume=Math.Min(100,Math.Max(0,set.Value))/100f;
                        if(set.Value>0&&volume.Mute)volume.Mute=false;
                    }
                    int v=volume.Mute?0:(int)Math.Round(volume.Volume*100);
                    applied=Math.Max(applied??0,v);
                }catch{}
            }
        }
        return applied;
    }
    public static void Set(string key,int value){
        value=Math.Min(100,Math.Max(0,value));
        Walk(s=>{
            if(!String.Equals(s.Key,key,StringComparison.OrdinalIgnoreCase))return;
            var vol=s.Control.SimpleAudioVolume;
            vol.Volume=value/100f;if(value>0&&vol.Mute)vol.Mute=false;
        });
    }
}
[ComImport,Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ActivateOp {[PreserveSig]int GetActivateResult(out int result,out IntPtr client);}
[ComVisible(true),Guid("41D949AB-9862-444A-80F6-C261334DA5EB"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ActivateDone {[PreserveSig]int ActivateCompleted(IntPtr operation);}
[ComVisible(true),Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface AgileAudio {}
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class CaptureActivated:ActivateDone,AgileAudio{
    internal readonly ManualResetEvent Ready=new ManualResetEvent(false);
    internal int Error;
    internal IntPtr Client;
    internal volatile bool Abandoned;
    readonly object gate=new object();
    internal IntPtr Take(){lock(gate){var p=Client;Client=IntPtr.Zero;return p;}}
    internal void Discard(){lock(gate){Abandoned=true;if(Client!=IntPtr.Zero){Marshal.Release(Client);Client=IntPtr.Zero;}}}
    public int ActivateCompleted(IntPtr operation){
        object obj=null;
        try{
            obj=Marshal.GetObjectForIUnknown(operation);
            int r;
            IntPtr client;
            int hr=((ActivateOp)obj).GetActivateResult(out r,out client);
            Error=hr<0?hr:r;
            lock(gate){if(Abandoned){if(client!=IntPtr.Zero)Marshal.Release(client);}else Client=client;}
        }catch(Exception e){Error=Marshal.GetHRForException(e);}
        finally{if(obj!=null&&Marshal.IsComObject(obj))Marshal.ReleaseComObject(obj);try{Ready.Set();}catch(ObjectDisposedException){}}
        return 0;
    }
}
[ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ProcessAudioClient{
    [PreserveSig]int Initialize(int mode,uint flags,long duration,long periodicity,ref PcmFormat format,IntPtr session);
    [PreserveSig]int GetBufferSize(out uint frames);
    [PreserveSig]int GetStreamLatency(out long time);
    [PreserveSig]int GetCurrentPadding(out uint frames);
    [PreserveSig]int IsFormatSupported(int mode,IntPtr format,out IntPtr closest);
    [PreserveSig]int GetMixFormat(out IntPtr format);
    [PreserveSig]int GetDevicePeriod(out long normal,out long min);
    [PreserveSig]int Start();
    [PreserveSig]int Stop();
    [PreserveSig]int Reset();
    [PreserveSig]int SetEventHandle(IntPtr handle);
    [PreserveSig]int GetService(ref Guid iid,out IntPtr service);
}
[ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ProcessCaptureClient{
    [PreserveSig]int GetBuffer(out IntPtr data,out uint frames,out uint flags,out ulong position,out ulong clock);
    [PreserveSig]int ReleaseBuffer(uint frames);
    [PreserveSig]int GetNextPacketSize(out uint frames);
}
[StructLayout(LayoutKind.Sequential,Pack=2)]
struct PcmFormat{
    public short Format,Channels;public int Rate,BytesPerSecond;public short Align,Bits,Extra;
    public static PcmFormat Default{get{return new PcmFormat{Format=1,Channels=2,Rate=44100,BytesPerSecond=176400,Align=4,Bits=16};}}
}
// Peak of each independent, processed PCM branch; not a reading from the sound device.
sealed class BranchPeak{
    long packed;
    public void Observe(float amplitude,int now){
        int next=(int)(Math.Min(1f,Math.Max(0f,amplitude))*1000f+.5f);
        while(true){
            long old=Interlocked.Read(ref packed);
            // Keep the strongest peak for a short display window. A newer quieter
            // packet cannot extend the hold of an older peak.
            if(old!=0&&unchecked(now-(int)(old>>32))<110&&next<=(int)old)return;
            long update=((long)now<<32)|(uint)next;
            if(Interlocked.CompareExchange(ref packed,update,old)==old)return;
        }
    }
    public int Read(int now){
        long snapshot=Interlocked.Read(ref packed);
        int age=unchecked(now-(int)(snapshot>>32));
        return age>=0&&age<250?(int)snapshot:0;
    }
}
sealed class AppMirror:IDisposable{
    readonly Thread worker;
    readonly ManualResetEvent stop=new ManualResetEvent(false), ready=new ManualResetEvent(false);
    readonly string target;
    readonly uint pid;
    volatile float gain;
    volatile bool disposed;
    volatile bool started;
    readonly BranchPeak outputPeak=new BranchPeak();
    public int Peak(int now){return started&&!disposed&&Problem==null?outputPeak.Read(now):-1;}
    long frames, signalFrames, rawSignalFrames;
    public long RawSignalFrames{get{return Interlocked.Read(ref rawSignalFrames);}}
    public bool WaitForInput(long prior,int ms,Func<bool> cancel){
        var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<ms&&!cancel()&&Problem==null){if(RawSignalFrames>prior)return true;Thread.Sleep(30);}
        return false;
    }
    public long SignalFrames{get{return Interlocked.Read(ref signalFrames);}}
    public long Frames{get{return Interlocked.Read(ref frames);}}
    public volatile string Problem;
    public uint Pid{get{return pid;}}
    public AppMirror(uint source,string endpoint,int db){
        if(source==0||source==(uint)Process.GetCurrentProcess().Id)throw new InvalidOperationException("Нельзя воспроизводить Mix в Mix.");
        target=endpoint;pid=source;Set(db);
        worker=new Thread(Run){IsBackground=true,Name="Mix · app audio"};
        worker.SetApartmentState(ApartmentState.MTA);worker.Start();
    }
    public void Set(int db,int windowsLevel=100){gain=db<=-36||windowsLevel<=0?0:Math.Min(16f,DSP.Gain(Math.Max(-36,Math.Min(12,db)))/(Math.Min(100,windowsLevel)/100f));}
    public static float PercentGain(int percent,int inputLevel){
        return percent<=0||inputLevel<=0?0:Math.Min(16f,Math.Min(MixSlider.MaxPercent,percent)/(float)Math.Min(100,inputLevel));
    }
    public void SetPercent(int percent,int inputLevel){gain=PercentGain(percent,inputLevel);}
    public bool WaitReady(int ms){return ready.WaitOne(ms)&&Problem==null;}
    [DllImport("Mmdevapi.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)]string device,ref Guid iid,IntPtr prop,ActivateDone callback,out IntPtr op);
    static void Check(int hr){if(hr<0)Marshal.ThrowExceptionForHR(hr);}
    ProcessAudioClient Activate(){
        var iid=new Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
        IntPtr blob=Marshal.AllocHGlobal(12), prop=Marshal.AllocHGlobal(24), op=IntPtr.Zero;
        var callback=new CaptureActivated();
        try{
            for(int i=0;i<24;i+=4)Marshal.WriteInt32(prop,i,0);
            Marshal.WriteInt32(blob,0,1);Marshal.WriteInt32(blob,4,(int)pid);Marshal.WriteInt32(blob,8,0);
            Marshal.WriteInt16(prop,0,65);Marshal.WriteInt32(prop,8,12);Marshal.WriteIntPtr(prop,16,blob);
            Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback",ref iid,prop,callback,out op));
            int k=WaitHandle.WaitAny(new WaitHandle[]{callback.Ready,stop},3500);
            if(k!=0){callback.Discard();throw new TimeoutException("Windows не открыл аудиосеанс приложения.");}
            Check(callback.Error);var client=callback.Take();if(client==IntPtr.Zero)throw new InvalidOperationException("Windows не вернул аудиосеанс.");
            try{return (ProcessAudioClient)Marshal.GetObjectForIUnknown(client);}finally{Marshal.Release(client);}
        }finally{
            callback.Discard();
            if(op!=IntPtr.Zero)Marshal.Release(op);
            Marshal.FreeHGlobal(prop);Marshal.FreeHGlobal(blob);
            callback.Ready.Dispose();
        }
    }
    void Run(){
        ProcessAudioClient client=null;ProcessCaptureClient capture=null;
        try{
            using(var signal=new AutoResetEvent(false))
            using(var en=new MMDeviceEnumerator())
            using(var device=en.GetDevice(target)){
                client=Activate();var pcm=PcmFormat.Default;
                Check(client.Initialize(0,0x00060000,0,0,ref pcm,IntPtr.Zero));
                Check(client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle()));
                var iid=new Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317");IntPtr raw;
                Check(client.GetService(ref iid,out raw));
                try{capture=(ProcessCaptureClient)Marshal.GetObjectForIUnknown(raw);}finally{Marshal.Release(raw);}
                var f=WaveFormat.CreateIeeeFloatWaveFormat(44100,2);
                var queue=new BufferedWaveProvider(f){BufferDuration=TimeSpan.FromMilliseconds(225),DiscardOnBufferOverflow=true,ReadFully=true};
                using(var output=new WasapiOut(device,AudioClientShareMode.Shared,true,60)){
                    output.PlaybackStopped+=(sender,args)=>{if(!disposed){Problem=args.Exception?.Message??"Вывод в наушники остановился.";stop.Set();}};
                    output.Init(queue);output.Play();Check(client.Start());started=true;ready.Set();
                    var waits=new WaitHandle[]{stop,signal};
                    short[] input=new short[0];float[] lut=new float[0];byte[] bytes=new byte[0];float ramp=0;
                    while(true){
                        var eventId=WaitHandle.WaitAny(waits,1000);if(eventId==0)break;if(eventId==WaitHandle.WaitTimeout)continue;
                        uint n=0;Check(capture.GetNextPacketSize(out n));
                        while(n>0&&!disposed){
                            IntPtr ptr;uint count,flags;ulong pos,t;Check(capture.GetBuffer(out ptr,out count,out flags,out pos,out t));
                            try{
                                if(count<=44100&&count>0){
                                    int samples=(int)count*2;
                                    if(input.Length<samples){input=new short[samples];lut=new float[samples];bytes=new byte[samples*4];}
                                    float peak=0f;
                                    if((flags&2)!=0||ptr==IntPtr.Zero)Array.Clear(lut,0,samples);
                                    else{
                                        Marshal.Copy(ptr,input,0,samples);float level=gain;bool hasInput=false;
                                        for(int i=0;i<samples;i++){
                                            if(Math.Abs((int)input[i])>5)hasInput=true;
                                            if((i&1)==0)ramp+=(level-ramp)*.00072f;
                                            float sample=lut[i]=DSP.Level(input[i]/32768f,ramp);
                                            float magnitude=Math.Abs(sample);if(magnitude>peak)peak=magnitude;
                                        }
                                        if(hasInput)Interlocked.Add(ref rawSignalFrames,count);
                                        if(peak>.0001f)Interlocked.Add(ref signalFrames,count);
                                    }
                                    Buffer.BlockCopy(lut,0,bytes,0,samples*4);
                                    if(queue.BufferedBytes>f.AverageBytesPerSecond/6)queue.ClearBuffer();
                                    queue.AddSamples(bytes,0,samples*4);outputPeak.Observe(peak,Environment.TickCount);Interlocked.Add(ref frames,count);
                                }
                            }finally{Check(capture.ReleaseBuffer(count));}
                            Check(capture.GetNextPacketSize(out n));
                        }
                    }
                    client.Stop();
                }
            }
        }catch(Exception e){if(!disposed)Problem=e.Message;}
        finally{
            started=false;
            if(capture!=null&&Marshal.IsComObject(capture))Marshal.ReleaseComObject(capture);
            if(client!=null&&Marshal.IsComObject(client))Marshal.ReleaseComObject(client);
            try{ready.Set();}catch(ObjectDisposedException){}
        }
    }
    public void Dispose(){
        if(disposed)return;disposed=true;stop.Set();
        if(worker.Join(4000)){stop.Dispose();ready.Dispose();}
    }
}







using System;
using System.Runtime.InteropServices;
internal static class PerAppPolicy {
  [DllImport("combase.dll")] static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string s,int size,out IntPtr p);
  [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr p);
  [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr p,out int n);
  [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr s,ref Guid iid,out IntPtr factory);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Setter(IntPtr p,uint proc,int flow,int role,IntPtr id);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Getter(IntPtr p,uint proc,int flow,int role,out IntPtr id);
  static IntPtr H(string s){ IntPtr h=IntPtr.Zero; if(!String.IsNullOrEmpty(s)) Marshal.ThrowExceptionForHR(WindowsCreateString(s,s.Length,out h)); return h; }
  static IntPtr Factory(){var n=H("Windows.Media.Internal.AudioPolicyConfig");try{var id=new Guid("ab3d4648-e242-459f-b02f-541c70306324");IntPtr f;Marshal.ThrowExceptionForHR(RoGetActivationFactory(n,ref id,out f));return f;}finally{WindowsDeleteString(n);} }
  static IntPtr Slot(IntPtr p,int n){return Marshal.ReadIntPtr(Marshal.ReadIntPtr(p),n*IntPtr.Size);}
  public static string Get(uint pid,int role){var f=Factory();IntPtr h=IntPtr.Zero;try{var g=(Getter)Marshal.GetDelegateForFunctionPointer(Slot(f,26),typeof(Getter));int hr=g(f,pid,0,role,out h);if(hr==unchecked((int)0x80070490))return null;Marshal.ThrowExceptionForHR(hr);if(h==IntPtr.Zero)return null;int n;return Marshal.PtrToStringUni(WindowsGetStringRawBuffer(h,out n),n);}finally{WindowsDeleteString(h);Marshal.Release(f);}}
  public static void Set(uint pid,int role,string id){var f=Factory();var h=H(id);try{var s=(Setter)Marshal.GetDelegateForFunctionPointer(Slot(f,25),typeof(Setter));Marshal.ThrowExceptionForHR(s(f,pid,0,role,h));}finally{WindowsDeleteString(h);Marshal.Release(f);}}
}


internal sealed class EarLease : System.IDisposable {
 readonly string key, destination;
 readonly uint pid;
 readonly string[] before;
 readonly System.Threading.EventWaitHandle stop;
 readonly System.Diagnostics.Process guard;
 readonly RouteTicket ticket;
 bool disposed;
 static string Id(NAudio.CoreAudioApi.MMDevice d){return @"\\?\SWD#MMDEVAPI#"+d.ID+"#{e6327cad-dcec-4949-ae8a-991e976a79d2}";}
 public static string SpareName(NAudio.CoreAudioApi.MMDeviceEnumerator e,string hp,out string packed){
  packed=null;var reserved=new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);reserved.Add(hp);
  foreach(NAudio.CoreAudioApi.Role r in System.Enum.GetValues(typeof(NAudio.CoreAudioApi.Role))){
   if(e.HasDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render,r)){
    using(var d=e.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render,r))reserved.Add(d.ID);
   }
  }
  foreach(var ep in e.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render,NAudio.CoreAudioApi.DeviceState.Active))using(ep){
   var name=WindowsMix.Friendly(ep);
   if(name.StartsWith("Realtek Digital Output",System.StringComparison.OrdinalIgnoreCase)&&!reserved.Contains(ep.ID)){packed=Id(ep);return name;}
  }
  return null;
 }
 public EarLease(uint p,string keyPath,string hp) {
  pid=p;key=keyPath;
  using(var e=new NAudio.CoreAudioApi.MMDeviceEnumerator()){
   string packed;if(SpareName(e,hp,out packed)==null)throw new System.InvalidOperationException("Для разделения нужен свободный Realtek Digital Output. Не назначай его основным в Windows.");
   destination=packed;
  }
  using(var gate=RouteTicket.Lock()){
   RouteTicket.RecoverOrphans(key,pid);
   before=new[]{PerAppPolicy.Get(pid,0),PerAppPolicy.Get(pid,1)};
   if(System.Array.Exists(before,x=>string.Equals(x,destination,System.StringComparison.OrdinalIgnoreCase)))throw new System.InvalidOperationException("Приложение уже использует запасной выход.");
   ticket=RouteTicket.Save(key,destination,before);
  }
  string token="Local\\Mix.Route."+ticket.Token;
  try{
   stop=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,token+".stop");
   using(var ok=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,token+".ready")){
    using(var parent=System.Diagnostics.Process.GetCurrentProcess()){
     var psi=new System.Diagnostics.ProcessStartInfo(parent.MainModule.FileName,"--restore-route "+parent.Id+" "+pid+" "+token+" "+ticket.Token){UseShellExecute=false,CreateNoWindow=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden};
     guard=System.Diagnostics.Process.Start(psi);
    }
    if(!ok.WaitOne(1200))throw new System.InvalidOperationException("Не запустилась защита возврата звука.");
    using(var gate=RouteTicket.Lock()){
     for(int r=0;r<2;r++)PerAppPolicy.Set(pid,r,destination);
     for(int r=0;r<2;r++)if(!Same(PerAppPolicy.Get(pid,r),destination))throw new System.InvalidOperationException("Windows не применила отдельный выход.");
    }
   }
  }catch{Dispose();throw;}
 }
 internal string EndpointId {
  get { string raw=destination.Substring(@"\\?\SWD#MMDEVAPI#".Length); return raw.Substring(0,raw.LastIndexOf('#')); }
 }
 public bool WaitAlternate(uint p, string hp, System.Func<bool> cancelled) {
  string raw=EndpointId;
  for(int tries=0;tries<18&&!cancelled();tries++){
   if(WindowsMix.ActiveOn(p,raw)&&!WindowsMix.ActiveOn(p,hp))return true;
   System.Threading.Thread.Sleep(120);
  }
  return false;
 }
 static bool Same(string x,string y){return string.Equals(x??"",y??"",System.StringComparison.OrdinalIgnoreCase);}
 public void Dispose(){
  if(disposed)return;disposed=true;
  try{using(var gate=RouteTicket.Lock()){ticket.TryRestore(pid);}}catch{}
  finally{if(stop!=null){stop.Set();stop.Dispose();}if(guard!=null)guard.Dispose();}
 }
 public static void RestorePreviousRun(){
  try{using(var gate=RouteTicket.Lock()){RouteTicket.RecoverOrphans();}}catch{}
 }
 public static int Watch(string[] a){
  try{
   if(a[3]!="Local\\Mix.Route."+a[4])return 2;
   var ticket=RouteTicket.Read(a[4]);
   if(ticket==null)return 2;
   uint pid=uint.Parse(a[2]);
   using(var parent=System.Diagnostics.Process.GetProcessById(int.Parse(a[1])))
   using(var stop=System.Threading.EventWaitHandle.OpenExisting(a[3]+".stop"))
   using(var ok=System.Threading.EventWaitHandle.OpenExisting(a[3]+".ready")){
    if(!ticket.OwnedBy(parent))return 2;
    ok.Set();
    while(!stop.WaitOne(200)&&!parent.HasExited){}
    for(int i=0;i<8;i++){
     using(var gate=RouteTicket.Lock()){if(ticket.TryRestore(pid))return 0;}
     System.Threading.Thread.Sleep(250);
    }
   }
   return 0; // the journal remains for the next run / next process
  }catch{return 3;}
 }

 // The helper and the engine serialize ownership. A helper from a previous run can
 // never restore over a newer lease: the old record is retired before a new one is made.
 sealed class RouteTicket {
  static readonly string Root=System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),"DynamicIsland","OneAudio","RouteRecovery");
  internal readonly string Token, Key, Dest;
  readonly string[] Old;
  readonly int owner;
  readonly long ownerStart;
  RouteTicket(string t,string k,string d,string[] o,int p,long start){Token=t;Key=k;Dest=d;Old=o;owner=p;ownerStart=start;}
  string FileName{get{return System.IO.Path.Combine(Root,Token+".lease");}}
  static string Enc(string s){return System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s??""));}
  static string Dec(string s){return System.Text.Encoding.UTF8.GetString(System.Convert.FromBase64String(s));}
  sealed class Gate:System.IDisposable {
   readonly System.Threading.Mutex mutex=new System.Threading.Mutex(false,@"Local\uvi0n.OneMix.RouteRecovery");
   public Gate(){
    try{if(!mutex.WaitOne(2000)){mutex.Dispose();throw new System.TimeoutException();}}
    catch(System.Threading.AbandonedMutexException){}
   }
   public void Dispose(){mutex.ReleaseMutex();mutex.Dispose();}
  }
  internal static System.IDisposable Lock(){return new Gate();}
  internal bool OwnedBy(System.Diagnostics.Process p){
   try{return !p.HasExited&&p.Id==owner&&p.StartTime.ToUniversalTime().Ticks==ownerStart;}catch{return false;}
  }
  bool IsOwnerAlive(){
   try{using(var p=System.Diagnostics.Process.GetProcessById(owner))return OwnedBy(p);}catch{return false;}
  }
  internal static RouteTicket Save(string path,string dst,string[] old){
   System.IO.Directory.CreateDirectory(Root);
   using(var self=System.Diagnostics.Process.GetCurrentProcess()){
    var result=new RouteTicket(System.Guid.NewGuid().ToString("N"),path,dst,old,self.Id,self.StartTime.ToUniversalTime().Ticks);
    string temporary=result.FileName+".writing";
    try{
     var lines=new[]{"OneMixRoute1",result.owner.ToString(System.Globalization.CultureInfo.InvariantCulture),result.ownerStart.ToString(System.Globalization.CultureInfo.InvariantCulture),Enc(path),Enc(dst),Enc(old[0]),Enc(old[1])};
     using(var file=new System.IO.FileStream(temporary,System.IO.FileMode.CreateNew,System.IO.FileAccess.Write,System.IO.FileShare.None))
     using(var writer=new System.IO.StreamWriter(file,new System.Text.UTF8Encoding(false),1024,true)){
      foreach(var line in lines)writer.WriteLine(line);writer.Flush();file.Flush(true);
     }
     System.IO.File.Move(temporary,result.FileName);
    }finally{if(System.IO.File.Exists(temporary))System.IO.File.Delete(temporary);}
    return result;
   }
  }
  internal static RouteTicket Read(string token){
   try{
    System.Guid id;if(!System.Guid.TryParseExact(token,"N",out id))return null;
    string file=System.IO.Path.Combine(Root,token+".lease");
    var info=new System.IO.FileInfo(file);if(!info.Exists||info.Length>8192)return null;
    var lines=System.IO.File.ReadAllLines(file,System.Text.Encoding.UTF8);
    int pid;long ticks;
    if(lines.Length!=7||lines[0]!="OneMixRoute1"||!int.TryParse(lines[1],out pid)||pid<=0||!long.TryParse(lines[2],out ticks))return null;
    string path=Dec(lines[3]), dst=Dec(lines[4]);
    if(path.Length<4||path[1]!=':'||path[2]!='\\'||!path.EndsWith(".exe",System.StringComparison.OrdinalIgnoreCase)||!dst.StartsWith(@"\\?\SWD#MMDEVAPI#",System.StringComparison.OrdinalIgnoreCase))return null;
    return new RouteTicket(token,path,dst,new[]{Dec(lines[5]),Dec(lines[6])},pid,ticks);
   }catch{return null;}
  }
  internal static void RecoverOrphans(string path=null,uint preferred=0){
   if(!System.IO.Directory.Exists(Root))return;
   foreach(string file in System.IO.Directory.EnumerateFiles(Root,"*.lease")){
    var record=Read(System.IO.Path.GetFileNameWithoutExtension(file));
    if(record==null||record.IsOwnerAlive()||path!=null&&!Same(record.Key,path))continue;
    bool ok=record.TryRestore(preferred);
    if(!ok&&path!=null)throw new System.InvalidOperationException("Нужно сначала вернуть прежний выход этого приложения.");
   }
  }
  internal bool TryRestore(uint preferred){
   if(!System.IO.File.Exists(FileName))return true;
   bool matched=false, ok=true;
   // Prefer the process that owned the audio session. If it restarted before
   // restoration, the API can still resolve the app's persisted route using a new PID.
   if(preferred!=0)using(var exact=GetProcess(preferred)){
    if(IsApp(exact,Key)){matched=true;ok=TryRoles(exact);}
   }
   if(!matched){
    foreach(var p in System.Diagnostics.Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(Key)))using(p){
     if(!IsApp(p,Key))continue;matched=true;ok &= TryRoles(p);
    }
   }
   if(!matched||!ok)return false;
   System.IO.File.Delete(FileName);return true;
  }
  bool TryRoles(System.Diagnostics.Process p){
   return DynamicIsland.Services.OneMixRoutePolicy.Restore(Dest,Old,r=>PerAppPolicy.Get((uint)p.Id,r),(r,id)=>PerAppPolicy.Set((uint)p.Id,r,id));
  }
  static System.Diagnostics.Process GetProcess(uint pid){try{return System.Diagnostics.Process.GetProcessById((int)pid);}catch{return null;}}
  static bool IsApp(System.Diagnostics.Process p,string file){
   try{return p!=null&&!p.HasExited&&Same(p.MainModule.FileName,file);}catch{return false;}
  }
 }
}

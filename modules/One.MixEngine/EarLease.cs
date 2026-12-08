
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
  before=new[]{PerAppPolicy.Get(pid,0),PerAppPolicy.Get(pid,1)};
  if(System.Array.Exists(before,x=>string.Equals(x,destination,System.StringComparison.OrdinalIgnoreCase)))throw new System.InvalidOperationException("Приложение уже использует запасной выход.");
  string token="Local\\Mix.Route."+System.Guid.NewGuid().ToString("N");
  stop=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,token+".stop");
  try{
   using(var ok=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,token+".ready")){
    string data=System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",key,destination,before[0]??"",before[1]??"")));
    using(var parent=System.Diagnostics.Process.GetCurrentProcess()){
     var psi=new System.Diagnostics.ProcessStartInfo(parent.MainModule.FileName,"--restore-route "+parent.Id+" "+pid+" "+token+" "+data){UseShellExecute=false,CreateNoWindow=true,WindowStyle=System.Diagnostics.ProcessWindowStyle.Hidden};
     guard=System.Diagnostics.Process.Start(psi);
    }
    if(!ok.WaitOne(1200))throw new System.InvalidOperationException("Не запустилась защита возврата звука.");
    for(int r=0;r<2;r++)PerAppPolicy.Set(pid,r,destination);
    for(int r=0;r<2;r++)if(!string.Equals(PerAppPolicy.Get(pid,r),destination,System.StringComparison.OrdinalIgnoreCase))throw new System.InvalidOperationException("Windows не применила отдельный выход.");
   }
  }catch{Dispose();throw;}
 }
 internal string EndpointId {
  get { string raw=destination.Substring(@"\\?\SWD#MMDEVAPI#".Length); return raw.Substring(0,raw.LastIndexOf('#')); }
 }
 public bool WaitAlternate(uint p, string hp) {
  string raw=EndpointId;
  for(int tries=0;tries<18;tries++){
   if(WindowsMix.ActiveOn(p,raw)&&!WindowsMix.ActiveOn(p,hp))return true;
   System.Threading.Thread.Sleep(120);
  }
  return false;
 }
 static bool Restore(uint p,string path,string dst,string[] old) {
  try{
   using(var x=System.Diagnostics.Process.GetProcessById((int)p)){
    if(x.HasExited||!string.Equals(x.MainModule.FileName,path,System.StringComparison.OrdinalIgnoreCase))return false;
   }
   for(int r=0;r<2;r++)if(string.Equals(PerAppPolicy.Get(p,r),dst,System.StringComparison.OrdinalIgnoreCase))PerAppPolicy.Set(p,r,old[r]);
   return true;
  }catch{return false;}
 }
 public void Dispose(){
  if(disposed)return;disposed=true;
  Restore(pid,key,destination,before);
  if(stop!=null){stop.Set();stop.Dispose();}
  if(guard!=null)guard.Dispose();
 }
 public static int Watch(string[] a){
  try{
   var data=System.Text.Encoding.UTF8.GetString(System.Convert.FromBase64String(a[4])).Split('\n');
   if(data.Length!=4||!a[3].StartsWith("Local\\Mix.Route.")||data[0].Length<5)return 2;
   uint pid=uint.Parse(a[2]);var old=new[]{data[2],data[3]};
   using(var parent=System.Diagnostics.Process.GetProcessById(int.Parse(a[1])))
   using(var stop=System.Threading.EventWaitHandle.OpenExisting(a[3]+".stop"))
   using(var ok=System.Threading.EventWaitHandle.OpenExisting(a[3]+".ready")){
    ok.Set();
    while(!stop.WaitOne(200)&&!parent.HasExited){}
    if(Restore(pid,data[0],data[1],old))return 0;
    for(int i=0;i<120;i++){
     foreach(var p in System.Diagnostics.Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(data[0])))using(p){if(Restore((uint)p.Id,data[0],data[1],old))return 0;}
     System.Threading.Thread.Sleep(500);
    }
   }
   return 0;
  }catch{return 3;}
 }
}






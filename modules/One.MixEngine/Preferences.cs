using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using System.Windows.Forms;

sealed class PerAppLevels{
    public int Head=-1,Desk=-1;
}
sealed class MixPreferences{
    public bool Expanded,Paused,HideIdle,HideUnsupported,Light;
    public string Accent="";
    public readonly Dictionary<string,PerAppLevels> Apps=new Dictionary<string,PerAppLevels>(StringComparer.OrdinalIgnoreCase);
    const int MaxApps=256,MaxFile=262144;
    const string Schema="mix-levels-v3";
    internal static string CleanAccent(string input){
        string v=(input??"").Trim();if(v.StartsWith("#",StringComparison.Ordinal))v=v.Substring(1);
        int rgb;
        return v.Length==6&&Int32.TryParse(v,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out rgb)?v.ToUpperInvariant():"";
    }
    public PerAppLevels For(string key){
        PerAppLevels v;return Apps.TryGetValue(key,out v)?v:null;
    }
    public bool Set(string key,int value,bool headphones){
        if(String.IsNullOrEmpty(key)||key.StartsWith("@",StringComparison.Ordinal)||key.Length>800||value<0||value>MixSlider.MaxPercent)return false;
        PerAppLevels p=For(key);
        if(p==null){if(Apps.Count>=MaxApps)return false;p=new PerAppLevels();Apps[key]=p;}
        if(headphones){if(p.Head==value)return false;p.Head=value;}
        else{if(p.Desk==value)return false;p.Desk=value;}
        return true;
    }
    static bool Level(string s,out int result){
        return int.TryParse(s,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out result)&&result>=-1&&result<=MixSlider.MaxPercent;
    }
    static MixPreferences ReadOne(string path){
        try{
            var info=new FileInfo(path);if(!info.Exists||info.Length>MaxFile)return null;
            var lines=File.ReadAllLines(path,Encoding.UTF8);
            if(lines.Length<3||(lines[0]!=Schema&&lines[0]!="mix-levels-v2"&&lines[0]!="mix-levels-v1")||(lines[1]!="0"&&lines[1]!="1")||(lines[2]!="0"&&lines[2]!="1"))return null;
            var p=new MixPreferences{Expanded=lines[1]=="1",Paused=lines[2]=="1"};
            int header=3;
            if(lines[0]!="mix-levels-v1"){
                if(lines.Length<4||(lines[3]!="0"&&lines[3]!="1"))return null;
                p.HideIdle=lines[3]=="1";header=4;
            }
            if(lines[0]==Schema){
                if(lines.Length<5||(lines[4]!="0"&&lines[4]!="1"))return null;
                p.HideUnsupported=lines[4]=="1";header=5;
            }
            foreach(string line in lines.Skip(header).Take(MaxApps)){
                var c=line.Split('\t');int head,desk;
                if(c.Length!=3||c[0].Length>4400||!Level(c[1],out head)||!Level(c[2],out desk))continue;
                string key;try{key=Encoding.UTF8.GetString(Convert.FromBase64String(c[0]));}catch(FormatException){continue;}
                if(head>=0)p.Set(key,head,true);if(desk>=0)p.Set(key,desk,false);
            }
            return p;
        }catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
    }
    public static MixPreferences Load(string path){return ReadOne(path)??ReadOne(path+".bak")??new MixPreferences();}
    public void Save(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var lines=new List<string>{Schema,Expanded?"1":"0",Paused?"1":"0",HideIdle?"1":"0",HideUnsupported?"1":"0"};
        foreach(var kv in Apps.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase)){
            var id=Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Key));
            lines.Add(id+"\t"+kv.Value.Head.ToString(CultureInfo.InvariantCulture)+"\t"+kv.Value.Desk.ToString(CultureInfo.InvariantCulture));
        }
        string temp=path+".new";
        File.WriteAllLines(temp,lines,new UTF8Encoding(false));
        if(File.Exists(path))File.Replace(temp,path,path+".bak");else File.Move(temp,path);
    }
    internal void LoadAppearance(string path){
        foreach(var file in new[]{path,path+".bak"})try{
            var info=new FileInfo(file);
            if(!info.Exists||info.Length>128)continue;
            var data=File.ReadAllLines(file,Encoding.UTF8);
            if(data.Length!=3||data[0]!="mix-appearance-v1"||(data[1]!="0"&&data[1]!="1"))continue;
            string clean=CleanAccent(data[2]);
            if(data[2]!=""&&clean=="")continue;
            Light=data[1]=="1";Accent=clean;return;
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal void SaveAppearance(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temp=path+".new";
        File.WriteAllLines(temp,new[]{"mix-appearance-v1",Light?"1":"0",CleanAccent(Accent)},new UTF8Encoding(false));
        if(File.Exists(path))File.Replace(temp,path,path+".bak");else File.Move(temp,path);
    }

}
sealed partial class MixForm {
    MixPreferences userLevels=new MixPreferences();
    readonly DynamicIsland.Services.OneMixStartupRoutes oneStartupRoutes = new DynamicIsland.Services.OneMixStartupRoutes();
    bool oneHosted;
    bool profileDirty; Timer profileTimer;
    static readonly string LevelProfile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DynamicIsland","OneAudio","volumes.txt");
    static readonly string AppearanceProfile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DynamicIsland","OneAudio","appearance.txt");
    bool WatchSaved { get { return oneHosted && !userLevels.Paused && userLevels.Apps.Values.Any(x => x.Head >= 0); } }
    internal void StartOneSavedRoutes(){
        oneHosted=true;
        if(WatchSaved){appTimer.Start();RefreshApps();}
    }
    void InitSavedLevels(){
        userLevels=MixPreferences.Load(LevelProfile);
        userLevels.LoadAppearance(AppearanceProfile);ApplyDesignTheme();refExpanded=userLevels.Expanded;UpdateExpand();UpdateIdleButton();
        profileTimer=new Timer{Interval=300};
        profileTimer.Tick+=(s,e)=>FlushSavedLevels();
    }
    void MarkProfiles(){
        if(preview||profileTimer==null)return;
        profileDirty=true;profileTimer.Stop();profileTimer.Start();
    }
    void FlushSavedLevels(){
        if(profileTimer!=null)profileTimer.Stop();
        if(!profileDirty)return;
        try{userLevels.Save(LevelProfile);profileDirty=false;}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    int SavedLevel(AppSource row,bool headphones){
        var saved=userLevels.For(row.Key);int value=saved==null?-1:(headphones?saved.Head:saved.Desk);
        return value>=0?value:headphones?row.Volume:100;
    }
    void PauseProfiles(bool paused){
        userLevels.Paused=paused;oneStartupRoutes.Reset();MarkProfiles();
        if(!paused){appTimer.Start();RefreshApps();}
    }
    bool OneAwaitingSavedRoute(AppSource row,int saved){
        return WatchSaved&&route==null&&oneHasSpare&&Id(ears)!=""&&BranchCount()<8&&
            DynamicIsland.Services.OneMixStartupRoutes.Eligible(saved,row.Active,row.CanAdjust,row.Pids.Length,row.OnBoostOutput)&&
            oneStartupRoutes.IsDue(row.Key,row.Pids[0]);
    }
    void RestoreActiveLevels(AppSource[] rows){
        if(!WatchSaved||preview||route!=null||!oneHasSpare||Id(ears)==""||pendingSplits.Count!=0||BranchCount()>=8)return;
        foreach(var row in rows){
            int saved=userLevels.For(row.Key)?.Head??-1;
            if(!row.Signal||!DynamicIsland.Services.OneMixStartupRoutes.Eligible(saved,row.Active,row.CanAdjust,row.Pids.Length,row.OnBoostOutput)||
                mirrors.ContainsKey(row.Key)||!oneStartupRoutes.Claim(row.Key,row.Pids[0]))continue;
            // Prepare only explicitly saved headphone routes, one at a time. Never create a PC copy.
            SetBranch(row,saved,true,false);
            break;
        }
    }
}


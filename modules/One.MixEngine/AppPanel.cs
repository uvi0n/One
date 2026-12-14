
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Drawing;
using System.Windows.Forms;

sealed partial class MixForm{
    sealed class AppsPanel:Panel {
        public void ForwardScroll(int delta){OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,0,0,delta));}
    }
    readonly Dictionary<string,EarLease> leases=new Dictionary<string,EarLease>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,List<AppMirror>> mirrors=new Dictionary<string,List<AppMirror>>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,int> earLevels=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,int> volumePending=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,OutputMeter> outputMeters=new Dictionary<string,OutputMeter>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,MixSlider> visibleSliders=new Dictionary<string,MixSlider>(StringComparer.OrdinalIgnoreCase);
    readonly List<Image> rowImages=new List<Image>();
    Button winTab,earTab;
    AppsPanel appPane;
    Label appInfo;
    Panel appRows;
    ToolTip tips;
    System.Windows.Forms.Timer appTimer,writes,outputMeterTimer;
    string appSignature;
    AppSource[] appData=new AppSource[0];
    bool headphoneMode, syncing;
    void BuildAppsHeader(){
        var h=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0)};
        winTab=Button("Звук ПК");earTab=Button("Наушники");
        winTab.AccessibleName="Отдельная громкость звука ПК";earTab.AccessibleName="Отдельная громкость приложений в наушниках";
        winTab.Click+=(s,e)=>SelectAppTab(false);earTab.Click+=(s,e)=>SelectAppTab(true);
        h.Controls.AddRange(new Control[]{winTab,earTab});grid.Controls.Add(h,0,1);
        UpdateTabs();
    }
    void BuildAppsPane(){
        tips=new ToolTip{AutoPopDelay=3000,InitialDelay=350};
        appPane=new AppsPanel{Dock=DockStyle.None,AutoScroll=false,Margin=new Padding(0),BackColor=Color.Transparent};
        appRows=new Panel{Margin=new Padding(0),BackColor=Color.Transparent};
        appPane.Controls.Add(appRows);
        RefCreate();
        appInfo=new Label{Dock=DockStyle.Fill,ForeColor=Muted,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};grid.Controls.Add(appInfo,0,12);appInfo.Visible=false;
        writes=new System.Windows.Forms.Timer{Interval=80};writes.Tick+=(s,e)=>FlushVolumes();
        appTimer=new System.Windows.Forms.Timer{Interval=1600};
        appTimer.Tick+=(s,e)=>{if((Visible&&!settingsOpen)||AnyMirrors||WatchSaved||OneBridgeDemand)RefreshApps();if(!Visible&&!AnyMirrors&&!WatchSaved&&!OneBridgeDemand)appTimer.Stop();};
        outputMeterTimer=new System.Windows.Forms.Timer{Interval=85};
        outputMeterTimer.Tick+=(s,e)=>RefreshOutputMeters();
        VisibleChanged+=(s,e)=>{
            if(Visible){appTimer.Start();RefreshApps();RefreshOutputMeters();}
            else{outputMeterTimer.Stop();ClosePercentEdit();if(!AnyMirrors&&!WatchSaved&&!OneBridgeDemand)appTimer.Stop();}
        };
    }
    void UpdateTabs(){
        if(winTab==null||earTab==null)return;
        var active=SystemInformation.HighContrast?SystemColors.Highlight:Color.FromArgb(49,83,111);
        winTab.BackColor=headphoneMode?Blue:active;earTab.BackColor=headphoneMode?active:Blue;
    }
    void SelectAppTab(bool heads){
        ClosePercentEdit();headphoneMode=heads;UpdateTabs();
        if(settingsOpen){ToggleSettings();return;}
        appSignature=null;RefreshApps();RefreshOutputMeters();
    }
    int MeasuredOutput(string key,bool headphones,int now){
        List<AppMirror> outputs;
        if(!(headphones?mirrors:winBoosts).TryGetValue(key,out outputs))return -1;
        int peak=-1;
        foreach(var output in outputs)peak=Math.Max(peak,output.Peak(now));
        return peak;
    }
    void PaintOutputMeters(Func<string,bool,int> read){
        foreach(var kv in outputMeters){
            var meter=kv.Value;
            int value=read(kv.Key,headphoneMode);
            if(meter.SetPeak(value)){
                string bus=headphoneMode?"Наушники":"Звук ПК";
                meter.AccessibleName=bus+" · "+VisibleSourceName(kv.Key);
                string info=value<0?"Уровень не измеряется: нет отдельного сигнала Mix.":"Уровень сигнала Mix после усиления, до устройства. Это не уровень трансляции Discord.";
                meter.AccessibleDescription=info;tips.SetToolTip(meter,info);
            }
        }
    }
    string VisibleSourceName(string key){
        MixSlider slider;return visibleSliders.TryGetValue(key,out slider)?slider.AccessibleName:key;
    }
    void RefreshOutputMeters(){
        if(outputMeterTimer==null)return;
        if(IsDisposed||Disposing||!Visible||settingsOpen||preview){outputMeterTimer.Stop();return;}
        int now=Environment.TickCount;
        PaintOutputMeters((key,heads)=>MeasuredOutput(key,heads,now));
        if((headphoneMode?mirrors:winBoosts).Count>0)outputMeterTimer.Start();
        else outputMeterTimer.Stop();
    }
    void FlushVolumes(){
        if(writes==null)return;writes.Stop();
        // The two monitor buses never write the application's Windows fader.
        volumePending.Clear();
    }
    void FitApps(){
        if(appPane==null||settingsOpen)return;
        RefLayout();
    }
    void ClearRows(){
        if(appRows==null)return;ClosePercentEdit();
        foreach(var c in appRows.Controls.Cast<Control>().ToArray())c.Dispose();
        foreach(var img in rowImages)img.Dispose();rowImages.Clear();
        refOffset=0;visibleSliders.Clear();outputMeters.Clear();activePercent=null;
    }
    static Image AppIcon(AppSource a){
        if(!String.IsNullOrEmpty(a.Path)){try{using(var i=Icon.ExtractAssociatedIcon(a.Path))if(i!=null)return i.ToBitmap();}catch{}}
        return a.SystemSounds?SystemIcons.Asterisk.ToBitmap():SystemIcons.Application.ToBitmap();

    }
    bool scanBusy,measuredOnce;int routeRevision;
    readonly Dictionary<string,long> recentlyAudible=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    static long NowMs(){return (long)(System.Diagnostics.Stopwatch.GetTimestamp()*1000.0/System.Diagnostics.Stopwatch.Frequency);}
    const long QuietGrace=5500;
    static AppSource[] FilterRows(AppSource[] rows,bool hide,bool measured,long now,Dictionary<string,long> lastSignal){
        if(!hide)return rows;
        foreach(var key in lastSignal.Where(x=>now-x.Value>QuietGrace).Select(x=>x.Key).ToArray())lastSignal.Remove(key);
        if(measured)foreach(var row in rows)if(row.Signal)lastSignal[row.Key]=now;
        return rows.Where(row=>row.Signal||lastSignal.ContainsKey(row.Key)).ToArray();
    }
    static AppSource[] FilterUnsupported(AppSource[] rows,bool hide){
        return hide?rows.Where(row=>row.CanAdjust).ToArray():rows;
    }
    void ToggleHideUnsupported(){
        ClosePercentEdit();
        userLevels.HideUnsupported=!userLevels.HideUnsupported;MarkProfiles();UpdateIdleButton();
        appSignature=null;
        DrawAppSnapshot(appData,false);
    }
    void ToggleHideIdle(){
        ClosePercentEdit();
        userLevels.HideIdle=!userLevels.HideIdle;MarkProfiles();UpdateIdleButton();
        measuredOnce=false;recentlyAudible.Clear();appSignature=null;
        if(!userLevels.HideIdle)DrawAppSnapshot(appData,false);
        RefreshApps();
    }
    void RefreshApps(){
        if(appPane==null||IsDisposed||Disposing)return;
        if(!settingsOpen&&appSignature==null&&appData.Length>0&&(!userLevels.HideIdle||measuredOnce))DrawAppSnapshot(appData,false);
        if(scanBusy||preview||!IsHandleCreated)return;
        scanBusy=true;
        string hp=Id(ears),pc=Id(stream);int rev=routeRevision;bool meter=(userLevels.HideIdle&&Visible)||OneMeterDemand;
        System.Threading.ThreadPool.QueueUserWorkItem(_=>{
            AppSource[] rows=null;
            bool spare=false;
            try{rows=WindowsMix.Scan(hp,pc,meter||WatchSaved);}catch{}
            if(hp!="")try{
                using(var devices=new NAudio.CoreAudioApi.MMDeviceEnumerator()){
                    string packed;
                    spare=EarLease.SpareName(devices,hp,out packed)!=null;
                }
            }catch{}
            try{BeginInvoke(new Action(()=>{
                scanBusy=false;
                if(IsDisposed||Disposing||(!Visible&&!AnyMirrors&&!WatchSaved&&!OneBridgeDemand))return;
                if(hp!=Id(ears)||pc!=Id(stream)||rev!=routeRevision||meter!=((userLevels.HideIdle&&Visible)||OneMeterDemand)){RefreshApps();return;}
                oneHasSpare=spare;
                if(rows!=null){if(meter)measuredOnce=true;DrawAppSnapshot(rows,true,meter);}
                else if(appInfo!=null)appInfo.Text="Аудиоустройства недоступны";
            }));}catch(InvalidOperationException){}
        });
    }
    void DrawAppSnapshot(AppSource[] snapshot,bool verifyRoutes,bool metered=false){
        if(appPane==null)return;
        try{
            appData=snapshot;
            if(verifyRoutes)CheckWinBoosts();
            if(verifyRoutes)foreach(var pair in mirrors.ToArray()){
                var row=appData.FirstOrDefault(x=>String.Equals(x.Key,pair.Key,StringComparison.OrdinalIgnoreCase));
                if(row==null||(row.OnHeadphones&&!leases.ContainsKey(pair.Key))||pair.Value.Any(x=>x.Problem!=null||!row.Pids.Contains(x.Pid))){
                    string error=pair.Value.Select(x=>x.Problem).FirstOrDefault(x=>x!=null);
                    RemoveMirror(pair.Key);
                    if(error!=null&&Visible&&!settingsOpen){appInfo.Text="Аудиосеанс отключён: "+error;tips.SetToolTip(appInfo,appInfo.Text);}
                }
            }
            foreach(var row in appData){int db;List<AppMirror> list;if(earLevels.TryGetValue(row.Key,out db)&&mirrors.TryGetValue(row.Key,out list))OneObserveVolume(row.Key,db,OneRoutedVolume(row.Key));}
            if(verifyRoutes)RestoreActiveLevels(appData);
            if(!Visible&&!preview)return;
            if(settingsOpen){appInfo.Text="Устройства и расширенный режим";return;}
            if(userLevels.HideIdle&&!measuredOnce)return;
            var shownRows=FilterUnsupported(FilterRows(appData,userLevels.HideIdle,metered,NowMs(),recentlyAudible),userLevels.HideUnsupported);
            var sig=(headphoneMode?"ear":"pc")+(userLevels.HideIdle?"|filtered":"|all")+(userLevels.HideUnsupported?"|adjustable":"")+"|"+String.Join("|",shownRows.Select(a=>a.Key));
            if(sig!=appSignature&&activePercent==null&&!visibleSliders.Values.Any(c=>c.Capture)){
                appSignature=sig;appRows.SuspendLayout();ClearRows();
                if(shownRows.Length==0){appRows.Controls.Add(new Label{Text=userLevels.HideIdle?"Сейчас ничего не звучит. Выключи фильтр тишины, чтобы показать больше источников.":userLevels.HideUnsupported?"Нет регулируемых источников.":"Включи звук в приложении, чтобы оно появилось здесь.",ForeColor=Muted,TextAlign=ContentAlignment.MiddleCenter});}
                else foreach(var a in shownRows)AddAppRow(a);
                appRows.ResumeLayout(true);
                SizeToContent();if(Visible&&!preview&&!AnimatingPanel)PlacePanel();
            }
            syncing=true;
            try{
                if(!headphoneMode)foreach(var a in appData){MixSlider bar;if(visibleSliders.TryGetValue(a.Key,out bar)&&!bar.Capture&&!pendingSplits.ContainsKey(a.Key)&&(activePercent==null||activePercent.Slider!=bar))bar.Value=winLevels.ContainsKey(a.Key)?winLevels[a.Key]:SavedLevel(a,false);}
            }finally{syncing=false;}
            if(NowMs()>=branchNoticeUntil&&headphoneMode)appInfo.Text=mirrors.Count>0?"Наушники · отдельная громкость":"Выбери приложение и сдвинь его ползунок.";
            else if(NowMs()>=branchNoticeUntil)appInfo.Text="Звук ПК отдельно от наушников. Spotify не дублируется.";
            tips.SetToolTip(appInfo,appInfo.Text);
            RefreshOutputMeters();
        }catch(Exception e){appInfo.Text="Аудиоустройства недоступны";tips.SetToolTip(appInfo,e.Message);}
    }
    sealed class PercentInput:TextBox {
        public Action<bool> Finish;public MixSlider Slider;
    }
    sealed class PercentDismissFilter:IMessageFilter{
        readonly PercentInput editor;
        public PercentDismissFilter(PercentInput editor){this.editor=editor;}
        public bool PreFilterMessage(ref Message msg){
            switch(msg.Msg){
                case 0x0201:case 0x0204:case 0x0207:case 0x020B:case 0x00A1:case 0x0246:
                    if(editor.IsHandleCreated&&msg.HWnd!=editor.Handle&&editor.Finish!=null)editor.Finish(false);
                    break;
            }
            return false;
        }
    }
    PercentDismissFilter percentFilter;
    void ClosePercentEdit(){
        var editor=activePercent;
        if(editor!=null&&editor.Finish!=null)editor.Finish(false);
    }
    PercentInput activePercent;
    static bool TryPercent(string input,int maximum,out int value){
        string s=input.Trim();
        if(s.EndsWith("%",StringComparison.Ordinal))s=s.Substring(0,s.Length-1).TrimEnd();
        return int.TryParse(s,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out value)&&value<=maximum;
    }
    void EditPercent(Label label,MixSlider slider){
        if(!slider.Enabled||label.Parent==null)return;
        ClosePercentEdit();
        var row=label.Parent;
        var editor=new PercentInput{Text=slider.Value.ToString(),Font=label.Font,ForeColor=Palette.Ink,BackColor=Palette.Surface,
            TextAlign=HorizontalAlignment.Right,BorderStyle=BorderStyle.None,AutoSize=false,MaxLength=8,
            AccessibleName=label.AccessibleName+" в процентах",Slider=slider};
        bool finishing=false;
        EventHandler resize=(sender,args)=>{editor.Bounds=new Rectangle(label.Left,label.Top+(label.Height-editor.Font.Height)/2,Math.Max(1,label.Width-label.Padding.Right),editor.Font.Height+2);};
        editor.Finish=apply=>{
            if(finishing||editor.IsDisposed)return;
            int value=0;
            if(apply&&!TryPercent(editor.Text,slider.Maximum,out value)){editor.SelectAll();return;}
            finishing=true;label.SizeChanged-=resize;label.LocationChanged-=resize;
            if(activePercent==editor){
                if(percentFilter!=null){Application.RemoveMessageFilter(percentFilter);percentFilter=null;}
                activePercent=null;
            }
            editor.Finish=null;row.Controls.Remove(editor);editor.Dispose();
            if(label.IsDisposed||slider.IsDisposed)return;
            label.Show();
        };
        editor.TextChanged+=(sender,args)=>{
            int value;
            if(!finishing&&!slider.IsDisposed&&TryPercent(editor.Text,slider.Maximum,out value))slider.Value=value;
        };
        editor.LostFocus+=(sender,args)=>{
            if(IsHandleCreated&&!IsDisposed&&!Disposing)try{BeginInvoke(new Action(()=>{
                if(activePercent==editor&&!editor.Focused&&editor.Finish!=null)editor.Finish(false);
            }));}catch(InvalidOperationException){}
        };
        label.SizeChanged+=resize;label.LocationChanged+=resize;resize(null,EventArgs.Empty);
        activePercent=editor;row.Controls.Add(editor);editor.BringToFront();label.Hide();editor.Focus();editor.SelectAll();percentFilter=new PercentDismissFilter(editor);Application.AddMessageFilter(percentFilter);
    }
    internal static bool AllowAppCopy(AppSource source,bool headphones){
        return source!=null&&source.CanAdjust&&(headphones||
            !String.Equals(Path.GetFileName(source.Path),"Spotify.exe",StringComparison.OrdinalIgnoreCase));
    }
    const string SpotifyDirectHint="Для демонстрации окна Spotify Mix не дублирует его на выход ПК. Наушники регулируются отдельно.";
    void AddAppRow(AppSource a){
        var r=new Panel{Margin=new Padding(0),BackColor=Color.Transparent};
        var im=AppIcon(a);rowImages.Add(im);
        var pic=new ReferenceAppIcon(im,a.SystemSounds){Width=24,Height=24,AccessibleName=a.Name};
        int ear;if(!earLevels.TryGetValue(a.Key,out ear))ear=SavedLevel(a,true);
        var bar=new MixSlider(0,MixSlider.MaxPercent,headphoneMode?ear:winLevels.ContainsKey(a.Key)?winLevels[a.Key]:SavedLevel(a,false)){Extended=true,Dock=DockStyle.None,AccessibleName=a.Name};
        var percent=new Label{Text=bar.Value+"%",ForeColor=Palette.Muted,BackColor=Color.Transparent,TextAlign=ContentAlignment.MiddleRight,AccessibleName="Громкость "+a.Name};
        bool direct=!headphoneMode&&a.CanAdjust&&!AllowAppCopy(a,false);
        visibleSliders[a.Key]=bar;
        if(direct){percent.Text="—";percent.AccessibleName="Без дублирования Spotify";}
        else{percent.Cursor=Cursors.Hand;percent.Click+=(s,e)=>EditPercent(percent,bar);}
        tips.SetToolTip(percent,direct?SpotifyDirectHint:"Нажми, чтобы ввести процент");
        voidHint(a,pic,bar);
        bar.MouseWheel+=(s,e)=>{if(!bar.Focused)ReferenceWheel(e);};pic.MouseWheel+=(s,e)=>ReferenceWheel(e);r.MouseWheel+=(s,e)=>ReferenceWheel(e);
        bar.ValueChanged+=(s,e)=>{
            if(direct)return;
            percent.Text=bar.Value+"%";
            if(syncing)return;
            if(headphoneMode){SetEar(a,bar.Value);voidHint(a,pic,bar);}
            else{ApplyWin(a,bar);voidHint(a,pic,bar);}
        };
        var meter=new OutputMeter();
        meter.MouseWheel+=(s,e)=>ReferenceWheel(e);
        outputMeters[a.Key]=meter;
        var name=new Label{Text=a.Name,ForeColor=Palette.Ink,BackColor=Color.Transparent,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        name.MouseWheel+=(s,e)=>ReferenceWheel(e);
        r.Controls.Add(pic);r.Controls.Add(bar);r.Controls.Add(percent);r.Controls.Add(meter);r.Controls.Add(name);appRows.Controls.Add(r);
    }
    void voidHint(AppSource a,Control icon,MixSlider bar){
        string label=a.Name+(headphoneMode&&a.Volume==0?" · включи звук приложения в Windows":"")+(headphoneMode?(a.SystemSounds?" · системный звук не дублируется":a.OnHeadphones?" · сдвинь ползунок для раздельного звука":" · "+bar.Value+"%"):" · "+bar.Value+"%");
        if(!AllowAppCopy(a,headphoneMode)){bar.Enabled=false;if(a.CanAdjust)label=SpotifyDirectHint;}
        tips.SetToolTip(icon,label);tips.SetToolTip(bar,label);
    }
    sealed class PendingSplit:IDisposable {
        public AppSource Row;
        public int Ear,Pc;
        public string Hp,PcEndpoint;
        public bool WantHead,WantDesk,StartedHead,StartedDesk,SaveHead;
        public AppMirror Head,Desk;
        public EarLease Lease;
        public volatile bool Cancelled;
        public System.Windows.Forms.Timer Delay;
        public void Dispose(){
            if(Head!=null){Head.Dispose();Head=null;}
            if(Desk!=null){Desk.Dispose();Desk=null;}
            if(Lease!=null){Lease.Dispose();Lease=null;}
        }
    }
    readonly Dictionary<string,PendingSplit> pendingSplits=new Dictionary<string,PendingSplit>(StringComparer.OrdinalIgnoreCase);
    int BranchCount(){
        return pendingSplits.Keys.Concat(mirrors.Keys).Concat(winBoosts.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }
    string DeskOutput(string hp){
        string id=Id(stream);
        if(String.IsNullOrEmpty(id)||String.Equals(id,hp,StringComparison.OrdinalIgnoreCase))return "";
        using(var en=new NAudio.CoreAudioApi.MMDeviceEnumerator())
        using(var ep=en.GetDevice(id)){
            // The headphone lease uses this socket for the original unprocessed source.
            if(ep.State!=NAudio.CoreAudioApi.DeviceState.Active||
               WindowsMix.Friendly(ep).StartsWith("Realtek Digital Output",StringComparison.OrdinalIgnoreCase))return "";
            return ep.ID;
        }
    }
    void SetEar(AppSource row,int gain){SetBranch(row,gain,true);}
    void SetBranch(AppSource row,int gain,bool headphones,bool interactive=true){
        if(preview)return;
        if(route!=null||!row.CanAdjust){Note("Этот источник нельзя разделить.");return;}
        if(!AllowAppCopy(row,headphones)){if(interactive)Note(SpotifyDirectHint);return;}
        if(interactive){
            if(userLevels.Paused)PauseProfiles(false);
            // A failed first handoff should not enroll a new app for automatic rerouting.
            if((!headphones||mirrors.ContainsKey(row.Key))&&userLevels.Set(row.Key,gain,headphones))MarkProfiles();
        }
        List<AppMirror> current;
        if((headphones?mirrors:winBoosts).TryGetValue(row.Key,out current)){
            (headphones?earLevels:winLevels)[row.Key]=gain;
            if(headphones)OneTrackVolume(row.Key,gain,OneRoutedVolume(row.Key));
            else foreach(var m in current)m.SetPercent(gain,100);
            return;
        }
        PendingSplit p;
        if(!pendingSplits.TryGetValue(row.Key,out p)){
            if(!mirrors.ContainsKey(row.Key)&&!winBoosts.ContainsKey(row.Key)&&BranchCount()>=8){Note("Можно разделить до 8 приложений.");return;}
            p=new PendingSplit{Row=row,Hp=Id(ears),Delay=new System.Windows.Forms.Timer{Interval=140}};
            pendingSplits.Add(row.Key,p);
            p.Delay.Tick+=(s,e)=>{p.Delay.Stop();p.Delay.Dispose();p.Delay=null;PrepareSplit(p);};
        }
        if(headphones){p.WantHead=true;p.Ear=gain;p.SaveHead|=interactive;}
        else{p.WantDesk=true;p.Pc=gain;}
        if(p.Delay!=null){p.Delay.Stop();p.Delay.Start();}
    }
    internal static AppMirror OpenPcCopy(uint pid,string endpoint){
        if(String.IsNullOrEmpty(endpoint))throw new InvalidOperationException("В настройках выбери отдельное устройство для «Звука ПК».");
        if(WindowsMix.ActiveOn(pid,endpoint))throw new InvalidOperationException("Приложение уже играет на выходе ПК. Копия не создана, чтобы не было двойного звука.");
        var copy=new AppMirror(pid,endpoint,-36);
        if(copy.WaitReady(1800))return copy;
        copy.Dispose();
        throw new InvalidOperationException("Не удалось открыть отдельный выход ПК.");
    }
    void PrepareSplit(PendingSplit p){
        p.StartedHead=p.WantHead;p.StartedDesk=p.WantDesk;
        if(p.StartedDesk)try{p.PcEndpoint=DeskOutput(p.Hp);}catch{}
        Note("Подключаю отдельный звук приложения…");
        System.Threading.ThreadPool.QueueUserWorkItem(_=>{
            string headError=null,deskError=null;
            try{
                var ids=WindowsMix.ActivePids(p.Row.Key);
                if(ids.Length!=1||(p.StartedHead&&p.Row.Pids.Length==1&&ids[0]!=p.Row.Pids[0]))throw new InvalidOperationException("Включи звук в приложении. Нужен один активный аудиопроцесс.");
                uint pid=ids[0];
                if(p.StartedDesk&&!p.Cancelled&&AllowAppCopy(p.Row,false)){
                    try{p.Desk=OpenPcCopy(pid,p.PcEndpoint);}
                    catch(Exception e){deskError=e.Message;}
                }
                if(p.StartedHead&&!p.Cancelled){
                    try{
                        if(p.Hp=="")throw new InvalidOperationException("Сначала выбери наушники в настройках.");
                        p.Head=new AppMirror(pid,p.Hp,-36);
                        if(!p.Head.WaitReady(1800))throw new InvalidOperationException("Не удалось открыть наушники. Обычный звук не изменён.");
                        if(!p.Head.WaitForInput(0,1000,()=>p.Cancelled))throw new InvalidOperationException("Mix не получает звук приложения. Обычный выход не изменён.");
                        if(p.Cancelled){p.Dispose();return;}
                        p.Lease=new EarLease(pid,p.Row.Path,p.Hp);
                        if(!p.Lease.WaitAlternate(pid,p.Hp,()=>p.Cancelled)||!p.Head.WaitForInput(p.Head.RawSignalFrames,900,()=>p.Cancelled))throw new InvalidOperationException("Наушники: приложение не перешло на отдельный выход. Обычный звук возвращён.");
                    }catch(Exception e){
                        headError=e.Message;
                        if(p.Head!=null){p.Head.Dispose();p.Head=null;}
                        if(p.Lease!=null){p.Lease.Dispose();p.Lease=null;}
                    }
                }
                if(p.Cancelled){p.Dispose();return;}
            }catch(Exception e){headError=e.Message;deskError=e.Message;p.Dispose();}
            try{BeginInvoke(new Action(()=>{
                PendingSplit current;if(p.Cancelled||!pendingSplits.TryGetValue(p.Row.Key,out current)||current!=p){p.Dispose();return;}
                pendingSplits.Remove(p.Row.Key);
                if(p.Head!=null){
                    routeRevision++;mirrors[p.Row.Key]=new List<AppMirror>{p.Head};
                    leases[p.Row.Key]=p.Lease;earLevels[p.Row.Key]=p.Ear;
                    if(p.SaveHead&&userLevels.Set(p.Row.Key,p.Ear,true))MarkProfiles();
                    OneTrackVolume(p.Row.Key,p.Ear,OneRoutedVolume(p.Row.Key));
                }
                if(p.Desk!=null){
                    routeRevision++;winBoosts[p.Row.Key]=new List<AppMirror>{p.Desk};
                    winLevels[p.Row.Key]=p.Pc;p.Desk.SetPercent(p.Pc,100);
                }
                appTimer.Start();RefreshOutputMeters();
                Note((headphoneMode?headError??deskError:deskError??headError)??
                    (p.Head!=null&&p.Desk!=null?"Подключено: два независимых ползунка.":
                     p.Desk!=null?"Звук ПК подключён. Наушники не изменены.":"Подключены наушники."));
                if(p.WantHead&&!p.StartedHead)SetBranch(p.Row,p.Ear,true,p.SaveHead);
                if(p.WantDesk&&!p.StartedDesk)SetBranch(p.Row,p.Pc,false,false);
            }));}catch{p.Dispose();}
        });
    }
    void RemoveMirror(string key){
        if(leases.ContainsKey(key)||mirrors.ContainsKey(key))routeRevision++;


        List<AppMirror> list;
        if(mirrors.TryGetValue(key,out list)){foreach(var m in list)m.Dispose();mirrors.Remove(key);}
        EarLease lease;if(leases.TryGetValue(key,out lease)){lease.Dispose();leases.Remove(key);}
        oneObservedInputs.Remove(key);oneObservedGains.Remove(key);oneHeadTargets.Remove(key);earLevels.Remove(key);appSignature=null;
    }

    readonly Dictionary<string,List<AppMirror>> winBoosts=new Dictionary<string,List<AppMirror>>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,int> winLevels=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    bool AnyMirrors{get{return mirrors.Count>0||winBoosts.Count>0;}}
    void StopWinBoosts(){foreach(var k in winBoosts.Keys.ToArray())RemoveWin(k);}
    void RemoveWin(string key){
        List<AppMirror> list;
        if(winBoosts.TryGetValue(key,out list)){foreach(var m in list)m.Dispose();winBoosts.Remove(key);}
        winLevels.Remove(key);appSignature=null;RefreshOutputMeters();
    }
    void ResetAppView(){appSignature=null;if(Visible||preview)RefreshApps();}
    long branchNoticeUntil;
    void Note(string message){
        branchNoticeUntil=NowMs()+6000;
        if(appInfo!=null){appInfo.Text=message;tips.SetToolTip(appInfo,message);}
        if(refStatus!=null){refStatus.Text=message;tips.SetToolTip(refStatus,message);}
    }
    void ApplyWin(AppSource row,MixSlider bar){SetBranch(row,bar.Value,false);}
    void CheckWinBoosts(){
        foreach(var pair in winBoosts.ToArray()){
            var row=appData.FirstOrDefault(x=>String.Equals(x.Key,pair.Key,StringComparison.OrdinalIgnoreCase));
            if(row==null||row.OnBoostOutput||pair.Value.Any(x=>x.Problem!=null||!row.Pids.Contains(x.Pid))){RemoveWin(pair.Key);if(row!=null&&row.OnBoostOutput)Note("Копия отключена: приложение уже играет на выходе ПК.");continue;}
            int v;if(winLevels.TryGetValue(row.Key,out v))foreach(var m in pair.Value)m.SetPercent(v,100);
        }
    }

    void StopMirrors(){oneHasSpare=false;oneStartupRoutes.Reset();foreach(var p in pendingSplits.Values){p.Cancelled=true;if(p.Delay!=null){p.Delay.Dispose();p.Delay=null;}} pendingSplits.Clear();foreach(var k in mirrors.Keys.ToArray())RemoveMirror(k);}
}















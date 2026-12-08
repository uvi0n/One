
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using NAudio.CoreAudioApi;
using NAudio.Wave;
[assembly: System.Reflection.AssemblyProduct("One")]
[assembly: System.Reflection.AssemblyTitle("Mix · Аудиомикшер")]
[assembly: System.Reflection.AssemblyVersion("0.1.16.3")]
[assembly: System.Reflection.AssemblyFileVersion("0.1.16.3")]

static class DSP {
    public static float Gain(double db) { return (float)Math.Pow(10,db/20); }
    public static float Read(byte[] data,int pos,int bits,bool floating){
        if(floating)return BitConverter.ToSingle(data,pos);
        if(bits==16)return BitConverter.ToInt16(data,pos)/32768f;
        if(bits==24){int x=data[pos]|(data[pos+1]<<8)|(data[pos+2]<<16); return ((x<<8)>>8)/8388608f;}
        if(bits==32)return BitConverter.ToInt32(data,pos)/2147483648f;
        throw new NotSupportedException("Формат устройства не поддерживается");
    }
    public static float Level(float sample,float gain) {
        if(float.IsNaN(sample)||float.IsInfinity(sample))return 0;
        float y=sample*gain;
        float abs=Math.Abs(y);
        if(abs<=.8f)return y;
        float d=abs-.8f;
        float soft=.8f+.15f*d/(d+.15f);
        return y<0?-soft:soft;
    }
}
sealed class DeviceChoice {
    public readonly string Name, Id;
    public DeviceChoice(string name,string id){Name=name;Id=id;}
    public override string ToString(){return Name;}
}
sealed class AudioRoute : IDisposable {
    readonly MMDeviceEnumerator devices=new MMDeviceEnumerator();
    readonly MMDevice source, monitor, extra;
    readonly WasapiLoopbackCapture capture;
    readonly WasapiOut ears, send;
    readonly BufferedWaveProvider earBuffer, sendBuffer;
    readonly int bytes,bits,channels;
    readonly bool floating;
    readonly int maxBuffered;
    float[] ear=new float[0], output=new float[0];
    byte[] earBytes=new byte[0], sendBytes=new byte[0];
    volatile float earGain, sendGain;
    volatile bool stopping;
    int disposed, frames;
    volatile string problem;
    public int Frames {get{return Volatile.Read(ref frames);}}
    public string Problem {get{return problem;}}
    public AudioRoute(string input,string headphone,string stream,int boost,int monitorDb,int streamDb){
        if(String.IsNullOrEmpty(input)||String.IsNullOrEmpty(headphone)||input==headphone||input==stream||headphone==stream)
            throw new InvalidOperationException("Выбери разные устройства. Не захватывай тот же выход, куда Mix сам воспроизводит звук.");
        try {
            source=devices.GetDevice(input); monitor=devices.GetDevice(headphone);
            if(!String.IsNullOrEmpty(stream))extra=devices.GetDevice(stream);
            capture=new WasapiLoopbackCapture(source);
            var format=capture.WaveFormat; bits=format.BitsPerSample; bytes=bits/8; channels=format.Channels;
            var ext=format as WaveFormatExtensible;
            floating=format.Encoding==WaveFormatEncoding.IeeeFloat||(ext!=null&&ext.SubFormat==new Guid("00000003-0000-0010-8000-00aa00389b71"));
            bool pcm=format.Encoding==WaveFormatEncoding.Pcm||(ext!=null&&ext.SubFormat==new Guid("00000001-0000-0010-8000-00aa00389b71"));
            if((floating&&bits!=32)||(!floating&&(!pcm||(bits!=16&&bits!=24&&bits!=32)))||channels<1||channels>8)
                throw new NotSupportedException("Выбранный формат устройства не поддерживается");
            var f=WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate,channels);
            maxBuffered=f.AverageBytesPerSecond*150/1000;
            earBuffer=Queue(f); ears=new WasapiOut(monitor,AudioClientShareMode.Shared,true,60);
            ears.Init(earBuffer); ears.PlaybackStopped+=OnOutputStop;
            if(extra!=null){sendBuffer=Queue(f);send=new WasapiOut(extra,AudioClientShareMode.Shared,true,60);send.Init(sendBuffer);send.PlaybackStopped+=OnOutputStop;}

            SetLevels(boost,monitorDb,streamDb);
            capture.DataAvailable+=Data;
            capture.RecordingStopped+=(s,e)=>{if(!stopping)problem=e.Exception==null?"Источник отключён.":e.Exception.Message;};
        }catch{Dispose();throw;}
    }
    static BufferedWaveProvider Queue(WaveFormat f){return new BufferedWaveProvider(f){BufferDuration=TimeSpan.FromMilliseconds(240),DiscardOnBufferOverflow=true,ReadFully=true};}
    void OnOutputStop(object sender,StoppedEventArgs e){if(!stopping)problem=e.Exception==null?"Выход отключён.":e.Exception.Message;}
    public void Start(){ears.Play();if(send!=null)send.Play();capture.StartRecording();}
    public void SetLevels(int boost,int headphones,int stream){
        earGain=headphones<=-36?0:DSP.Gain(boost+headphones);
        sendGain=stream<=-36?0:DSP.Gain(boost+stream);
    }
    void Data(object sender,WaveInEventArgs e){
        if(stopping||e.BytesRecorded<=0)return;
        try{
            int n=(e.BytesRecorded/bytes/channels)*channels, size=n*4;
            if(n<=0||size>4*1024*1024)return;
            if(ear.Length<n){ear=new float[n];earBytes=new byte[size];if(send!=null){output=new float[n];sendBytes=new byte[size];}}
            float a=earGain,b=sendGain;
            for(int i=0,pos=0;i<n;i++,pos+=bytes){
                float x=DSP.Read(e.Buffer,pos,bits,floating);
                ear[i]=DSP.Level(x,a); if(send!=null)output[i]=DSP.Level(x,b);
            }
            Buffer.BlockCopy(ear,0,earBytes,0,size); Enqueue(earBuffer,earBytes,size);
            if(send!=null){Buffer.BlockCopy(output,0,sendBytes,0,size);Enqueue(sendBuffer,sendBytes,size);}
            Interlocked.Add(ref frames,n/channels);
        }catch(Exception ex){if(!stopping)problem=ex.Message;}
    }
    void Enqueue(BufferedWaveProvider q,byte[] buffer,int size){if(q.BufferedBytes>maxBuffered)q.ClearBuffer();q.AddSamples(buffer,0,size);}
    public void Dispose(){
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        stopping=true;
        try{if(capture!=null){capture.DataAvailable-=Data;capture.Dispose();}}catch{}
        try{if(send!=null){send.PlaybackStopped-=OnOutputStop;send.Dispose();}}catch{}
        try{if(ears!=null){ears.PlaybackStopped-=OnOutputStop;ears.Dispose();}}catch{}
        foreach(var dev in new[]{source,monitor,extra})try{if(dev!=null)dev.Dispose();}catch{}
        devices.Dispose();
    }
}

sealed class MixSlider:Control {
    int val; public float ReferenceScale;
    public const int MaxPercent=1600;
    public const double UnityTrack=.58;
    static readonly double upperLog=Math.Log(MaxPercent/100.0);
    static readonly int[] SnapPoints={25,50,100,200,300,500};
    int magnet=-1;
    public bool Extended;
    public static double ToTrack(int n){n=Math.Max(0,Math.Min(MaxPercent,n));return n<=100?UnityTrack*n/100.0:UnityTrack+(1-UnityTrack)*Math.Log(n/100.0)/upperLog;}
    public static int FromTrack(double n){n=Math.Max(0,Math.Min(1,n));return n<=UnityTrack?(int)Math.Round(n*100/UnityTrack):(int)Math.Round(100*Math.Exp(upperLog*(n-UnityTrack)/(1-UnityTrack)));}
    public static int SnapTrack(double n,double width,double scale,ref int held){
        if(width<=1){held=-1;return FromTrack(n);}
        double unit=Math.Max(1,scale),release=(held==100?6.0:3.5)*unit;
        if(held>=0&&Math.Abs(n-ToTrack(held))*width<=release)return held;
        held=-1;
        double best=double.MaxValue;
        foreach(int point in SnapPoints){
            double distance=Math.Abs(n-ToTrack(point))*width;
            if(distance<=(point==100?4.0:2.0)*unit&&distance<=best){held=point;best=distance;}
        }
        return held>=0?held:FromTrack(n);
    }
    public int Minimum,Maximum;
    public event EventHandler ValueChanged;
    public int Value {
        get{return val;}
        set{int next=Math.Max(Minimum,Math.Min(Maximum,value));if(next==val)return;val=next;Invalidate();if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);}
    }
    public MixSlider(int min,int max,int value){
        Minimum=min;Maximum=max;val=value;TabStop=true;AccessibleRole=AccessibleRole.Slider;Cursor=Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.Selectable|ControlStyles.ResizeRedraw|ControlStyles.SupportsTransparentBackColor,true);
        BackColor=Color.Transparent;
    }
    protected override AccessibleObject CreateAccessibilityInstance(){return new SliderAccessibility(this);}
    sealed class SliderAccessibility:ControlAccessibleObject{
        readonly MixSlider slider;
        public SliderAccessibility(MixSlider slider):base(slider){this.slider=slider;}
        public override string Value{get{return slider.Value+(slider.Extended?"%":" дБ");}set{int n;if(int.TryParse(value,out n))slider.Value=n;}}
        public override AccessibleRole Role{get{return AccessibleRole.Slider;}}
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float k=ReferenceScale>0?ReferenceScale:1;
        int pad=(int)Math.Round((ReferenceScale>0?7:11)*k), right=Math.Max(pad+1,Width-pad), y=Height/2;
        float x=pad+(right-pad)*(float)(Extended?ToTrack(Value):(Value-Minimum)/(double)(Maximum-Minimum));
        var palette=MixPalette.For(this);
        Color accent=palette.Accent,track=palette.Track;
        using(var rail=new Pen(track,4*k))
        using(var fill=new Pen(Enabled?accent:track,4*k))
        using(var edge=new Pen(Enabled?palette.Ink:track,1.8f*k))
        using(var knob=new SolidBrush(palette.Surface)){
            rail.StartCap=rail.EndCap=fill.StartCap=fill.EndCap=System.Drawing.Drawing2D.LineCap.Round;
            g.DrawLine(rail,pad,y,right,y);
            if(x>pad)g.DrawLine(fill,pad,y,x,y);
            float r=(ReferenceScale>0?6:5)*k;
            g.FillEllipse(knob,x-r,y-r,2*r,2*r);
            g.DrawEllipse(edge,x-r,y-r,2*r,2*r);
        }
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(1,1,Math.Max(1,Width-2),Math.Max(1,Height-2)));
    }
    void Adjust(int x){int pad=ReferenceScale>0?(int)Math.Round(7*ReferenceScale):11;int width=Math.Max(1,Width-2*pad);Value=Extended?SnapTrack((x-pad)/(double)width,width,ReferenceScale,ref magnet):Minimum+(int)Math.Round((x-pad)*(Maximum-Minimum)/(double)width);}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){Focus();magnet=-1;Capture=true;Adjust(e.X);}}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture&&e.Button==MouseButtons.Left)Adjust(e.X);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(e.Button==MouseButtons.Left){Capture=false;magnet=-1;}}
    protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);if(Focused)Value+=Math.Sign(e.Delta)*(Extended&&Value>100?10:1);}
    protected override bool IsInputKey(Keys k){
        switch(k&Keys.KeyCode){case Keys.Left:case Keys.Right:case Keys.Up:case Keys.Down:case Keys.Home:case Keys.End:return true;default:return base.IsInputKey(k);}
    }
    protected override void OnKeyDown(KeyEventArgs e){
        switch(e.KeyCode){case Keys.Left:case Keys.Down:Value-=Extended&&Value>100?10:1;break;case Keys.Right:case Keys.Up:Value+=Extended&&Value>=100?10:1;break;case Keys.Home:Value=Minimum;break;case Keys.End:Value=Maximum;break;default:base.OnKeyDown(e);return;}e.Handled=true;
    }
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
}

sealed partial class MixForm:Form{
    internal MixPalette Palette=MixPalette.Create(false,"");
    void ApplyDesignTheme(){
        ClosePercentEdit();
        Palette=MixPalette.Create(userLevels.Light,userLevels.Accent);
        BackColor=Palette.Surface;ForeColor=Palette.Ink;
        if(refUi!=null)RefLayout();
        foreach(var label in visibleSliders.Values.Select(x=>x.Parent).Where(x=>x!=null).SelectMany(x=>x.Controls.OfType<Label>()))
            label.ForeColor=label.Tag is Font&&label.Font.Bold?Palette.Ink:Palette.Muted;
        if(refUi!=null)refUi.Invalidate(true);
        if(simple!=null)simple.Invalidate(true);
    }
    void ChangeDesignTheme(bool light,string hex){
        userLevels.Light=light;userLevels.Accent=MixPreferences.CleanAccent(hex);
        if(!preview)try{userLevels.SaveAppearance(AppearanceProfile);}catch(IOException){}catch(UnauthorizedAccessException){}
        ApplyDesignTheme();
        if(settingsOpen&&!advancedOpen)SimpleShow();
    }
    static readonly Color Bg=SystemInformation.HighContrast?SystemColors.Window:Color.FromArgb(32,38,47), Ink=SystemInformation.HighContrast?SystemColors.WindowText:Color.FromArgb(245,248,251), Muted=SystemInformation.HighContrast?SystemColors.WindowText:Color.FromArgb(181,193,208), Blue=SystemInformation.HighContrast?SystemColors.Control:Color.FromArgb(49,60,74);
    readonly ComboBox source,ears,stream;
    readonly MixSlider boost,listen,broadcast;
    readonly TableLayoutPanel grid;
    readonly List<Control> settings=new List<Control>();
    readonly List<Control> legacy=new List<Control>();
    bool settingsOpen, preview, dismissed;
    int lastDismiss;
    readonly Label state,boostVal,listenVal,streamVal;
    readonly Button toggle,refresh;
    readonly NotifyIcon tray;
    readonly Icon trayIcon;
    readonly System.Windows.Forms.Timer timer;
    AudioRoute route;
    bool exit;
    int shownFrames;
    static Icon MakeIcon(){
        var icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        return icon??(Icon)SystemIcons.Application.Clone();
    }
    public MixForm(){

        Text="Mix · Микшер громкости"; ClientSize=new Size(400,278); StartPosition=FormStartPosition.Manual;
        FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; ShowIcon=false; TopMost=true;
        AutoScaleMode=AutoScaleMode.None; BackColor=Bg;ForeColor=Ink;Font=new Font("Segoe UI",10);DoubleBuffered=true;KeyPreview=true;
        trayIcon=MakeIcon(); Icon=trayIcon;
        grid=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(17,10,17,9),ColumnCount=1,RowCount=13,BackColor=Color.Transparent};
        foreach(int h in new[]{40,35,0,0,0,0,0,0,0,0,0,235,26})grid.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        Controls.Add(grid);
        var head=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,Margin=new Padding(0),BackColor=Color.Transparent};
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,35));head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,35));
        var back=Button("‹");back.AccessibleName="Свернуть микшер";back.Click+=(s,e)=>{if(settingsOpen)ToggleSettings();else Hide();};head.Controls.Add(back,0,0);
        var title=new Label{Text="Микшер громкости",Font=new Font(Font.FontFamily,14,FontStyle.Bold),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(4,0,0,0)};
        head.Controls.Add(title,1,0);
        var gear=Button("⚙");gear.AccessibleName="Настройки устройств";gear.Click+=(s,e)=>ToggleSettings();head.Controls.Add(gear,2,0);
        grid.Controls.Add(head,0,0);
        BuildAppsHeader();
        boost=Slider(grid,2,"Усиление",0,12,0,out boostVal);
        listen=Slider(grid,3,"Наушники", -36,0,-15,out listenVal);
        broadcast=Slider(grid,4,"Второй выход", -36,0,0,out streamVal);
        var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0,1,0,0)};
        toggle=Button("Включить");toggle.Click+=(s,e)=>{if(route==null){if(mirrors.Count!=0||winBoosts.Count!=0){state.Text="Сначала выключи отдельные приложения в наушниках.";return;}if(Id(source)==""||Id(ears)==""){if(!settingsOpen)ToggleSettings();state.Text="Выбери источник и наушники.";}else StartRoute();}else StopRoute("Пауза · маршрут Mix выключен.");};
        actions.Controls.Add(toggle);grid.Controls.Add(actions,0,5);
        state=new Label{Text="Пауза",Dock=DockStyle.Fill,ForeColor=Muted,AutoEllipsis=true};grid.Controls.Add(state,0,6);
        source=Choice(grid,7,"Источник");ears=Choice(grid,8,"Наушники");stream=Choice(grid,9,"Второй выход");
        var lower=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0,1,0,0)};
        refresh=Button("Обновить");refresh.Click+=(s,e)=>RefreshDevices();
        var mixer=Button("Микшер Windows");mixer.Click+=(s,e)=>{try{Hide();System.Diagnostics.Process.Start("ms-settings:apps-volume");}catch{state.Text="Открой Параметры → Звук → Микшер громкости";}};
        lower.Controls.AddRange(new Control[]{refresh,mixer});grid.Controls.Add(lower,0,10);settings.Add(lower);
        legacy.AddRange(new[]{boost.Parent,listen.Parent,broadcast.Parent,actions,state});
        foreach(var c in settings.Concat(legacy))c.Visible=false;
        BuildAppsPane();SimpleCreate();
        boost.ValueChanged+=(s,e)=>Levels();listen.ValueChanged+=(s,e)=>Levels();broadcast.ValueChanged+=(s,e)=>Levels();
        stream.SelectedIndexChanged+=(s,e)=>broadcast.Enabled=Id(stream)!="";

        var menu=new ContextMenuStrip();
        menu.Items.Add("Открыть Mix",null,(s,e)=>ShowPanel());
        menu.Items.Add("Остановить звук Mix",null,(s,e)=>{PauseProfiles(true);StopMirrors();StopWinBoosts();StopRoute("Пауза");});
        menu.Items.Add("Возобновить сохранённые уровни",null,(s,e)=>PauseProfiles(false));
        menu.Items.Add("Выход",null,(s,e)=>{exit=true;Close();Application.ExitThread();});
        tray=new NotifyIcon{Visible=false,Icon=trayIcon,Text="Mix · аудио",ContextMenuStrip=menu};
        tray.MouseClick+=(s,e)=>{if(e.Button!=MouseButtons.Left)return;if(Visible){Hide();return;}if(!dismissed||unchecked(Environment.TickCount-lastDismiss)>260)ShowPanel();};
        timer=new System.Windows.Forms.Timer{Interval=600};
        timer.Tick+=(s,e)=>{if(route==null)return;if(route.Problem!=null){StopRoute("Остановлено: "+route.Problem);return;}int count=route.Frames;state.Text=count!=shownFrames?"Работает · звук поступает":"Работает · ждёт звук источника";shownFrames=count;};
        FormClosing+=(s,e)=>{FlushSavedLevels();if(!exit&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
        Levels();RefreshDevices();RestoreChoices();InitSavedLevels();
        ears.SelectionChangeCommitted+=(x,y)=>{autoEar=ears.SelectedIndex<=0;SaveChoices();};
        stream.SelectionChangeCommitted+=(x,y)=>{autoDesk=stream.SelectedIndex<=0;SaveChoices();};
        ears.SelectedIndexChanged+=(x,y)=>{StopMirrors();StopWinBoosts();appSignature=null;if(Visible&&!settingsOpen)RefreshApps();};
        stream.SelectedIndexChanged+=(x,y)=>{StopMirrors();StopWinBoosts();appSignature=null;if(Visible&&!settingsOpen)RefreshApps();};
    }
    public void InitTray(){tray.Visible=true;InitHot();if(WatchSaved){appTimer.Start();RefreshApps();}}

    const int ToolWindow=0x80;
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=ToolWindow;return p;}}
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr wnd,int key,ref int value,int size);
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);int round=2, border=unchecked((int)0xfffffffe);
        try{DwmSetWindowAttribute(Handle,33,ref round,4);DwmSetWindowAttribute(Handle,34,ref border,4);}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }
    protected override void OnPaintBackground(PaintEventArgs e){
        if(ClientRectangle.Width<1||ClientRectangle.Height<1){base.OnPaintBackground(e);return;}
        using(var b=new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,Bg,SystemInformation.HighContrast?Bg:Color.FromArgb(25,33,44),55))e.Graphics.FillRectangle(b,ClientRectangle);
    }
    static Point PositionFor(Rectangle bounds,Rectangle work,Size size,int gap){
        int right=work.Right-gap, bottom=work.Bottom-gap;
        int x=Math.Max(work.Left+gap,right-size.Width), y=Math.Max(work.Top+gap,bottom-size.Height);
        if(work.Left>bounds.Left&&work.Bottom==bounds.Bottom)x=work.Left+gap;
        if(work.Top>bounds.Top&&work.Bottom==bounds.Bottom)y=work.Top+gap;
        return new Point(x,y);
    }
    void PlacePanel(){var screen=Visible&&refExpanded?Screen.FromControl(this):Screen.FromPoint(Cursor.Position);Location=PositionFor(screen.Bounds,screen.WorkingArea,Size,10);}
    void SizeToContent(){
        if(AnimatingPanel&&!settingsOpen)return;
        if(settingsOpen&&!advancedOpen&&simple!=null){ClientSize=new Size(Px(522),Math.Min(Px(641),Screen.FromControl(this).WorkingArea.Height-20));return;}
        if(!settingsOpen&&refUi!=null){
            var screen=Visible&&refExpanded?Screen.FromControl(this):Screen.FromPoint(Cursor.Position);
            int work=Math.Max(1,screen.WorkingArea.Height-20);
            int pitch;int design=PanelMetrics(appRows.Controls.Count,(int)Math.Floor(work/RefScale),refExpanded,out pitch);refRowPitch=pitch;
            var size=new Size(Px(522),Math.Min(work,Px(design)));
            if(ClientSize!=size)ClientSize=size;RefLayout();return;
        }
        var h=grid.Padding.Vertical+grid.RowStyles.Cast<RowStyle>().Sum(x=>(int)Math.Ceiling(x.Height));
        if(ClientSize.Width!=Px(522))ClientSize=new Size(Px(522),ClientSize.Height);
        if(ClientSize.Height!=h)ClientSize=new Size(ClientSize.Width,h);
    }
    public void ShowPanel(){if(!Visible){SizeToContent();PlacePanel();BeginReveal();Show();RefreshApps();SizeToContent();PlacePanel();}Activate();}
    protected override void OnDeactivate(EventArgs e){
        base.OnDeactivate(e);
        if(!preview&&Visible&&(chooser==null||!chooser.DroppedDown)&&!source.DroppedDown&&!ears.DroppedDown&&!stream.DroppedDown){dismissed=true;lastDismiss=Environment.TickCount;Hide();}
    }
    protected override bool ProcessCmdKey(ref Message m,Keys keys){if(CaptureChord(keys))return true;if(keys==Keys.Escape){Hide();return true;}return base.ProcessCmdKey(ref m,keys);}

    void ToggleSettings(){
        StopPanelMotion();if(advancedOpen){advancedOpen=false;SimpleShow();return;}
        settingsOpen=!settingsOpen;
        if(settingsOpen)SimpleShow();else SimpleHide();
    }
    public void VerifyFlyout(string report){
        if(FormBorderStyle!=FormBorderStyle.None||ShowInTaskbar||!TopMost||(CreateParams.ExStyle&ToolWindow)==0)throw new Exception("Flyout flags");
        var p=PositionFor(new Rectangle(0,0,1920,1080),new Rectangle(0,0,1920,1040),new Size(400,278),10);
        var q=PositionFor(new Rectangle(-1920,0,1920,1080),new Rectangle(-1920,0,1920,1040),new Size(400,278),10);
        if(p!=new Point(1510,752)||q!=new Point(-410,752))throw new Exception("Panel anchor");
        var t=PositionFor(new Rectangle(0,0,1920,1080),new Rectangle(0,40,1920,1040),new Size(400,278),10);
        if(t.Y!=50)throw new Exception("Top taskbar");
        preview=true;Opacity=0;Location=new Point(-27000,-27000);Show();
        var live=WindowsMix.Scan(Id(ears));
        Func<string,string> ico=name=>live.Where(a=>a.Name.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0).Select(a=>a.Path).FirstOrDefault();
        appData=new[]{
            new AppSource("@system","Системные звуки",null,new uint[]{0},100,false,true),
            new AppSource("@test-1","Brave",ico("Brave"),new uint[]{32},100,false,false),
            new AppSource("@test-2","Утилита",ico("LEDKeeper"),new uint[]{33},100,false,false),
            new AppSource("@test-3","Slot",ico("Slot"),new uint[]{34},100,true,false),
            new AppSource("@test-5","Spotify",ico("Spotify"),new uint[]{35},100,false,false),
            new AppSource("@test-6","Stream Dock",ico("Stream Dock"),new uint[]{36},100,false,false),
            new AppSource("@test-7","Другое",null,new uint[]{37},100,false,false)
        };
        foreach(var a in appData)AddAppRow(a);
        FitApps();SizeToContent();PerformLayout();grid.PerformLayout();
        var compact=ClientSize.Height;
        if(grid.Visible||!refUi.Visible||!appPane.Visible||boost.Visible||ClientSize.Width!=Px(522)||ClientSize.Height!=Px(511))throw new Exception("Reference layout");
        if(refHead.Left!=Px(62)||refGear.Top!=Px(60)||appPane.Top!=Px(106))throw new Exception("Reference anchor");
        if(appRows.Controls.Count<3||appRows.Controls[2].Top!=Px(132))throw new Exception("Reference rows");

        using(var shot=new Bitmap(ClientSize.Width,ClientSize.Height)){
            DrawToBitmap(shot,new Rectangle(Point.Empty,ClientSize));shot.Save(Path.ChangeExtension(report,".png"));
        }
        ToggleSettings();PerformLayout();grid.PerformLayout();
        if(!grid.Visible||refUi.Visible||grid.RowStyles[10].Height<=0||source.Width<100||!source.Visible)throw new Exception("Settings layout");
        using(var shot=new Bitmap(ClientSize.Width,ClientSize.Height)){
            DrawToBitmap(shot,new Rectangle(Point.Empty,ClientSize));shot.Save(Path.ChangeExtension(report,".settings.png"));
        }
        ToggleSettings();
        if(ClientSize.Height<=0||settingsOpen)throw new Exception("Close settings");
        Hide();
    }
    static Button Button(string name){var b=new Button{Text=name,AutoSize=true,FlatStyle=FlatStyle.Flat,BackColor=Blue,ForeColor=Ink,Height=28,Margin=new Padding(0,0,5,0)};b.FlatAppearance.BorderSize=0;return b;}
    static TableLayoutPanel Row(int columns){var t=new TableLayoutPanel{Dock=DockStyle.Fill,Margin=new Padding(0),ColumnCount=columns};t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));if(columns==3)t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,66));return t;}
    static Label Caption(string name){return new Label{Text=name,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0)};}

    ComboBox Choice(TableLayoutPanel grid,int row,string name){
        var r=Row(2);
        var cb=new ComboBox{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=name,BackColor=Blue,ForeColor=Ink,FlatStyle=FlatStyle.Flat,DrawMode=DrawMode.OwnerDrawFixed};
        cb.DrawItem+=(s,e)=>{if(e.Index<0||e.Index>=cb.Items.Count)return;bool selected=(e.State&DrawItemState.Selected)!=0;using(var fill=new SolidBrush(selected?Color.FromArgb(53,78,101):Blue))e.Graphics.FillRectangle(fill,e.Bounds);var area=Rectangle.Inflate(e.Bounds,-4,0);TextRenderer.DrawText(e.Graphics,cb.Items[e.Index].ToString(),cb.Font,area,Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);e.DrawFocusRectangle();};
        r.Controls.Add(Caption(name),0,0);r.Controls.Add(cb,1,0);grid.Controls.Add(r,0,row);settings.Add(r);return cb;
    }
    MixSlider Slider(TableLayoutPanel grid,int row,string name,int min,int max,int value,out Label label){
        var r=new TableLayoutPanel{Dock=DockStyle.Fill,Margin=new Padding(0,1,0,1),ColumnCount=2,RowCount=2,BackColor=Color.Transparent};
        r.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));r.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,63));
        r.RowStyles.Add(new RowStyle(SizeType.Absolute,19));r.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var b=new MixSlider(min,max,value){Dock=DockStyle.Fill,AccessibleName=name,Margin=new Padding(0)};
        label=Caption("");label.TextAlign=ContentAlignment.MiddleRight;label.ForeColor=Muted;
        r.Controls.Add(Caption(name),0,0);r.Controls.Add(label,1,0);r.Controls.Add(b,0,1);r.SetColumnSpan(b,2);grid.Controls.Add(r,0,row);return b;
    }
    static string Id(ComboBox cb){var v=cb.SelectedItem as DeviceChoice;return v==null?"":v.Id;}
    static void Set(ComboBox cb,string id,int fallback){for(int i=0;i<cb.Items.Count;i++){if(((DeviceChoice)cb.Items[i]).Id==id){cb.SelectedIndex=i;return;}}cb.SelectedIndex=fallback;}
    bool autoEar=true,autoDesk=true;
    static DeviceChoice DefaultDesk(IEnumerable<DeviceChoice> choices,string ear){
        return choices.FirstOrDefault(d=>d.Id!=ear&&d.Name.IndexOf("(Realtek USB Audio)",StringComparison.OrdinalIgnoreCase)>=0&&!d.Name.StartsWith("Realtek Digital Output",StringComparison.OrdinalIgnoreCase))
            ??choices.FirstOrDefault(d=>d.Id!=ear&&(d.Name.StartsWith("Speakers (",StringComparison.OrdinalIgnoreCase)||d.Name.StartsWith("Динамики (",StringComparison.OrdinalIgnoreCase))&&d.Name.IndexOf("Headset",StringComparison.OrdinalIgnoreCase)<0&&d.Name.IndexOf("Logitech",StringComparison.OrdinalIgnoreCase)<0&&d.Name.IndexOf("VB-Audio",StringComparison.OrdinalIgnoreCase)<0);
    }
    void RefreshDevices(){
        if(route!=null)return;
        try{
            string s=Id(source), a=Id(ears), b=Id(stream), def="";
            var choices=new List<DeviceChoice>();
            using(var en=new MMDeviceEnumerator()){
                using(var d=en.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia))def=d.ID;
                foreach(var d in en.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))using(d){string name=WindowsMix.Friendly(d);if(name.Length>0)choices.Add(new DeviceChoice(name,d.ID));}
            }
            source.Items.Clear();ears.Items.Clear();stream.Items.Clear();
            source.Items.Add(new DeviceChoice("Выбери отдельный выход",""));
            ears.Items.Add(new DeviceChoice("Автоматически",""));
            stream.Items.Add(new DeviceChoice("Автоматически",""));
            foreach(var d in choices.OrderBy(x=>x.Name)){source.Items.Add(d);ears.Items.Add(d);stream.Items.Add(d);}
                        Set(source,s,0);
            Set(ears,autoEar?def:a,0);
            if(Id(ears)=="")Set(ears,def,0);
            var desk=DefaultDesk(choices,Id(ears));
            Set(stream,autoDesk?(desk==null?"":desk.Id):b,0);
            if(!autoDesk&&Id(stream)==""){autoDesk=true;Set(stream,desk==null?"":desk.Id,0);}
            broadcast.Enabled=Id(stream)!="";
            state.Text=choices.Count<2?"Для раздельного звука нужны два разных выхода.":"Пауза · выбери источник и наушники.";
        }catch(Exception e){state.Text="Устройства: "+e.Message;}
    }
    static readonly string SettingsPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DynamicIsland","OneAudio","route.txt");
    void RestoreChoices(){
        try{
            var info=new FileInfo(SettingsPath); if(!info.Exists||info.Length>4096)return;
            var ids=File.ReadAllLines(SettingsPath);
            if(ids.Length!=3)return;
                        Set(source,ids[0],0);
            if(!String.IsNullOrEmpty(ids[1])){Set(ears,ids[1],ears.SelectedIndex);autoEar=Id(ears)!=ids[1];}
            if(!String.IsNullOrEmpty(ids[2])&&ids[2]!=Id(ears)){Set(stream,ids[2],stream.SelectedIndex);autoDesk=Id(stream)!=ids[2];}
            if(autoDesk){var desk=DefaultDesk(stream.Items.Cast<DeviceChoice>().Where(d=>d.Id!=""),Id(ears));Set(stream,desk==null?"":desk.Id,0);}
        }catch{}
    }
    void SaveChoices(){
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            File.WriteAllLines(SettingsPath,new[]{Id(source),autoEar?"":Id(ears),autoDesk?"":Id(stream)});
        }catch{}
    }
    static string Db(int v){return v<=-36?"Выкл.":(v>0?"+":"")+v+" дБ";}
    void Levels(){
        boostVal.Text=Db(boost.Value);listenVal.Text=Db(listen.Value);streamVal.Text=Db(broadcast.Value);
        if(route!=null)route.SetLevels(boost.Value,listen.Value,broadcast.Value);
    }
    void StartRoute(){
        AudioRoute next=null;
        try{
            next=new AudioRoute(Id(source),Id(ears),Id(stream),boost.Value,listen.Value,broadcast.Value);

            next.Start();route=next;SaveChoices();timer.Start();toggle.Text="Пауза";
            source.Enabled=ears.Enabled=stream.Enabled=refresh.Enabled=false;
            state.Text="Маршрут включён.";
        }catch(Exception ex){if(next!=null)next.Dispose();state.Text=ex.Message;}
    }
    void StopRoute(string message){timer.Stop();if(route!=null){route.Dispose();route=null;}toggle.Text="Включить";source.Enabled=ears.Enabled=stream.Enabled=refresh.Enabled=true;state.Text=message;}
    protected override void Dispose(bool disposing){if(disposing){FlushSavedLevels();if(profileTimer!=null){profileTimer.Dispose();profileTimer=null;}ClosePercentEdit();if(panelMotion!=null){panelMotion.Stop();panelMotion.Dispose();panelMotion=null;}if(hotId!=0&&IsHandleCreated){UnregisterHotKey(Handle,hotId);hotId=0;}StopMirrors();StopWinBoosts();if(appTimer!=null)appTimer.Dispose();if(writes!=null)writes.Dispose();if(outputMeterTimer!=null)outputMeterTimer.Dispose();if(tips!=null)tips.Dispose();if(timer!=null){timer.Stop();timer.Dispose();}if(route!=null){route.Dispose();route=null;}if(tray!=null){tray.Visible=false;tray.Dispose();}if(trayIcon!=null)trayIcon.Dispose();}base.Dispose(disposing);}
}

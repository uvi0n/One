
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class ReferenceCanvas:Panel {
    public ReferenceCanvas(){SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);}
    protected override void OnPaintBackground(PaintEventArgs e) {
        var p=MixPalette.For(this);
        e.Graphics.Clear(p.Surface);
        using(var border=new Pen(p.Line))e.Graphics.DrawRectangle(border,0,0,Math.Max(0,Width-1),Math.Max(0,Height-1));
    }
}
sealed class MixPalette {
    internal readonly Color Surface,Card,Line,Ink,Muted,Track,Accent,Selected;
    internal static Color StockAccent {get{return Color.FromArgb(76,194,255);}}
    MixPalette(bool light,string hex){
        bool hc=SystemInformation.HighContrast;
        Surface=hc?SystemColors.Window:light?Color.FromArgb(250,250,251):Color.FromArgb(33,34,37);
        Card=hc?SystemColors.Control:light?Color.FromArgb(241,242,244):Color.FromArgb(42,43,47);
        Line=hc?SystemColors.WindowText:light?Color.FromArgb(197,201,207):Color.FromArgb(64,65,69);
        Ink=hc?SystemColors.WindowText:light?Color.FromArgb(30,34,42):Color.FromArgb(244,245,247);
        Muted=hc?SystemColors.WindowText:light?Color.FromArgb(80,87,98):Color.FromArgb(173,179,187);
        Track=hc?SystemColors.GrayText:light?Color.FromArgb(165,171,180):Color.FromArgb(80,84,91);
        string c=MixPreferences.CleanAccent(hex);
        Accent=hc?SystemColors.Highlight:c==""?StockAccent:Color.FromArgb(Convert.ToInt32(c.Substring(0,2),16),Convert.ToInt32(c.Substring(2,2),16),Convert.ToInt32(c.Substring(4,2),16));
        Selected=hc?SystemColors.Highlight:light?Color.FromArgb(223,226,231):Color.FromArgb(56,57,61);
    }
    static readonly MixPalette fallback=new MixPalette(false,"");
    internal static MixPalette For(Control c){var f=c.FindForm() as MixForm;return f==null||f.Palette==null?fallback:f.Palette;}
    internal static MixPalette Create(bool light,string hex){return new MixPalette(light,hex);}
    internal static GraphicsPath Rounded(float x,float y,float w,float h,float r){
        var path=new GraphicsPath();
        r=Math.Max(.5f,Math.Min(r,Math.Min(w,h)/2f));float d=r*2;
        path.AddArc(x,y,d,d,180,90);path.AddArc(x+w-d,y,d,d,270,90);path.AddArc(x+w-d,y+h-d,d,d,0,90);path.AddArc(x,y+h-d,d,d,90,90);path.CloseFigure();
        return path;
    }
}
sealed class ReferenceButton:Button{
    public readonly string Kind; public bool ActiveTab,Expanded;
    public float S=1;
    public ReferenceButton(string kind,string name){
        Kind=kind;AccessibleName=name;Text="";
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0; BackColor=Color.Transparent; Cursor=Cursors.Hand;
    }
    protected override void OnPaint(PaintEventArgs e){
        OnPaintBackground(e);
        var g=e.Graphics;g.ScaleTransform(S,S);g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var theme=MixPalette.For(this);
        Color ink=SystemInformation.HighContrast&&Kind=="head"&&ActiveTab?SystemColors.HighlightText:theme.Ink;
        if(Kind!="back"){
            float w=ClientSize.Width/S-1.6f,h=ClientSize.Height/S-1.6f;
            using(var path=MixPalette.Rounded(.8f,.8f,Math.Max(1,w),Math.Max(1,h),7))
            using(var fill=new SolidBrush(ActiveTab&&Kind=="head"?theme.Selected:theme.Card))
            using(var border=new Pen(theme.Line)){
                g.FillPath(fill,path);g.DrawPath(border,path);
            }
        }
        using(var p=new Pen(ink,1.45f))using(var b=new SolidBrush(ink)){
            p.StartCap=p.EndCap=LineCap.Round;
            if(Kind=="back"){g.DrawLine(p,6,16,22,16);g.DrawLines(p,new[]{new PointF(13.5f,8.5f),new PointF(6,16),new PointF(13.5f,23.5f)});}
            if(Kind=="sources"){
                if(ActiveTab)p.Color=theme.Accent;
                g.DrawLine(p,8,11,24,11);g.DrawLine(p,8,16,19,16);g.DrawLine(p,8,21,14,21);
                g.DrawLines(p,new[]{new PointF(17,21),new PointF(20,24),new PointF(25,18)});
            }
            if(Kind=="filter"){
                if(ActiveTab)p.Color=theme.Accent;
                g.DrawLines(p,new[]{new PointF(7,9),new PointF(25,9),new PointF(19,16),new PointF(19,22),new PointF(13,25),new PointF(13,16),new PointF(7,9)});
            }
            if(Kind=="expand"){
                float tip=Expanded?20.5f:11.5f,edge=Expanded?13.5f:18.5f;
                g.DrawLines(p,new[]{new PointF(9,edge),new PointF(16,tip),new PointF(23,edge)});
            }
            if(Kind=="gear"){
                PointF[] points=new PointF[48];
                for(int i=0;i<points.Length;i++){
                    var a=(i/48.0)*Math.PI*2;var r=(i%6==1||i%6==2||i%6==3)?8.3:6.5;
                    points[i]=new PointF(16+(float)(r*Math.Cos(a)),16+(float)(r*Math.Sin(a)));
                }
                g.DrawPolygon(p,points);g.DrawEllipse(p,13.3f,13.3f,5.4f,5.4f);
            }
            if(Kind=="head"){
                using(var font=new Font("Segoe UI Semibold",16,FontStyle.Regular,GraphicsUnit.Pixel))
                using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap})
                using(var shade=new SolidBrush(ActiveTab?ink:theme.Muted))
                    g.DrawString(Tag as string??"Звук ПК",font,shade,new RectangleF(0,0,Width/S,Height/S),fmt);
            }
        }
        if(Focused&&ShowFocusCues){g.ResetTransform();ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-1,-1));}
    }
}
sealed class ReferenceCaption:Control{
    public float S=1;
    public ReferenceCaption(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;AccessibleRole=AccessibleRole.StaticText;AccessibleName="Микшер громкости";}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;g.ScaleTransform(S,S);g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var theme=MixPalette.For(this);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var tile=MixPalette.Rounded(0,2,34,34,9))
        using(var border=new Pen(theme.Line))
        using(var fill=new SolidBrush(theme.Card))
        using(var lines=new Pen(theme.Accent,1.5f))
        using(var font=new Font("Segoe UI Semibold",27,FontStyle.Regular,GraphicsUnit.Pixel))
        using(var ink=new SolidBrush(theme.Ink)){
            g.FillPath(fill,tile);g.DrawPath(border,tile);
            for(int i=0;i<3;i++){float x=9+8*i,y=i==1?13:19+2*i;
                g.DrawLine(lines,x,9,x,y-3);g.DrawLine(lines,x,y+3,x,29);g.DrawEllipse(lines,x-2.5f,y-2.5f,5,5);
            }
            using(var fmt=(StringFormat)StringFormat.GenericTypographic.Clone())g.DrawString("Mix",font,ink,new PointF(45,0),fmt);
        }
    }
}
sealed class ReferenceKeys:Control{
    public float S=1;
    public ReferenceKeys(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;AccessibleRole=AccessibleRole.StaticText;AccessibleName="Win Ctrl V: системный микшер Windows";}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;g.ScaleTransform(S,S);g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var text=SystemInformation.HighContrast?SystemColors.WindowText:Color.FromArgb(232,233,234);
        using(var p=new Pen(Color.FromArgb(64,65,68),1.5f))
        using(var ink=new SolidBrush(text))
        using(var f=new Font("Segoe UI",16,FontStyle.Regular,GraphicsUnit.Pixel)){
            Box(g,p,0,0,22);Box(g,p,30,0,47);Box(g,p,85,0,22);
            for(int y=0;y<2;y++)for(int x=0;x<2;x++)g.FillRectangle(ink,5.7f+x*6.2f,4.7f+y*6.2f,5.1f,5.1f);
            using(var fmt=(StringFormat)StringFormat.GenericTypographic.Clone()){
                g.DrawString("CTRL",f,ink,new PointF(33,0),fmt);g.DrawString("V",f,ink,new PointF(90,0),fmt);
            }
        }
    }
    static void Box(Graphics g,Pen p,int x,int y,int w){using(var path=new GraphicsPath()){
        path.AddArc(x+1,y+1,6,6,180,90);path.AddArc(x+w-7,y+1,6,6,270,90);path.AddArc(x+w-7,y+16,6,6,0,90);path.AddArc(x+1,y+16,6,6,90,90);path.CloseFigure();g.DrawPath(p,path);
    }}
}
sealed class ReferenceScroll:Control{
    public int Position,View,Content;
    public float S=1;
    public event Action<int> Scrolled;
    public ReferenceScroll(){Cursor=Cursors.Hand;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;}
    protected override void OnPaint(PaintEventArgs e){
        if(Content<=View)return;var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        float top=Position*(Height/(float)Content),size=Math.Max(24*S,View*(Height/(float)Content));
        if(top+size>Height)top=Height-size;
        using(var pen=new Pen(Color.FromArgb(116,120,125),Math.Max(2,3*S))){pen.StartCap=pen.EndCap=LineCap.Round;g.DrawLine(pen,Width-2*S,top+2*S,Width-2*S,top+size-2*S);}
    }
    void MoveThumb(int y){if(Scrolled!=null&&Content>View)Scrolled((int)(Content*y/(float)Math.Max(1,Height)-View*.5f));}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){Capture=true;MoveThumb(e.Y);}}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture&&e.Button==MouseButtons.Left)MoveThumb(e.Y);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Capture=false;}
}
sealed partial class MixForm {
    ReferenceCanvas refUi;
    ReferenceButton refBack,refHead,refOther,refGear,refExpand,refIdle,refUnsupported;
    Label refStatus,refDevice,refSection,refAmount;
    Panel refLine,refFooter;
    ReferenceKeys refKeys;
    ReferenceCaption refTitle;
    ReferenceScroll refScroll;
    int refOffset,refRowPitch=63;bool refExpanded;
    float refScaleCache;float RefScale{get{if(refScaleCache>0)return refScaleCache;if(!IsHandleCreated)return 1f;try{return refScaleCache=Math.Max(.55f,Math.Min(2.5f,GetDpiForWindow(Handle)/144f));}catch{return 1f;}}}
    int Px(float n){return (int)Math.Round(n*RefScale);}
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr wnd);
    void RefCreate(){
        refUi=new ReferenceCanvas{Dock=DockStyle.Fill};
        refBack=new ReferenceButton("back","Назад");refBack.Click+=(s,e)=>Hide();
        refHead=new ReferenceButton("head","Звук ПК");refHead.Click+=(s,e)=>SelectAppTab(false);
        refOther=new ReferenceButton("head","Наушники");refOther.Tag="Наушники";refOther.Click+=(s,e)=>SelectAppTab(true);
        refExpand=new ReferenceButton("expand","Развернуть список источников");refExpand.Click+=(s,e)=>ToggleExpand();
        refIdle=new ReferenceButton("filter","Скрыть неактивные источники");refIdle.Click+=(s,e)=>ToggleHideIdle();
        refUnsupported=new ReferenceButton("sources","Скрыть нерегулируемые источники");refUnsupported.Click+=(s,e)=>ToggleHideUnsupported();
        refGear=new ReferenceButton("gear","Настройки устройств");refGear.Click+=(s,e)=>ToggleSettings();
        refKeys=new ReferenceKeys();refTitle=new ReferenceCaption();refScroll=new ReferenceScroll();
        refDevice=new Label{BackColor=Color.Transparent,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,AccessibleName="Устройство вывода"};
        refSection=new Label{BackColor=Color.Transparent,Text="Приложения",TextAlign=ContentAlignment.MiddleLeft};
        refAmount=new Label{BackColor=Color.Transparent,Text="Громкость",TextAlign=ContentAlignment.MiddleRight};
        refLine=new Panel();refFooter=new Panel();
        foreach(var cb in new[]{ears,stream})cb.SelectedIndexChanged+=(s,e)=>UpdateReferenceDevice();
        refScroll.Scrolled+=ReferenceOffset;
        tips.SetToolTip(refHead,"Уровень отдельного выхода ПК, не наушников");tips.SetToolTip(refKeys,"Win + Ctrl + V открывает системный микшер Windows.");
        refStatus=new Label{BackColor=Color.Transparent,ForeColor=Muted,AutoEllipsis=true,Text="Громкость сохраняется автоматически"};
        refUi.Controls.AddRange(new Control[]{refHead,refOther,refGear,refTitle,refDevice,refSection,refAmount,refLine,refFooter,appPane,refScroll,refStatus,refUnsupported,refIdle,refExpand});
        Controls.Add(refUi);refUi.BringToFront();grid.Visible=false;
        refUi.MouseWheel+=(s,e)=>ReferenceWheel(e);appPane.MouseWheel+=(s,e)=>ReferenceWheel(e);UpdateExpand();
        RefLayout();
    }
    void UpdateIdleButton(){
        if(refIdle==null)return;
        refIdle.ActiveTab=userLevels.HideIdle;
        refIdle.AccessibleName=userLevels.HideIdle?"Показывать тихие источники":"Скрыть тихие источники";
        tips.SetToolTip(refIdle,refIdle.AccessibleName);
        refIdle.Invalidate();
        refUnsupported.ActiveTab=userLevels.HideUnsupported;
        refUnsupported.AccessibleName=userLevels.HideUnsupported?"Показать нерегулируемые источники":"Скрыть нерегулируемые источники";
        tips.SetToolTip(refUnsupported,refUnsupported.AccessibleName);
        refUnsupported.Invalidate();
    }
    internal static int PanelMetrics(int items,int workHeight,bool expanded,out int pitch){
        int height=Math.Max(1,workHeight);pitch=63;
        if(!expanded||items<=0)return Math.Min(511,height);
        pitch=Math.Max(52,Math.Min(63,(height-206)/Math.Max(1,items)));
        return Math.Min(height,Math.Max(511,205+items*pitch));
    }
    void UpdateExpand(){
        if(refExpand==null)return;
        refExpand.Expanded=refExpanded;
        refExpand.AccessibleName=refExpanded?"Свернуть список источников":"Развернуть список источников";
        tips.SetToolTip(refExpand,refExpand.AccessibleName);
        refExpand.Invalidate();
    }
    System.Windows.Forms.Timer panelMotion;
    Action motionEnd;
    bool AnimatingPanel;
    static double EaseMotion(double t){t=Math.Max(0,Math.Min(1,t));double left=1-t;return 1-left*left*left;}
    void StopPanelMotion(){
        if(panelMotion!=null){panelMotion.Stop();panelMotion.Dispose();panelMotion=null;}
        var end=motionEnd;motionEnd=null;
        if(end!=null)end();
    }
    void StartPanelMotion(int ms,Action<double> step,Action finish){
        StopPanelMotion();motionEnd=finish;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var timer=new System.Windows.Forms.Timer{Interval=16};panelMotion=timer;
        timer.Tick+=(sender,args)=>{
            if(IsDisposed||Disposing)return;
            double progress=clock.Elapsed.TotalMilliseconds/ms;
            if(progress>=1||!Visible){StopPanelMotion();return;}
            step(EaseMotion(progress));
        };
        timer.Start();
    }
    void BeginReveal(){
        if(preview||!SystemInformation.IsMenuAnimationEnabled)return;
        Opacity=.84;
        StartPanelMotion(115,t=>Opacity=.84+.16*t,()=>Opacity=1);
    }
    void ToggleExpand(){
        if(settingsOpen)return;
        StopPanelMotion();
        var screen=Screen.FromControl(this);
        var before=Bounds;
        refExpanded=!refExpanded;userLevels.Expanded=refExpanded;MarkProfiles();UpdateExpand();refOffset=0;
        SizeToContent();
        if(!Visible||preview)return;
        var work=screen.WorkingArea;
        int bottom=Math.Min(before.Bottom,work.Bottom-10), left=before.Left;
        var after=new Rectangle(left,Math.Max(work.Top+10,bottom-Height),Width,Height);
        if(!SystemInformation.IsMenuAnimationEnabled||Math.Abs(after.Height-before.Height)<2){Bounds=after;return;}
        AnimatingPanel=true;
        Bounds=before;RefLayout();
        StartPanelMotion(140,t=>{
            int h=(int)Math.Round(before.Height+(after.Height-before.Height)*t);
            Bounds=new Rectangle(left,Math.Max(work.Top+10,bottom-h),after.Width,h);
            RefLayout();
        },()=>{
            AnimatingPanel=false;
            Bounds=after;RefLayout();
        });
    }
    void ReferenceWheel(MouseEventArgs e){ReferenceOffset(refOffset-Math.Sign(e.Delta)*Px(66));}
    void ReferenceOffset(int value){
        int total=Px(appRows.Controls.Count*refRowPitch);
        refOffset=Math.Max(0,Math.Min(Math.Max(0,total-appPane.Height),value));
        appRows.Location=new Point(0,-refOffset);
        refScroll.Position=refOffset;refScroll.View=appPane.Height;refScroll.Content=total;
        refScroll.Visible=total>appPane.Height;refScroll.Invalidate();
    }
    void RefLayout(){
        if(refUi==null||settingsOpen)return;
        float sc=RefScale;
        refBack.S=refHead.S=refOther.S=refGear.S=refExpand.S=refIdle.S=refUnsupported.S=refKeys.S=refTitle.S=refScroll.S=sc;
        SetRefBounds(refTitle,19,14,297,40);
        SetRefBounds(refUnsupported,377,17,36,33);SetRefBounds(refIdle,420,17,36,33);SetRefBounds(refGear,463,17,36,33);
        SetRefBounds(refHead,19,63,239,36);SetRefBounds(refOther,262,63,238,36);
        SetRefBounds(refDevice,20,105,477,26);SetRefBounds(refLine,20,136,480,1);
        SetRefBounds(refSection,20,143,285,23);SetRefBounds(refAmount,362,143,138,23);
        int designH=Math.Max(1,(int)Math.Round(ClientSize.Height/RefScale));int viewport=Math.Max(1,designH-205);
        SetRefBounds(appPane,0,169,510,viewport);SetRefBounds(refScroll,510,169,8,Math.Max(1,viewport-3));
        SetRefBounds(refFooter,1,designH-36,520,1);SetRefBounds(refStatus,20,designH-33,435,28);SetRefBounds(refExpand,470,designH-31,30,27);
        SetDesignLabel(refDevice,15,false);SetDesignLabel(refSection,15,true);SetDesignLabel(refAmount,13,false);SetDesignLabel(refStatus,13,false);
        refLine.BackColor=refFooter.BackColor=Palette.Line;UpdateReferenceDevice();
        appRows.Size=new Size(appPane.Width,Math.Max(1,Px(appRows.Controls.Count*refRowPitch)));
        for(int i=0;i<appRows.Controls.Count;i++){
            var row=appRows.Controls[i];SetRefBounds(row,0,i*refRowPitch,517,refRowPitch);
            if(row.Controls.Count==0&&row is Label){SetRefBounds(row,15,i*refRowPitch,486,refRowPitch);continue;}
            if(row.Controls.Count>=5){
                SetRefBounds(row.Controls[0],20,10,36,36);
                int y=Math.Min(59,refRowPitch)-25;
                SetRefBounds(row.Controls[1],64,y,355,20);
                SetRefBounds(row.Controls[2],425,0,76,Math.Min(52,refRowPitch-1));
                var amount=(Label)row.Controls[2];amount.Padding=new Padding(0,0,Px(2),0);
                SetDesignLabel(amount,15,false);
                SetRefBounds(row.Controls[3],387,13,28,8);
                SetRefBounds(row.Controls[4],70,5,308,23);SetDesignLabel((Label)row.Controls[4],16,true);
                var slider=(MixSlider)row.Controls[1];slider.ReferenceScale=sc;
            }
        }
        refHead.Tag="Звук ПК";refHead.ActiveTab=!headphoneMode;refOther.ActiveTab=headphoneMode;
        refHead.Invalidate();refOther.Invalidate();
        ReferenceOffset(refOffset);
    }
    void UpdateReferenceDevice(){
        if(refDevice==null)return;
        var item=(headphoneMode?ears:stream).SelectedItem as DeviceChoice;
        refDevice.Text=item==null||String.IsNullOrEmpty(item.Id)?"Выход не выбран":item.Name;
        if(preview&&item==null)refDevice.Text="Наушники · устройство Windows";
        if(tips!=null)tips.SetToolTip(refDevice,refDevice.Text);
    }
    void SetDesignLabel(Label label,int pixels,bool bold){
        label.ForeColor=bold?Palette.Ink:Palette.Muted;
        if(Math.Abs(label.Font.Size-Px(pixels))<.01&&label.Font.Bold==bold)return;
        var old=label.Tag as Font;
        var font=new Font("Segoe UI",Math.Max(1,Px(pixels)),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        label.Font=font;label.Tag=font;
        if(old==null)label.Disposed+=(sender,args)=>{var owned=label.Tag as Font;if(owned!=null)owned.Dispose();};
        else old.Dispose();
    }
    void SetRefBounds(Control c,int x,int y,int w,int h){c.Bounds=new Rectangle(Px(x),Px(y),Px(w),Px(h));}
}

sealed class OutputMeter:Control{
    internal int Peak {get;private set;}
    public OutputMeter(){
        Peak=-2;
        AccessibleRole=AccessibleRole.Indicator;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.SupportsTransparentBackColor,true);
        BackColor=Color.Transparent;
    }
    public bool SetPeak(int value){
        value=Math.Max(-1,Math.Min(1000,value));
        if(value==Peak)return false;
        bool availabilityChanged=(value<0)!=(Peak<0)||Peak==-2;
        int before=Segments(Peak);Peak=value;
        if(availabilityChanged||Segments(value)!=before)Invalidate();
        return availabilityChanged;
    }
    static int Segments(int peak){return peak<=0?0:Math.Min(5,1+(int)(Math.Sqrt(peak/1000f)*5));}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        float w=Width/5f,h=Math.Max(1f,Height*.5f),y=(Height-h)/2f;
        bool hc=SystemInformation.HighContrast;
        using(var quiet=new SolidBrush(hc?SystemColors.GrayText:MixPalette.For(this).Track))
        using(var input=new SolidBrush(hc?SystemColors.Highlight:MixPalette.For(this).Accent)){
            if(Peak<0){e.Graphics.FillRectangle(quiet,w*1.65f,y,w*1.7f,Math.Max(1,Height*.25f));return;}
            int filled=Segments(Peak);
            for(int i=0;i<5;i++)e.Graphics.FillRectangle(i<filled?input:quiet,i*w,y,Math.Max(1f,w*.67f),h);
        }
    }
}

sealed class ReferenceAppIcon:Control{
    readonly Image bmp;
    readonly bool system;
    public ReferenceAppIcon(Image image,bool isSystem){
        bmp=image; system=isSystem;AccessibleRole=AccessibleRole.Graphic;
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint|ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        var palette=MixPalette.For(this);
        using(var path=MixPalette.Rounded(1,1,Width-2,Height-2,Width*.22f))
        using(var bg=new SolidBrush(palette.Card))
        using(var border=new Pen(palette.Line)){g.FillPath(bg,path);g.DrawPath(border,path);}
        if(!system){if(bmp!=null){int pad=Math.Max(2,Width/6);g.DrawImage(bmp,new Rectangle(pad,pad,Width-pad*2,Height-pad*2));}return;}
        g.ScaleTransform(Width/24f,Height/24f);
        using(var p=new Pen(palette.Ink,1.6f))
        using(var path=new GraphicsPath()){
            path.AddArc(5,1.3f,4,4,180,90);path.AddArc(15,1.3f,4,4,270,90);path.AddArc(15,18.3f,4,4,0,90);path.AddArc(5,18.3f,4,4,90,90);path.CloseFigure();
            g.DrawPath(p,path);g.DrawEllipse(p,10.5f,5.2f,3,3);g.DrawEllipse(p,9,11.8f,6,6);
        }
    }
}










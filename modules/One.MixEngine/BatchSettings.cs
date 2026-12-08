
using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed partial class MixForm {
    ReferenceCanvas simple;
    Label deviceText, winText, spareText, keyStatus;
    Button keyButton;
    ComboBox chooser;
    bool pickingKey;
    int hotId;
    uint hotModifiers,hotVirtualKey;
    const int HotA=0x5C31,HotB=0x5C32;
    static readonly string HotPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DynamicIsland","OneAudio","hotkey.txt");
    [DllImport("user32.dll",SetLastError=true)] static extern bool RegisterHotKey(IntPtr h,int id,uint modifiers,uint key);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UnregisterHotKey(IntPtr h,int id);
    static string KeyName(uint mods,uint k){
        return ((mods&2)!=0?"Ctrl + ":"")+((mods&1)!=0?"Alt + ":"")+((mods&4)!=0?"Shift + ":"")+((mods&8)!=0?"Win + ":"")+((Keys)k).ToString();
    }
    bool BindHot(uint mods,uint v,bool save){
        if(!ValidChord(mods,v))return false;
        if(hotId!=0&&mods==hotModifiers&&v==hotVirtualKey)return true;
        int next=hotId==HotA?HotB:HotA;
        if(!RegisterHotKey(Handle,next,mods|0x4000,v))return false;
        if(hotId!=0)UnregisterHotKey(Handle,hotId);
        hotId=next;hotModifiers=mods;hotVirtualKey=v;
        if(save)try{Directory.CreateDirectory(Path.GetDirectoryName(HotPath));File.WriteAllText(HotPath,mods+" "+v);}catch{}
        return true;
    }
    static bool ValidChord(uint mods,uint key){
        return (mods&~15u)==0&&(mods&11)!=0&&(
            (key>='A'&&key<='Z')||(key>='0'&&key<='9')||(key>=0x71&&key<=0x7a));
    }
    void InitHot(){
        uint mods=7,key=(uint)Keys.M;
        try{
            var f=new FileInfo(HotPath);
            if(f.Exists&&f.Length<=96){
                var a=File.ReadAllText(HotPath).Split(' ');uint m,v;
                if(a.Length==2&&UInt32.TryParse(a[0],out m)&&UInt32.TryParse(a[1],out v)&&ValidChord(m,v)){mods=m;key=v;}
            }
        }catch{}
        BindHot(mods,key,false);
        UpdateHot();
    }
    void UpdateHot(){if(keyButton!=null)keyButton.Text=hotId==0?"Назначить":KeyName(hotModifiers,hotVirtualKey);}
    bool CaptureChord(Keys keys){
        if(!pickingKey)return false;
        var k=keys&Keys.KeyCode;
        if(k==Keys.Escape){pickingKey=false;UpdateHot();keyStatus.Text="Запись отменена.";return true;}
        if(k==Keys.ControlKey||k==Keys.ShiftKey||k==Keys.Menu||k==Keys.LWin||k==Keys.RWin)return true;
        uint m=0;if((keys&Keys.Control)!=0)m|=2;if((keys&Keys.Alt)!=0)m|=1;if((keys&Keys.Shift)!=0)m|=4;
        if(!ValidChord(m,(uint)k)){keyStatus.Text="Нужны Ctrl или Alt и буква, цифра либо F2–F11.";return true;}
        if(!BindHot(m,(uint)k,true)){keyStatus.Text="Сочетание занято. Нажми другое.";return true;}
        pickingKey=false;keyStatus.Text="Свободно. Сочетание сохранено.";UpdateHot();return true;
    }
    protected override void WndProc(ref Message m){if(m.Msg==0x02E0)refScaleCache=0;
        if(m.Msg==0x312&&m.WParam.ToInt32()==hotId&&hotId!=0){
            if(Visible){pickingKey=false;Hide();}else ShowPanel();
            return;
        }
        base.WndProc(ref m);
    }
    void SimpleCreate(){
        simple=new ReferenceCanvas{Dock=DockStyle.Fill,Visible=false};
        simple.Paint+=(s,e)=>{
            var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            foreach(var r in new[]{new Rectangle(15,86,492,76),new Rectangle(15,170,492,76),new Rectangle(15,254,492,76),new Rectangle(15,399,492,90),new Rectangle(15,497,492,123)}){
                int x=Px(r.X),y=Px(r.Y)+simple.AutoScrollPosition.Y,w=Px(r.Width),h=Px(r.Height),d=Px(15);
                using(var path=new System.Drawing.Drawing2D.GraphicsPath())using(var fill=new SolidBrush(Palette.Card))using(var border=new Pen(Palette.Line)){
                    path.AddArc(x,y,d,d,180,90);path.AddArc(x+w-d,y,d,d,270,90);path.AddArc(x+w-d,y+h-d,d,d,0,90);path.AddArc(x,y+h-d,d,d,90,90);path.CloseFigure();
                    g.FillPath(fill,path);g.DrawPath(border,path);
                }
            }
        };
        Controls.Add(simple);
    }
    Label SimpleLabel(string value,int x,int y,int w,int h,int size,bool title=false){
        var t=new Label{Text=value,Font=new Font(title?"Segoe UI Semibold":"Segoe UI",Px(size),FontStyle.Regular,GraphicsUnit.Pixel),
            ForeColor=title?Palette.Ink:Palette.Muted,BackColor=Color.Transparent,AutoEllipsis=false,TextAlign=ContentAlignment.TopLeft,Margin=new Padding(0)};
        SetRefBounds(t,x,y,w,h);simple.Controls.Add(t);return t;
    }
    Button SimpleButton(string value,int x,int y,int w,int h,Action action){
        var b=Button(value);b.AutoSize=false;b.Font=new Font("Segoe UI",Px(15),FontStyle.Regular,GraphicsUnit.Pixel);
        b.BackColor=Palette.Card;b.ForeColor=Palette.Ink;b.FlatAppearance.BorderSize=1;b.FlatAppearance.BorderColor=Palette.Line;
        SetRefBounds(b,x,y,w,h);b.Click+=(s,e)=>action();simple.Controls.Add(b);return b;
    }
    void ChooseDevice(bool headphones){
        if(route!=null){winText.Text="Останови расширенный режим перед сменой устройства.";return;}
        if(chooser!=null){chooser.Dispose();chooser=null;}
        var cb=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,AccessibleName=headphones?"Устройство наушников":"Отдельный выход ПК",BackColor=Palette.Card,ForeColor=Palette.Ink};
        chooser=cb;
        var sourceBox=headphones?ears:stream;
        foreach(var a in sourceBox.Items)cb.Items.Add(a);
        cb.SelectedIndex=sourceBox.SelectedIndex;
        SetRefBounds(cb,27,headphones?128:211,464,38);simple.Controls.Add(cb);cb.BringToFront();
        cb.SelectionChangeCommitted+=(s,e)=>{
            sourceBox.SelectedIndex=cb.SelectedIndex;if(headphones)autoEar=cb.SelectedIndex==0;else autoDesk=cb.SelectedIndex==0;if(autoEar||autoDesk)RefreshDevices();
            SaveChoices();UpdateSimpleText();
        };
        cb.DropDownClosed+=(s,e)=>{if(chooser==cb){chooser=null;cb.Dispose();}};
        cb.Focus();cb.DroppedDown=true;
    }
    void UpdateSimpleText(){
        if(deviceText!=null)deviceText.Text=Id(ears)==""?"Нет доступного выхода":(autoEar?"Авто: ":"")+ears.SelectedItem.ToString();
        if(winText!=null)winText.Text=Id(stream)==""?"Отдельный выход не найден":(autoDesk?"Авто: ":"")+stream.SelectedItem.ToString();
        if(deviceText!=null)tips.SetToolTip(deviceText,deviceText.Text);if(winText!=null)tips.SetToolTip(winText,winText.Text);
        if(spareText!=null)try{
            using(var en=new NAudio.CoreAudioApi.MMDeviceEnumerator()){
                string id;var name=EarLease.SpareName(en,Id(ears),out id);spareText.Text=name==null?"Свободный Realtek Digital Output не найден":"Авто: "+name;
            }
        }catch{spareText.Text="Не удалось проверить служебный выход";}
    }
    void SimpleShow(){
        if(simple==null)return;
        foreach(var c in simple.Controls.Cast<Control>().ToArray())c.Dispose();
        chooser=null;pickingKey=false;grid.Visible=false;refUi.Visible=false;
        ClientSize=new Size(Px(522),Math.Min(Px(641),Screen.FromControl(this).WorkingArea.Height-20));simple.AutoScroll=ClientSize.Height<Px(641);simple.AutoScrollMinSize=simple.AutoScroll?new Size(0,Px(636)):Size.Empty;simple.Visible=true;simple.BringToFront();
        var back=new ReferenceButton("back","Назад"){S=RefScale};SetRefBounds(back,12,5,32,32);simple.Controls.Add(back);back.Click+=(s,e)=>ToggleSettings();
        SimpleLabel("Настройки Mix",61,10,430,33,21,true);
        SimpleLabel("Устройства",16,62,450,30,21,true);
        SimpleLabel("Наушники · что слышишь ты",30,97,352,25,17,true);
        deviceText=SimpleLabel("",30,126,356,23,14);deviceText.AutoEllipsis=true;
        SimpleButton("Выбрать",399,108,93,35,()=>ChooseDevice(true));
        SimpleLabel("Звук ПК · отдельные динамики",30,181,360,25,17,true);
        winText=SimpleLabel("",30,210,356,23,14);winText.AutoEllipsis=true;
        SimpleButton("Выбрать",399,192,93,35,()=>ChooseDevice(false));
        SimpleLabel("Служебный выход · разделяет звук",30,265,448,25,17,true);
        spareText=SimpleLabel("",30,294,460,30,14);
        SimpleLabel("Не назначай служебный выход основным в Windows. Mix сам перенаправляет выбранное приложение.",27,340,466,54,14);
        SimpleLabel("Горячая клавиша",29,409,450,28,17,true);
        keyButton=SimpleButton("",260,435,232,34,()=>{pickingKey=true;keyButton.Text="Нажми сочетание…";keyStatus.Text="Например: Ctrl + Alt + Shift + M";});
        keyStatus=SimpleLabel(hotId==0?"Назначь сочетание.":"Открывает панель Mix.",30,441,223,40,14);
        SimpleLabel("Оформление",29,502,180,22,17,true);
        var dark=SimpleButton(userLevels.Light?"Тёмная":"✓ Тёмная",185,501,146,29,()=>ChangeDesignTheme(false,userLevels.Accent));
        var light=SimpleButton(userLevels.Light?"✓ Светлая":"Светлая",336,501,155,29,()=>ChangeDesignTheme(true,userLevels.Accent));
        (userLevels.Light?light:dark).BackColor=Palette.Selected;
        SimpleLabel("Акцент",29,545,80,22,15,true);
        int sx=118;
        foreach(var hex in new[]{"","F0A991","A6D9CD","C6ADFF"}){
            string value=hex;bool selected=String.Equals(userLevels.Accent,hex,StringComparison.OrdinalIgnoreCase);
            var swatch=SimpleButton(selected?"✓":"",sx,539,34,31,()=>ChangeDesignTheme(userLevels.Light,value));
            swatch.AccessibleName=hex==""?"Исходный синий акцент":hex=="F0A991"?"Персиковый акцент":hex=="A6D9CD"?"Мятный акцент":"Лиловый акцент";
            var color=MixPalette.Create(userLevels.Light,hex).Accent;
            if(!SystemInformation.HighContrast){swatch.BackColor=color;swatch.ForeColor=color.GetBrightness()>.53f?Color.Black:Color.White;}
            tips.SetToolTip(swatch,swatch.AccessibleName);sx+=44;
        }
        var rgb=new TextBox{MaxLength=7,Text=userLevels.Accent==""?"":"#"+userLevels.Accent,ForeColor=Palette.Ink,BackColor=Palette.Surface,
            AccessibleName="Свой акцент в формате HEX",Font=new Font("Segoe UI",Px(15),FontStyle.Regular,GraphicsUnit.Pixel)};
        SetRefBounds(rgb,299,544,92,27);simple.Controls.Add(rgb);
        var help=SimpleLabel("Свой цвет: #RRGGBB. Синяя кнопка возвращает стандартный цвет.",29,582,458,28,13);
        SimpleButton("Применить",400,539,91,31,()=>{var c=MixPreferences.CleanAccent(rgb.Text);if(c==""){help.Text="Введи шесть шестнадцатеричных цифр, например #F0A991.";return;}ChangeDesignTheme(userLevels.Light,c);});
        UpdateHot();UpdateSimpleText();if(Visible&&!preview)PlacePanel();
    }
    bool advancedOpen;
    void LegacyLayout(){
        var scale=RefScale;
        for(int i=2;i<=10;i++)grid.RowStyles[i].Height=(float)Math.Round((i<=4?47:i==5?35:i==6?23:35)*scale);
        foreach(var c in settings.Concat(legacy))c.Visible=true;
        grid.RowStyles[11].Height=0;appInfo.Visible=true;
        SizeToContent();if(Visible&&!preview)PlacePanel();
    }
    void SimpleHide(){
        pickingKey=false;advancedOpen=false;simple.Visible=false;grid.Visible=false;refUi.Visible=true;
        foreach(var c in settings.Concat(legacy))c.Visible=false;
        ResetAppView(); SizeToContent();if(Visible&&!preview)PlacePanel();
    }
    public void VerifyBatch(string filename){
        var audible=new AppSource("@sound","Тест",null,new uint[]{12},100,false,false,active:true,signal:true);
        var silent=new AppSource("@sound","Тест",null,new uint[]{12},100,false,false,active:true,signal:false);
        var quiet=new AppSource("@quiet","Тихо",null,new uint[]{13},100,false,false,active:true,signal:false);
        var meters=new Dictionary<string,long>();
        if(FilterRows(new[]{audible,quiet},true,true,10,meters).Length!=1||
           FilterRows(new[]{silent,quiet},true,true,5010,meters).Length!=1||
           FilterRows(new[]{silent,quiet},true,true,5511,meters).Length!=0||
           FilterRows(new[]{silent,quiet},false,true,5512,meters).Length!=2||
           FilterRows(new[]{audible,quiet},true,true,5513,meters).Length!=1)throw new Exception("Idle filter hold, reappear and bypass");
        var roundTrip=Path.Combine(Path.GetDirectoryName(filename),"preferences-test.txt");
        var prefs=new MixPreferences{Expanded=true,Paused=false,HideIdle=true,HideUnsupported=true};
        if(!prefs.Set(@"C:\Example\Spotify.exe",113,true)||!prefs.Set(@"C:\Example\Spotify.exe",87,false)||!prefs.Set(@"C:\Example\Brave.exe",0,true)||prefs.Set("@system",50,true))throw new Exception("Saved levels validation");
        var oldPath=Path.Combine(Path.GetDirectoryName(filename),"preferences-v2-test.txt");
        File.WriteAllLines(oldPath,new[]{"mix-levels-v2","1","0","1",Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(@"C:\Example\Spotify.exe"))+"\t113\t87"});
        var oldPrefs=MixPreferences.Load(oldPath);
        if(!oldPrefs.HideIdle||oldPrefs.HideUnsupported||oldPrefs.For(@"C:\Example\Spotify.exe").Desk!=87)throw new Exception("V2 preferences migration");
        prefs.Save(roundTrip);
        var restored=MixPreferences.Load(roundTrip);
        if(!restored.Expanded||!restored.HideIdle||!restored.HideUnsupported||restored.Paused||restored.For(@"c:\example\spotify.exe").Head!=113||restored.For(@"C:\Example\Spotify.exe").Desk!=87||restored.For(@"C:\Example\Brave.exe").Head!=0)throw new Exception("Independent volume persistence");
        restored.Paused=true;restored.Save(roundTrip);
        if(!MixPreferences.Load(roundTrip).Paused)throw new Exception("Explicit pause must survive restart");
        File.WriteAllText(roundTrip,"damaged");if(MixPreferences.Load(roundTrip).For(@"C:\Example\Spotify.exe").Desk!=87)throw new Exception("Corrupt preference fallback");
        if(MixSlider.MaxPercent!=1600||
           Math.Abs(MixSlider.ToTrack(100)-MixSlider.UnityTrack)>0.001||MixSlider.FromTrack(MixSlider.UnityTrack)!=100||MixSlider.FromTrack(1)!=1600||
           !ValidChord(7,(uint)Keys.M)||ValidChord(0,(uint)Keys.M))throw new Exception("Scale or hotkey policy");
        if(refOther==null||refHead==null||refKeys.Parent!=null)throw new Exception("Tabs");
        if(Math.Abs(AppMirror.PercentGain(1000,100)-10)>0.001||AppMirror.PercentGain(1000,0)!=0)throw new Exception("Gain limits");
        foreach(int mark in new[]{25,50,100,200,300,500}){
            double n=MixSlider.ToTrack(mark);int detent=-1; if(mark==100){if(MixSlider.SnapTrack(n+3.8/420,420,1,ref detent)!=100||MixSlider.SnapTrack(n+5.8/420,420,1,ref detent)!=100||MixSlider.SnapTrack(n+7.0/420,420,1,ref detent)==100)throw new Exception("Stronger 100 percent magnet");continue;}
            if(MixSlider.SnapTrack(n+1.6/420,420,1,ref detent)!=mark||
               MixSlider.SnapTrack(n+3.0/420,420,1,ref detent)!=mark||
               MixSlider.SnapTrack(n+5.0/420,420,1,ref detent)==mark||
               MixSlider.SnapTrack(n+2.6/420,420,1,ref detent)==mark||
               MixSlider.SnapTrack(n-1.6/420,420,1,ref detent)!=mark)throw new Exception("Magnetic detent "+mark);
        }
        for(int p=0;p<=MixSlider.MaxPercent;p++)if(MixSlider.FromTrack(MixSlider.ToTrack(p))!=p)throw new Exception("Scale roundtrip "+p);
        if(Math.Abs(AppMirror.PercentGain(1600,100)-16)>0.001||Math.Abs(DSP.Level(.005f,AppMirror.PercentGain(1600,100))-.08f)>0.0001||DSP.Level(.9f,16)>.95f)throw new Exception("Safe gain headroom");
        int pitch;
        if(PanelMetrics(4,900,false,out pitch)!=511||pitch!=63)throw new Exception("Compact panel size");
        if(PanelMetrics(8,900,true,out pitch)!=709||pitch!=63)throw new Exception("Expand to fit eight sources");
        if(PanelMetrics(10,760,true,out pitch)>760||pitch<52||pitch*10>760-205)throw new Exception("Fit more sources on a short screen");
        if(PanelMetrics(45,550,true,out pitch)!=550||pitch!=52)throw new Exception("Scroll fallback within monitor");
        var anchor=PositionFor(new Rectangle(0,0,1920,1080),new Rectangle(0,0,1920,1040),new Size(522,647),10);
        if(anchor.Y+647!=1030)throw new Exception("Expanded panel bottom anchor");
        refExpanded=false;userLevels.HideIdle=false;userLevels.HideUnsupported=false;UpdateExpand();UpdateIdleButton();preview=true;Opacity=0;Location=new Point(-27000,-27000);Show();
        appData=new[]{
            new AppSource("@test-1","Spotify",null,new uint[]{32},100,false,false),
            new AppSource("@test-2","Brave",null,new uint[]{33},90,false,false),
            new AppSource("@test-3","Discord",null,new uint[]{34},100,true,false)
        };
        ClearRows();foreach(var a in appData)AddAppRow(a);
        FitApps();SizeToContent();PerformLayout();RefLayout();if(appRows.Controls[0].Controls.Count!=5||appRows.Controls[0].Controls[2].Text!="100%")throw new Exception("Per-app percent reading");
        var outputHead=new BranchPeak();var outputDesk=new BranchPeak();
        outputHead.Observe(.6f,100);outputHead.Observe(.1f,150);
        outputDesk.Observe(0f,150);
        if(outputHead.Read(180)!=600||outputHead.Read(351)!=0||outputDesk.Read(180)!=0)throw new Exception("Separate measured peaks and stale signal");
        var wrapped=new BranchPeak();wrapped.Observe(.2f,Int32.MaxValue-5);
        if(wrapped.Read(Int32.MinValue+5)!=200)throw new Exception("Meter clock wrap");
        Func<string,bool,int> testRead=(key,heads)=>key=="@test-1"?(heads?outputHead:outputDesk).Read(180):-1;
        PaintOutputMeters(testRead);
        if(outputMeters["@test-1"].Peak!=0||outputMeters["@test-2"].Peak!=-1||!outputMeters["@test-2"].AccessibleDescription.Contains("не измеряется"))throw new Exception("Measured silence and unmeasured output must differ");
        SelectAppTab(true);PaintOutputMeters(testRead);
        if(outputMeters["@test-1"].Peak!=600||!outputMeters["@test-1"].AccessibleName.StartsWith("Наушники"))throw new Exception("Headphones tab must not mirror the PC meter");
        using(var b=new Bitmap(ClientSize.Width,ClientSize.Height)){DrawToBitmap(b,new Rectangle(Point.Empty,ClientSize));b.Save(Path.ChangeExtension(filename,".meter-head.png"));}
        SelectAppTab(false);PaintOutputMeters(testRead);
        if(outputMeters["@test-1"].Peak!=0||!outputMeters["@test-1"].AccessibleName.StartsWith("Звук ПК"))throw new Exception("PC tab must restore its own level");
        using(var b=new Bitmap(ClientSize.Width,ClientSize.Height)){DrawToBitmap(b,new Rectangle(Point.Empty,ClientSize));b.Save(Path.ChangeExtension(filename,".png"));}
        var row=appRows.Controls[0];var label=(Label)row.Controls[2];var slider=(MixSlider)row.Controls[1];
        slider.Enabled=true;
        var click=typeof(Control).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        click.Invoke(label,new object[]{EventArgs.Empty});
        var inline=activePercent;
        if(inline==null||label.Visible)throw new Exception("Click must open inline editor");
        inline.Text="103%";
        if(activePercent!=inline||slider.Value!=103||label.Text!="103%")throw new Exception("Typed value must immediately bypass magnets");
        inline.Text="1601";
        if(activePercent!=inline||slider.Value!=103)throw new Exception("Out of range input cannot affect gain");
        inline.Text="";
        if(slider.Value!=103)throw new Exception("Blank input cannot affect gain");
        inline.Text="0";
        if(slider.Value!=0||label.Text!="0%")throw new Exception("Zero applied immediately");
        if(label.Width<Px(64)||label.Height<Px(40))throw new Exception("Percentage hit area");
        var inner=Message.Create(inline.Handle,0x0201,IntPtr.Zero,IntPtr.Zero);
        if(percentFilter.PreFilterMessage(ref inner)||activePercent!=inline)throw new Exception("Click inside should leave input open");
        var row2=appRows.Controls[1];var label2=(Label)row2.Controls[2];var slider2=(MixSlider)row2.Controls[1];slider2.Enabled=true;
        var other=Message.Create(label2.Handle,0x0201,IntPtr.Zero,IntPtr.Zero);
        if(percentFilter.PreFilterMessage(ref other)||activePercent!=null||slider.Value!=0||!label.Visible)throw new Exception("Other row keeps the previous value and receives the same click");
        click.Invoke(label2,new object[]{EventArgs.Empty});
        if(activePercent==null)throw new Exception("Second row should be editable on the first click");
        activePercent.Text="117";
        var blank=Message.Create(refUi.Handle,0x0201,IntPtr.Zero,IntPtr.Zero);
        if(percentFilter.PreFilterMessage(ref blank)||activePercent!=null||slider2.Value!=117||label2.Text!="117%")throw new Exception("Blank area preserves the active value");
        for(int i=0;i<5;i++)AddAppRow(new AppSource("@expand"+i,"Источник "+i,null,new uint[]{80u+(uint)i},100,false,false));
        SizeToContent();
        int compact=ClientSize.Height;
        refExpand.PerformClick();
        if(!refExpanded||ClientSize.Height<=compact||appPane.Height<appRows.Height||refScroll.Visible)throw new Exception("Expanded rows and button must fit the current monitor");
        using(var b=new Bitmap(ClientSize.Width,ClientSize.Height)){DrawToBitmap(b,new Rectangle(Point.Empty,ClientSize));b.Save(Path.ChangeExtension(filename,".expanded.png"));}
        refExpand.PerformClick();
        if(refExpanded||ClientSize.Height!=compact)throw new Exception("Expanded panel should collapse");
        ToggleSettings();
        if(!simple.Visible||grid.Visible||deviceText.Text==""||keyButton.Text=="")throw new Exception("Simple settings layout");
        using(var b=new Bitmap(ClientSize.Width,ClientSize.Height)){DrawToBitmap(b,new Rectangle(Point.Empty,ClientSize));b.Save(Path.ChangeExtension(filename,".settings.png"));}
        var appearance=Path.Combine(Path.GetDirectoryName(filename),"appearance-v1-test.txt");
        var pref=new MixPreferences{Light=true,Accent="F0A991",HideIdle=true};
        pref.SaveAppearance(appearance);var loaded=new MixPreferences{HideUnsupported=true};
        loaded.LoadAppearance(appearance);
        if(!loaded.Light||loaded.Accent!="F0A991"||!loaded.HideUnsupported||loaded.HideIdle||MixPreferences.CleanAccent("#abcXYZ")!="")throw new Exception("Appearance persistence");
        if(Palette.Accent!=MixPalette.StockAccent||userLevels.Light)ChangeDesignTheme(false,"");
        ChangeDesignTheme(true,"F0A991");
        if(!SystemInformation.HighContrast&&(Palette.Accent.ToArgb()!=Color.FromArgb(240,169,145).ToArgb()||Palette.Surface.GetBrightness()<.8f))throw new Exception("Light custom appearance");
        using(var b=new Bitmap(ClientSize.Width,ClientSize.Height)){DrawToBitmap(b,new Rectangle(Point.Empty,ClientSize));b.Save(Path.ChangeExtension(filename,".light-settings.png"));}
        ToggleSettings();
        using(var b=new Bitmap(ClientSize.Width,ClientSize.Height)){DrawToBitmap(b,new Rectangle(Point.Empty,ClientSize));b.Save(Path.ChangeExtension(filename,".light.png"));}
        ChangeDesignTheme(false,"");
        if(!SystemInformation.HighContrast&&Palette.Accent!=MixPalette.StockAccent)throw new Exception("Reset returns existing color");
        var mixInputs=new[]{
            new AppSource("@system","Системные звуки",null,new uint[]{0},100,false,true,active:true,signal:true),
            new AppSource("@321","Недоступный процесс",null,new uint[]{321},100,false,false),
            new AppSource(@"C:\Example\Spotify.exe","Spotify",@"C:\Example\Spotify.exe",new uint[]{102},100,false,false),
            new AppSource(@"C:\Example\Brave.exe","Brave",@"C:\Example\Brave.exe",new uint[]{103},100,false,false,active:true,signal:true)
        };
        appSignature=null;DrawAppSnapshot(mixInputs,false);
        if(appRows.Controls.Count!=4)throw new Exception("All sources initially visible");
        refUnsupported.PerformClick();
        if(!refUnsupported.ActiveTab||userLevels.HideIdle||appRows.Controls.Count!=2||
           !visibleSliders.ContainsKey(mixInputs[2].Key)||!visibleSliders.ContainsKey(mixInputs[3].Key))throw new Exception("Unsupported filter must leave paused apps visible");
        SelectAppTab(true);
        if(appRows.Controls.Count!=2)throw new Exception("Unsupported filter must work for headphones");
        userLevels.HideIdle=true;measuredOnce=true;DrawAppSnapshot(mixInputs,false,true);
        if(appRows.Controls.Count!=1||!visibleSliders.ContainsKey(mixInputs[3].Key))throw new Exception("Both filters must compose");
        userLevels.HideIdle=false;refUnsupported.PerformClick();
        if(refUnsupported.ActiveTab||appRows.Controls.Count!=4)throw new Exception("Toggle restores unadjustable rows");
        Hide();
    }
}












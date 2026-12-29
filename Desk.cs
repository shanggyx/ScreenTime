using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms=System.Windows.Forms;
using FilePath=System.IO.Path;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;

namespace ScreenTime {
public partial class Desk {
    const string Ink="#29292C",Muted="#797A80",Line="#E9E8E5",Orange="#E85A27",Pale="#FFE9DB",White="#FFFFFF",Bg="#FAFAF9",Green="#338062";
    string[] colors={"#ED6A37","#558BCD","#65AA91","#9982CB","#DBAC53","#9AA1AC"};
    static Brush C(string col){var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(col));b.Freeze();return b;}
    static StackPanel Stack(bool horizontal=false){return new StackPanel{Orientation=horizontal?Orientation.Horizontal:Orientation.Vertical};}
    static TextBlock Txt(string s,double size=14,string col=Ink,bool bold=false){
        return new TextBlock{Text=s,FontSize=size,Foreground=C(col),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            VerticalAlignment=V.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    static T Margin<T>(T x,double l=0,double t=0,double r=0,double b=0) where T:FrameworkElement{x.Margin=new Thickness(l,t,r,b);return x;}
    static Border Box(UIElement child,string bg=White,double radius=12,double pad=0,bool outline=true){
        return new Border{Child=child,CornerRadius=new CornerRadius(radius),Padding=new Thickness(pad),Background=C(bg),
            BorderBrush=C(Line),BorderThickness=new Thickness(outline?1:0)};
    }
    static Grid Cols(params double[] widths){
        var g=new Grid();foreach(double w in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=w<0?GridLength.Auto:new GridLength(w==0?1:w,w==0?GridUnitType.Star:GridUnitType.Pixel)});return g;
    }
    static void Put(Grid g,UIElement child,int col){Grid.SetColumn(child,col);g.Children.Add(child);}
    static Grid Pair(UIElement left,UIElement right){var g=Cols(0,-1);Put(g,left,0);Put(g,right,1);return g;}
    static Border Rule(){return new Border{Height=1,Background=C(Line)};}
    static ControlTemplate template;
    Button Btn(object text,Action go,string bg="Transparent",string fg=Ink,int height=34,int pad=13,bool outline=false){
        if(template==null){
            var border=new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
            foreach(var dp in new[]{Border.BackgroundProperty,Border.BorderBrushProperty,Border.BorderThicknessProperty,Border.PaddingProperty})
                border.SetValue(dp,new TemplateBindingExtension(dp==Border.PaddingProperty?Control.PaddingProperty:dp));
            var cp=new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty,V.Center);
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            border.AppendChild(cp);
            template=new ControlTemplate(typeof(Button)){VisualTree=border};
            var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};
            hover.Setters.Add(new Setter(Control.BackgroundProperty,C("#FCE1D2")));template.Triggers.Add(hover);
            var down=new Trigger{Property=Button.IsPressedProperty,Value=true};down.Setters.Add(new Setter(UIElement.OpacityProperty,.65));template.Triggers.Add(down);
        }
        var b=new Button{Template=template,Content=text,Foreground=C(fg),Background=C(bg),FontSize=13.5,Height=height,
           BorderBrush=C(Line),BorderThickness=new Thickness(outline?1:0),Padding=new Thickness(pad,0,pad,0),Cursor=Cursors.Hand,
           HorizontalContentAlignment=H.Center,VerticalContentAlignment=V.Center};
        b.Click+=delegate{if(!BlockMigrationInput())go();};return b;
    }
    static FrameworkElement Icon(string d,string col,int size=18){
        return new Viewbox{Width=size,Height=size,Child=new Canvas{Width=24,Height=24,Children={
            new System.Windows.Shapes.Path{Data=Geometry.Parse(d),Stroke=C(col),StrokeThickness=1.8,StrokeLineJoin=PenLineJoin.Round,StrokeEndLineCap=PenLineCap.Round,StrokeStartLineCap=PenLineCap.Round}}}};
    }
    static string[] icons={
        "M3 3H10V12H3Z M14 3H21V8H14Z M3 16H10V21H3Z M14 12H21V21H14Z",
        "M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z",
        "M12 2A10 10 0 1 1 11.99 2 M12 6V12L16 14",
        "M3 6H8 M13 6H21 M3 18H13 M18 18H21 M8 6A2.5 2.5 0 1 0 13 6A2.5 2.5 0 1 0 8 6 M13 18A2.5 2.5 0 1 0 18 18A2.5 2.5 0 1 0 13 18",
        "M5 3H19V21H5Z M9 8H15 M9 12H15 M9 16H13"};
    static string[] pages={"使用概览","应用统计","活动时间线","设置","更新日志"};
    static Dictionary<string,string> names=new Dictionary<string,string>{
        {"screentime.stats","拾时统计窗口"},{"chatgpt","ChatGPT"},{"msedge","Microsoft Edge"},{"chrome","Google Chrome"},{"code","Visual Studio Code"},{"explorer","文件资源管理器"},
        {"wechat","微信"},{"weixin","微信"},{"clash-verge","Clash Verge"},{"clash-verge-rev","Clash Verge Rev"},{"windowsterminal","Windows Terminal"},{"winword","Microsoft Word"},
        {"excel","Microsoft Excel"},{"powerpnt","PowerPoint"},{"devenv","Visual Studio"},{"screentime","拾时 ScreenTime"},
        {"daylog","拾光 Daylog"},{"codex","Codex"},{"firefox","Firefox"},{"notepad","记事本"},{"applicationframehost","Windows 应用"},
        {"obsidian","Obsidian"},{"qq","QQ"},{"typora","Typora"},{"idea64","IntelliJ IDEA"},{"pycharm64","PyCharm"},
        {"cloudmusic","网易云音乐"},{"spotify","Spotify"},{"feishu","飞书"},{"dingtalk","钉钉"},{"wps","WPS Office"}};
    static string Name(string k){string n;return names.TryGetValue(k,out n)?n:Char.ToUpperInvariant(k[0])+k.Substring(1);}
    static string Dur(double value){
        if(value>0 && value<1)return "不足 1 秒";
        long sec=(long)(value+0.0000001),h=sec/3600,m=sec/60%60;
        return h>0?h+" 小时 "+m+" 分钟"+(sec%60>0?" "+sec%60+" 秒":""):m>0?m+" 分钟"+(sec%60>0?" "+sec%60+" 秒":""):sec+" 秒";
    }
    static CultureInfo zh=CultureInfo.GetCultureInfo("zh-CN");
    static string Date(DateTime t,string fmt){return t.ToString(fmt,zh);}
    string home,version,filter,notice="",update="",exported="";
    bool demo,quitting,reboot,qa,offline;
    int page,limit=80;
    bool follow=true;
    List<Span> rows;
    Recorder rec;
    Foreground watch;
    Forms.NotifyIcon tray;
    Window win;
    Grid root;
    ScrollViewer scroller;
    Func<bool,string> check;
    StorageCatalog storage;
    StoreMap locations;
    bool mapReadable;
    string Profile {get{return locations.Profile(home);}}
    string Config {get{return FilePath.Combine(Profile,"preferences.txt");}}
    void SaveConfig(){
        if(offline || storageBusy || browsing)return;
        try{locations.Require(0);File.WriteAllLines(Config,new[]{rec.IdleSeconds.ToString(),rec.Paused.ToString()});}
        catch{notice="无法保存偏好，请检查数据盘。";}
    }
    void Pause(){
        if(BlockMigrationInput() || storageBusy || offline || browsing)return;
        HidePanel();rec.Paused=!rec.Paused;if(watch!=null)watch.Tick();SaveConfig();Refresh();
    }
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    bool simulatedStartup;
    static string StartupCommand {get{return "\""+FilePath.Combine(AppDomain.CurrentDomain.BaseDirectory,"ScreenTime.exe")+"\" --tray";}}
    bool Startup(){
        if(qa)return simulatedStartup;
        try{using(var key=Registry.CurrentUser.OpenSubKey(RunKey))return key!=null && String.Equals(key.GetValue("ScreenTime") as string,StartupCommand,StringComparison.OrdinalIgnoreCase);}
        catch{return false;}
    }
    void ToggleStartup(){
        if(BlockMigrationInput())return;
        if(qa){simulatedStartup=!simulatedStartup;Refresh(false);return;}
        try{
            bool enabled=Startup();
            using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){
                if(enabled)key.DeleteValue("ScreenTime",false);
                else key.SetValue("ScreenTime",StartupCommand);
            }
            notice="";
        }catch{notice="登录启动项修改失败，请检查权限。";}
        Refresh(false);
    }
    void LoadStorage(){
        try{
            mapReadable=false;locations=storage.Read();mapReadable=true;
            locations.Validate(0);locations.Validate(1);
            rec.UseJournal(locations.OpenJournal());
            if(!browsing)rec.Log.Recover();
            else if(locations.Marks[0]=="" && locations.Marks[1]=="" && !Directory.Exists(home))
                throw new DirectoryNotFoundException();
            rec.Paused=false;
            if(File.Exists(Config)){
                var v=File.ReadAllLines(Config);int n;
                if(v.Length>0 && int.TryParse(v[0],out n) && new[]{0,60,180,300,600,900}.Contains(n))rec.IdleSeconds=n;
                rec.Paused=v.Length>1 && v[1]=="True";
            }
            LoadSchedule();offline=false;
        }catch{offline=true;rec.Paused=true;}
        pictures.Resume(offline?null:locations);
    }
    void Init(){
        pictures=new ApplicationIcons(Dispatcher.CurrentDispatcher,!qa,!browsing&&!qa);
        string host=qa?FilePath.Combine(home,"TestHost"):AppDomain.CurrentDomain.BaseDirectory;
        if(qa)Directory.CreateDirectory(host);
        string cache=FilePath.Combine(qa?home:FilePath.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenTime"),"Updates");
        storage=new StorageCatalog(home,host,cache);locations=storage.Default.Copy();
        rec=new Recorder(locations.OpenJournal());
        LoadStorage();
        root=Cols(SidebarWidth,0);root.Background=C(Bg);
        TextElementStyle(root);
        BuildFrame();
    }
    static void TextElementStyle(Grid g){
        System.Windows.Documents.TextElement.SetFontFamily(g,new FontFamily("Segoe UI, Microsoft YaHei UI"));
        System.Windows.Documents.TextElement.SetFontSize(g,14);
        TextOptions.SetTextFormattingMode(g,TextFormattingMode.Display);
        g.UseLayoutRounding=true;
    }
    public static bool Run(string home,string version,string[] args,EventWaitHandle signal,Func<bool,string> check){
        var d=new Desk{home=home,version=version,check=check,qa=args.Contains("--qa")};
        d.Init();
        d.ReadReturn(args.Contains("--tray") || d.qa && args.Contains("--restarted"));
        if(d.qa){
            if(Environment.GetEnvironmentVariable("SHISHI_TEST_DESKTOP")!=null &&
               (args.Contains("--exercise-online")||args.Contains("--exercise-buttons")||args.Contains("--verify-tray")||args.Contains("--restarted"))){
                if(!OnTestDesktop())throw new Exception("Test desktop guard blocked startup");
                d.qaScenario=args.Contains("--exercise-online")?"online":args.Contains("--exercise-buttons")?"buttons":args.Contains("--verify-tray")?"tray":"return";
                d.Live(signal,d.qaScenario!="buttons" && d.qaScenario!="online" && !d.returning);
                return d.reboot;
            }
            if(args.Contains("--smoke")){
                d.rec=new Recorder(new Journal(System.IO.Path.Combine(home,"Smoke"))){IdleSeconds=0};
                d.Live(signal,true);
            }else d.Test(args);
            return false;
        }
        d.Live(signal,!d.returning && (!args.Contains("--open")||args.Contains("--tray")));return d.reboot;
    }
    bool browsing;
    string ProductName {get{return "拾时 ScreenTime v"+version;}}
    public static void Browse(string home,string version,bool test){
        var d=new Desk{home=home,version=version,qa=test,browsing=true};
        d.Init();d.range=Period.Live;
        if(test){
            if(Environment.GetCommandLineArgs().Contains("--verify-viewer")){d.VerifyViewerCaption();return;}
            d.CheckConcurrentReader();
            File.WriteAllText(FilePath.Combine(home,"viewer-ok.txt"),version);return;
        }
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        d.win=d.CreateWindow();
        app.SessionEnding+=delegate{d.quitting=true;};
        d.SyncMigration();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        int n=0;
        timer.Tick+=delegate{
            if(d.SyncMigration())return;
            if(n%2==0)d.SyncReader();
            d.AutoRefresh(++n);
        };
        d.Refresh();timer.Start();
        try{app.Run(d.win);}finally{timer.Stop();}
    }
    void SyncReader(){
        try{
            if(!offline && locations.Same(storage.Read())){locations.RequireRecords();return;}
        }catch{}
        bool wasOffline=offline;
        HidePanel();LoadStorage();
        if(!offline || !wasOffline)Refresh(false);
    }
    void Live(EventWaitHandle signal,bool hidden){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        win=CreateWindow();
        if(qa && qaScenario!=null)ObserveFirstDisplay();
        win.Closing+=(o,e)=>{
            if(quitting || e.Cancel)return;
            e.Cancel=true;win.Hide();
            if(pathsVisible || movePaths!=null && !storageBusy){
                pathsVisible=false;
                if(!storageBusy){movePaths=null;plan=null;}
                if(page==3)Refresh(false);
            }
        };
        tray=new Forms.NotifyIcon{Text=ProductName,Icon=System.Drawing.Icon.ExtractAssociatedIcon(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName)};
        tray.DoubleClick+=OpenFromTray;
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开拾时",null,OpenFromTray).Name="OpenRecorder";
        var pause=menu.Items.Add("暂停记录",null,delegate{Pause();});pause.Name="PauseRecorder";
        menu.Items.Add("退出拾时",null,delegate{Quit();}).Name="ExitRecorder";
        var busy=menu.Items.Add("正在迁移数据，请稍候");busy.Enabled=false;
        menu.Opening+=delegate{
            busy.Visible=MigrationLocked;
            pause.Text=rec.Paused?"继续记录":"暂停记录";
            pause.Enabled=MigrationLocked || !offline&&!storageBusy;
        };
        tray.ContextMenuStrip=menu;tray.Visible=!qa;
        if(!offline && qaScenario==null)watch=new Foreground(rec){Observed=RememberIcon};
        SystemEvents.SessionSwitch+=Session;
        SystemEvents.PowerModeChanged+=Power;
        app.SessionEnding+=delegate{quitting=true;Stop();};
        var timer=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromSeconds(1)};
        int n=0;
        timer.Tick+=delegate{
            if(!qa && signal.WaitOne(0))Open();
            if(!qa && n%30==0)RecoverInterruptedMove();
            if(offline && n%10==0){
                LoadStorage();
                if(!offline){watch=new Foreground(rec){Observed=RememberIcon};if(win.IsVisible)Refresh();}
            }
            if(watch!=null)watch.Tick();
            if(!qa)tray.Text=ProductName+" · "+Status();
            n++;if(!qa){if(n==2||n%60==0)MaybeCheck();AutoRefresh(n);}
        };
        if(watch!=null)watch.Tick();
        if(!hidden)ShowRequestedWindow();timer.Start();
        if(qa){
            var timeout=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(qaScenario==null?3000:550)};
            timeout.Tick+=delegate{
                timeout.Stop();
                if(qaScenario!=null){UpdateRehearsal();return;}
                File.WriteAllText(FilePath.Combine(home,"runtime-ok.txt"),"UI timer ticks="+n+"; foreground available="+(rec.Current!=null));
                Quit();
            };
            timeout.Start();
        }
        try{app.Run();}finally{timer.Stop();Stop();}
    }
    void Session(object sender,SessionSwitchEventArgs e){
        if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.SessionUnlock||
           e.Reason==SessionSwitchReason.ConsoleDisconnect||e.Reason==SessionSwitchReason.ConsoleConnect||
           e.Reason==SessionSwitchReason.RemoteDisconnect||e.Reason==SessionSwitchReason.RemoteConnect){
            bool stop=e.Reason==SessionSwitchReason.SessionLock ||e.Reason==SessionSwitchReason.ConsoleDisconnect||e.Reason==SessionSwitchReason.RemoteDisconnect;
            root.Dispatcher.BeginInvoke(new Action(()=>{if(watch!=null){watch.Locked=stop;watch.Tick();}}));
        }
    }
    void Power(object sender,PowerModeChangedEventArgs e){
        if(e.Mode==PowerModes.Suspend)root.Dispatcher.BeginInvoke(new Action(()=>rec.Sample(DateTime.Now,null,0,true)));
    }
    void OpenFromTray(object sender,EventArgs args){Open();}
    void Open(){
        if(quitting)return;
        if(qa && !OnTestDesktop())throw new Exception("Test window requires an isolated desktop");
        if(!BlockMigrationInput())Refresh();
        // Tray, --open and confirmed update returns use the same activation path.
        // A maximized WPF window must have ShowActivated enabled before Show().
        win.ShowActivated=true;
        if(!win.IsVisible)win.Show();
        // The installed launcher passes SW_HIDE to restarted processes. If
        // Windows consumed the first Show, SW_SHOW preserves the window state.
        var handle=new WindowInteropHelper(win).Handle;
        if(handle!=IntPtr.Zero && !IsWindowVisible(handle))ShowWindow(handle,5);
        if(win.WindowState==WindowState.Minimized)win.WindowState=WindowState.Normal;
        if(!win.IsActive)win.Activate();
    }
    void Stop(){
        SystemEvents.SessionSwitch-=Session;SystemEvents.PowerModeChanged-=Power;
        if(watch!=null){watch.Dispose();watch=null;}
        if(qa){rec.Pending=null;rec.Current=null;}
        rec.Sample(DateTime.Now,null,0,true);
        if(tray!=null){tray.Visible=false;tray.Dispose();tray=null;}
    }
    void Quit(){
        if(BlockMigrationInput() || updating&&!reboot)return;
        if(storageBusy){quitAfterMove=true;CancelMove();return;}
        quitting=true;Stop();Application.Current.Shutdown();
    }
    void Navigate(int p){if(BlockMigrationInput())return;HidePanel();page=p;filter=null;limit=80;exported="";Refresh();}
    void Refresh(bool reset=true){
        double offset=reset||scroller==null?0:scroller.VerticalOffset;
        if(reset){exported="";notice="";}
        Range();RememberView();ReadRows();
        root.Children.Clear();Put(root,Sidebar(),0);
        var main=new DockPanel{Background=C(Bg)};
        var head=Header();
        DockPanel.SetDock(head,Dock.Top);main.Children.Add(head);
        var body=Stack();bodyPanel=body;FitToolbar();UpdateToolbar();
        if(offline||rec.Fault)body.Children.Add(Margin(Txt("存储位置暂不可用，已暂停写入。请检查原磁盘和目录权限，拾时会自动重试。",14,Orange),0,0,0,14));
        if(demo)body.Children.Add(Margin(Pair(Txt("示例数据  ·  仅供预览，不写入使用记录",13,Orange),Btn("返回真实统计",()=>{demo=false;range=Period.Day;follow=true;Navigate(0);},Pale,Orange,26,10)),0,0,0,10));
        if(notice!="")body.Children.Add(Margin(Txt(notice,13,Orange),0,0,0,12));
        if(page==4)ReleaseHistory(body);
        else if(page==3)Settings(body);
        else{
            body.Children.Add(Margin(DateBar(),0,0,0,16));
            if(exported!="")body.Children.Add(Margin(Txt(exported,12,Green),0,0,0,12));
            results=Stack();body.Children.Add(results);DrawRows();
        }
        scroller=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        main.Children.Add(scroller);Put(root,main,1);if(offset>0)scroller.ScrollToVerticalOffset(offset);
        if(tray!=null)tray.Text=ProductName+" · "+Status();
    }
    string Status(){return offline||rec.Fault?"存储不可用":browsing?"独立统计窗口":rec.Paused?"记录已暂停":rec.Current==null?"等待活动":"正在记录";}
    Button NavItem(int i){
        bool active=i==page;string col=active?Mark:"#56575A";
        var row=Cols(32,0,-1);
        var icon=Icon(icons[i],col,19);icon.HorizontalAlignment=H.Left;Put(row,icon,0);
        Put(row,Txt(pages[i],14,col,active),1);
        if(i==4){
            var label=Box(Txt("v"+version,11,available!=""?Mark:"#92928F"),White,4,0);
            label.Padding=new Thickness(5,1,5,1);label.VerticalAlignment=V.Center;
            Put(row,label,2);
        }
        var button=Btn(row,()=>Navigate(i),active?Tint:"Transparent",col,40,15);
        button.HorizontalContentAlignment=H.Stretch;
        System.Windows.Automation.AutomationProperties.SetName(button,pages[i]);
        navItems[i]=button;return button;
    }
    UIElement Sidebar(){
        var panel=new DockPanel{Margin=new Thickness(15,7,15,20)};
        navItems=new Button[pages.Length];
        var top=Stack();
        var action=Cols(26,0,-1);
        string glyph=browsing?"M20 10A8 8 0 1 0 19 17 M20 4V10H14":
            rec.Paused?"M7 4L20 12L7 20Z":"M8 5V19 M16 5V19";
        var symbol=Icon(glyph,Orange,18);symbol.HorizontalAlignment=H.Left;Put(action,symbol,0);
        string label=browsing?"刷新统计":rec.Paused?"继续记录":"暂停记录";
        Put(action,Txt(label,14,Ink),1);
        Put(action,KeysHint(browsing?"F5":"Ctrl + P"),2);
        var pause=Btn(action,()=>{if(browsing)Refresh(false);else Pause();},White,Ink,42,10,true);
        pause.HorizontalContentAlignment=H.Stretch;
        pause.IsEnabled=browsing||(!offline&&!storageBusy);
        System.Windows.Automation.AutomationProperties.SetName(pause,label);
        top.Children.Add(Margin(pause,0,0,0,18));
        for(int i=0;i<3;i++)top.Children.Add(Margin(NavItem(i),0,2,0,2));
        DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        var bottom=Stack();
        for(int i=3;i<5;i++)bottom.Children.Add(Margin(NavItem(i),0,2,0,2));
        bottom.Children.Add(Rule());
        var status=Cols(46,0);
        var badge=Box(Icon(LocalIcon,rec.Fault||rec.Paused||offline?"#A97627":"#498B70",19),
            rec.Fault||rec.Paused||offline?"#FFF1DE":"#E3EEE6",10,8,false);
        badge.Width=badge.Height=36;badge.HorizontalAlignment=H.Left;Put(status,badge,0);
        var lines=Stack();statusLabel=Strong(Status(),13,Ink);lines.Children.Add(statusLabel);
        lines.Children.Add(Margin(Txt("仅保存在本机",11.5,Muted),0,3));
        Put(status,lines,1);bottom.Children.Add(Margin(status,12,17,8));
        DockPanel.SetDock(bottom,Dock.Bottom);panel.Children.Add(bottom);
        panel.Children.Add(new Border());
        var box=Box(panel,SidebarFill,0);box.BorderThickness=new Thickness(0,0,1,0);return box;
    }
    void Export(){
        if(BlockMigrationInput())return;
        try{
            if(storageBusy||offline||File.Exists(storage.Transfer)||!storage.Read().Same(locations))throw new IOException();
            locations.Require(0);
            string dir=FilePath.Combine(Profile,"Exports");
            if(Directory.Exists(dir))LocalFolders.Plain(dir);
            Directory.CreateDirectory(dir);
            string output=FilePath.Combine(dir,Date(DateTime.Now,"yyyyMMdd-HHmmss-fff")+".csv");
            Journal.Export(output,Filtered());exported="已导出到 "+output;
        }catch{notice="导出失败，请检查数据盘空间及权限。";}
        Refresh(false);
    }
}
}

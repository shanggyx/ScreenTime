using System;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ScreenTime {
public partial class Desk {
    [DllImport("user32.dll")]static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformation(IntPtr h,int index,StringBuilder value,int count,out int needed);
    static bool OnTestDesktop(){
        var name=new StringBuilder(128);int size;
        string expected=Environment.GetEnvironmentVariable("SHISHI_TEST_DESKTOP");
        return expected!=null && expected.StartsWith("ScreenTimeValidation_") &&
            GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,256,out size) && name.ToString()==expected;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr hwnd,StringBuilder value,int count);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam);
    static int HitTestWindow(IntPtr handle,FrameworkElement view,double x,double y){
        var pt=view.PointToScreen(new Point(x,y));
        int pos=(((int)pt.X)&65535)|(((int)pt.Y)<<16);
        return SendMessage(handle,0x84,IntPtr.Zero,new IntPtr(pos)).ToInt32();
    }
    void VerifyCaption(){
        if(!qa || !OnTestDesktop())throw new Exception("Private desktop unavailable");
        var handle=new WindowInteropHelper(win).Handle;
        var text=new StringBuilder(256);
        win.UpdateLayout();
        Assert(handle!=IntPtr.Zero && IsWindowVisible(handle) && win.IsVisible,"caption window hidden");
        Assert(GetWindowText(handle,text,text.Capacity)==0 && text.Length==0 && win.Title=="","unexpected title text");
        Assert(win.WindowStyle==WindowStyle.None && System.Windows.Shell.WindowChrome.GetWindowChrome(win)!=null,"native title bar present");
        CheckFrameLayout();
        Assert(HitTestWindow(handle,captionBar,80,20)==2,"empty area is not draggable");
        foreach(var button in new FrameworkElement[]{minimizeButton,maximizeButton,closeButton,bellButton,profileButton,searchHost})
            Assert(HitTestWindow(handle,button,button.ActualWidth/2,button.ActualHeight/2)==1,"toolbar item blocked");
        File.WriteAllText(FilePathFor("window-title.txt"),"title=empty toolbar=61 controls=ok version="+version);
    }
    static void WaitForState(Func<bool> ready,string action){
        var loop=new DispatcherFrame();
        var watch=Stopwatch.StartNew();
        var t=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(40)};
        t.Tick+=delegate{if(ready() || watch.ElapsedMilliseconds>2500)loop.Continue=false;};
        t.Start();
        try{Dispatcher.PushFrame(loop);}finally{t.Stop();}
        Assert(ready(),"window action failed: "+action);
    }
    [DllImport("user32.dll")]static extern IntPtr GetActiveWindow();
    bool? firstShowActivated;
    bool receivedActivation;
    void ObserveFirstDisplay(){
        if(!qa || !OnTestDesktop())throw new Exception("Private desktop unavailable");
        win.SourceInitialized+=delegate{firstShowActivated=win.ShowActivated;};
        win.Activated+=delegate{receivedActivation=true;};
    }
    void CheckTrayRestore(IntPtr handle){
        if(!qa || browsing || !OnTestDesktop())throw new Exception("Private desktop unavailable");
        int originalPage=page;
        for(int i=0;i<3;i++){
            closeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitForState(()=>!win.IsVisible && !IsWindowVisible(handle),"hide maximized to tray");
            Assert(win.WindowState==WindowState.Maximized,"lost maximized state on hide");
            RequestReturn(version,page);
            Assert(Environment.GetEnvironmentVariable(ReturnKey)==null,"hidden update would steal focus");
            if(i==1)tray.ContextMenuStrip.Items["OpenRecorder"].PerformClick();
            else OpenFromTray(tray,EventArgs.Empty);
            WaitForState(()=>win.IsVisible && IsWindowVisible(handle) && win.WindowState==WindowState.Maximized,"reopen maximized");
            Assert(new WindowInteropHelper(win).Handle==handle && win.ShowActivated && page==originalPage,"window replaced or page lost");
            VerifyCaption();
        }
        Open();
        Assert(win.IsVisible && win.WindowState==WindowState.Maximized,"opening visible window changed state");
        File.AppendAllText(FilePathFor("tray-reopen.txt"),qaScenario+": maximized close and reopen x3 (double-click handler, menu, double-click handler), visible reopen, same window and page passed."+Environment.NewLine);
    }
    void CheckCaptionHover(bool maximized){
        if(!qa || !OnTestDesktop())throw new Exception("Private desktop unavailable");
        // Drive WPF's read-only hover property on the isolated copy, without
        // moving the desktop pointer or sending any native input.
        var field=typeof(UIElement).GetField("IsMouseOverPropertyKey",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        Assert(field!=null,"WPF hover property unavailable on test runtime");
        var hover=(DependencyPropertyKey)field.GetValue(null);
        var buttons=new[]{minimizeButton,maximizeButton,closeButton};
        var report=FilePathFor("window-hover.txt");
        var preview=new RenderTargetBitmap(488,64,120,120,PixelFormats.Pbgra32);
        for(int i=0;i<=buttons.Length;i++){
            if(i>0)buttons[i-1].ClearValue(hover);
            if(i<buttons.Length)buttons[i].SetValue(hover,true);
            win.UpdateLayout();
            for(int j=0;j<buttons.Length;j++){
                var b=buttons[j];
                bool hot=i==j;
                string label=System.Windows.Automation.AutomationProperties.GetName(b);
                Assert((bool)b.GetValue(UIElement.IsMouseOverProperty)==hot,"hover state failed: "+label);
                var surface=(Border)VisualTreeHelper.GetChild(b,0);
                var shape=(System.Windows.Shapes.Path)b.Content;
                var fill=((SolidColorBrush)surface.Background).Color;
                var ink=((SolidColorBrush)shape.Stroke).Color;
                var expected=hot?(Color)ColorConverter.ConvertFromString(j==2?"#E45642":"#E7E7E4"):Colors.Transparent;
                var expectedInk=(Color)ColorConverter.ConvertFromString(hot?(j==2?"#FFFFFF":"#161713"):"#565854");
                Assert(fill==expected && ink==expectedInk,label+" background "+fill+" icon "+ink);
                if(!hot)continue;
                double x=b.ActualWidth/2,y=b.ActualHeight/2;
                foreach(var p in new[]{new Point(2,y),new Point(x,y),new Point(2*x-2,y),new Point(x,2),new Point(x,2*y-2)}){
                    var hit=win.InputHitTest(b.TranslatePoint(p,win)) as UIElement;
                    var cursor=new QueryCursorEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.QueryCursorEvent};
                    Assert(hit!=null && (hit==b || b.IsAncestorOf(hit)),"button hit area: "+label);
                    hit.RaiseEvent(cursor);
                    Assert(cursor.Cursor==Cursors.Hand,"missing hand cursor: "+label);
                }
                File.AppendAllText(report,label+" "+fill+" "+ink+" hand"+Environment.NewLine);
            }
            if(i<buttons.Length){
                var visual=new DrawingVisual();
                using(var dc=visual.RenderOpen()){
                    dc.DrawRectangle(Brushes.White,null,new Rect(i*130,0,131,52));
                    dc.DrawRectangle(new VisualBrush(controlGroup),null,new Rect(8+i*130,8,114,34));
                }
                preview.Render(visual);
            }
        }
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(preview));
        using(var file=File.Create(FilePathFor(maximized?"hover-maximized.png":"hover-normal.png")))png.Save(file);
    }
    void CheckWindowControls(){
        if(!qa || !OnTestDesktop())throw new Exception("Private desktop unavailable");
        var handle=new WindowInteropHelper(win).Handle;
        var file=FilePathFor("window-controls.txt");
        CheckMigrationInput();
        CheckCaptionHover(false);
        Assert(HitTestWindow(handle,frame,2,150)==10,"left resize edge unavailable");
        Assert(HitTestWindow(handle,frame,180,2)==12,"top resize edge unavailable");
        maximizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitForState(()=>win.WindowState==WindowState.Maximized,"maximize");
        win.UpdateLayout();
        var work=System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
        var a=frame.PointToScreen(new Point(0,0));
        var b=frame.PointToScreen(new Point(frame.ActualWidth,frame.ActualHeight));
        File.WriteAllText(file,"Work area "+work+" content "+a+" to "+b+Environment.NewLine);
        Assert(Math.Abs(a.X-work.Left)<=2 && Math.Abs(a.Y-work.Top)<=2 &&
            Math.Abs(b.X-work.Right)<=2 && Math.Abs(b.Y-work.Bottom)<=2,"maximized content outside work area");
        Assert(System.Windows.Automation.AutomationProperties.GetName(maximizeButton)=="还原","wrong restore state");
        VerifyCaption();
        CheckCaptionHover(true);
        if(!browsing)CheckTrayRestore(handle);
        maximizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitForState(()=>win.WindowState==WindowState.Normal,"restore");
        minimizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitForState(()=>win.WindowState==WindowState.Minimized,"minimize");
        if(!browsing){
            RequestReturn(version,page);
            Assert(Environment.GetEnvironmentVariable(ReturnKey)==null,"minimized update would steal focus");
        }
        if(browsing)win.WindowState=WindowState.Normal;
        else OpenFromTray(tray,EventArgs.Empty);
        WaitForState(()=>win.WindowState==WindowState.Normal && win.IsVisible && IsWindowVisible(handle),"restore minimized");
        bool closed=false;
        win.Closed+=delegate{closed=true;};
        closeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitForState(()=>!win.IsVisible,"close");
        Assert(closed==browsing,"main must hide to tray, viewer must exit");
        if(!browsing){
            OpenFromTray(tray,EventArgs.Empty);
            WaitForState(()=>win.IsVisible && IsWindowVisible(handle) && win.WindowState==WindowState.Normal,"reopen normal");
            File.AppendAllText(FilePathFor("tray-reopen.txt"),qaScenario+": minimized and normal reopen passed."+Environment.NewLine);
        }
        File.AppendAllText(file,"Resize, maximize, restore, minimize, "+
            (browsing?"close viewer":"close to tray")+" passed.");
    }
    void VerifyViewerCaption(){
        if(!qa || !browsing || !OnTestDesktop())throw new Exception("Private desktop unavailable");
        win=CreateWindow();
        Refresh();
        win.ShowActivated=false;
        try{
            win.Show();
            var handle=new WindowInteropHelper(win).Handle;
            if(handle!=IntPtr.Zero && !IsWindowVisible(handle))ShowWindow(handle,4);
            VerifyCaption();
            CheckWindowControls();
        }finally{if(win.IsVisible)win.Close();}
    }
    string qaScenario;
    void UpdateRehearsal(){
        if(!qa || !OnTestDesktop())throw new Exception("Private desktop unavailable");
        var proc=Process.GetCurrentProcess();
        var handle=new WindowInteropHelper(win).Handle;
        bool visible=handle!=IntPtr.Zero && IsWindowVisible(handle) && win.IsVisible;
        var evidence=FilePathFor("restart-events.txt");
        File.AppendAllText(evidence,DateTime.Now.ToString("O")+"  "+qaScenario+"  pid="+proc.Id+
            "  version="+version+"  visible="+visible+"  page="+page+"  returned="+returning+"  "+update+Environment.NewLine);
        Assert(tray.Text.StartsWith("拾时 ScreenTime v"+version),"tray version missing");
        if(visible)VerifyCaption();
        if(qaScenario=="online"){Assert(visible,"initial upgrade window missing");CheckOnlineUpgrade();return;}
        if(qaScenario=="tray"){
            Assert(!visible && !returning && firstShowActivated==null && !receivedActivation,"background launch showed window");
            OpenFromTray(tray,EventArgs.Empty);
            WaitForState(()=>win.IsVisible && IsWindowVisible(new WindowInteropHelper(win).Handle),"first tray open");
            Assert(firstShowActivated==true,"explicit tray open was passive");
            CheckWindowControls();
        }else if(qaScenario=="buttons"){
            Assert(visible && !returning,"first window missing");
            bool history=Environment.GetEnvironmentVariable("SHISHI_TEST_HISTORY")=="1";
            Navigate(history?4:3);
            if(history){
                maximizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForState(()=>win.WindowState==WindowState.Maximized,"maximize before install");
                File.WriteAllText(FilePathFor("requested-view.txt"),"page=4 state=Maximized");
            }
            Assert((string)updateAction.Content=="检查更新","initial action");
            updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(available!="" && !reboot && (string)updateAction.Content=="安装 v"+available+" 并重启","manual check state");
            File.WriteAllText(FilePathFor("offered.txt"),available);
            updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(reboot,"button did not request restart");
            return;
        }else{
            Assert(qaScenario=="return" && visible && returning,"missing interactive return window");
            string requested=FilePathFor("requested-view.txt");
            string expected=File.Exists(requested)?File.ReadAllText(requested):"page=3 state=Normal";
            Assert("page="+page+" state="+win.WindowState==expected,"wrong return view, expected "+expected);
            Assert(Environment.GetEnvironmentVariable(ReturnKey)==null,"return request was not consumed");
            Assert(update.Contains(version) && update.Contains("已重新启动"),"missing confirmation");
            bool active=receivedActivation && win.IsActive && GetActiveWindow()==handle;
            File.WriteAllText(FilePathFor("return-focus.txt"),"page="+page+" state="+win.WindowState+
                " activateOnShow="+firstShowActivated+" activated="+receivedActivation+
                " active="+win.IsActive+" nativeActive="+(GetActiveWindow()==handle)+" topmost="+win.Topmost);
            Assert(firstShowActivated==true && win.ShowActivated && active,"manual restart did not activate the return window");
            Assert(!win.Topmost,"update must not pin the window above other apps");
            Assert(rec.Paused && rec.IdleSeconds==180,"lost preferences");
            Assert(rec.Log.Read(new DateTime(2026,1,1),new DateTime(2026,1,2),null).Sum(s=>s.Seconds)==600,"lost data");
            TestLiveToolbar();
            if(win.WindowState==WindowState.Maximized){
                maximizeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForState(()=>win.WindowState==WindowState.Normal,"restore after maximized update");
            }
            CheckWindowControls();
            File.WriteAllText(FilePathFor("visible-ok.txt"),version);
        }
        Quit();
    }
    string FilePathFor(string name){return Path.Combine(home,name);}
    void TestRemoteInput(){
        string directory=Path.Combine(home,"Updates");
        var raw=File.ReadAllBytes(Path.Combine(directory,"latest.json"));
        var manifest=RemoteUpdate.Read(raw);
        var data=File.ReadAllBytes(Path.Combine(directory,"latest.st"));
        Assert(manifest.version==version && manifest.Entry().version==version,"manifest version mismatch");
        RemoteUpdate.VerifyPayload(manifest,data);
        bool rejected=false;
        try{RemoteUpdate.Read(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(raw).Replace(manifest.sha256,new string('1',64))));}
        catch(InvalidDataException){rejected=true;}
        Assert(rejected,"altered manifest accepted");
        data[20]^=1;rejected=false;
        try{RemoteUpdate.VerifyPayload(manifest,data);}catch(InvalidDataException){rejected=true;}
        Assert(rejected,"altered payload accepted");
        File.WriteAllText(FilePathFor("manifest-ok.txt"),"Manifest and package validated. Mutated manifest and payload both rejected.");
    }
    void CheckOnlineUpgrade(){
        if(!qa||!OnTestDesktop())throw new Exception("Unexpected desktop");
        Navigate(4);
        File.WriteAllText(FilePathFor("requested-view.txt"),"page=4 state=Normal");
        updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        int ticks=0;bool requested=false;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        timer.Tick+=delegate{
            if(++ticks>850){timer.Stop();throw new Exception("Online timeout");}
            if(checking||updating)return;
            if(!requested){
                Assert(offer!=null && available!="" && !reboot,"no remote offer "+update);
                Assert(offer.Entry().version==available,"release notes");
                Assert(!File.Exists(CachedPackage),"pre-existing cached package");
                File.WriteAllText(FilePathFor("offered.txt"),available+" "+offer.sha256);
                requested=true;
                updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }else if(!reboot){timer.Stop();throw new Exception("download failed "+update);}
        };
        timer.Start();
    }
    void TestSettings(){
        var now=DateTime.UtcNow;
        int origin;bool maximized;
        Assert(MatchReturn(version+"|"+now.Ticks,version,now,out origin,out maximized) &&
            origin==3 && !maximized,"legacy interactive request");
        foreach(int source in new[]{3,4})foreach(bool max in new[]{false,true}){
            string message=ReturnMessage(version,now,source,max);
            Assert(MatchReturn(message,version,now,out origin,out maximized) &&
                origin==source && maximized==max,"lost update page or size");
        }
        foreach(string invalid in new[]{"",version+"|"+now.AddSeconds(-31).Ticks,"0.0.0|"+now.Ticks,
            version+"|"+now.AddSeconds(1).Ticks,version+"|"+now.Ticks+"|history",
            version+"|"+now.Ticks+"|other|max",version+"|"+now.Ticks+"|history|hidden"})
            Assert(!MatchReturn(invalid,version,now,out origin,out maximized),"invalid return request accepted");
        var realCheck=check;
        int applies=0;
        page=3;demo=false;simulatedStartup=true;rec.IdleSeconds=300;
        available="";update="";checkedAt="";
        Snapshot("settings",1152,810);
        Snapshot("settings-wide",1536,800);
        Snapshot("settings-minimum",870,570);
        SetMaximized(true);Snapshot("settings-125",1536,824,1.25);SetMaximized(false);
        var current=Version.Parse(version);
        string next=new Version(current.Major,current.Minor,current.Build+1).ToString();
        string later=new Version(current.Major,current.Minor,current.Build+2).ToString();
        check=apply=>{if(apply)applies++;return "+"+next;};
        updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(available==next && applies==0,"check alone applied the update");
        Snapshot("settings-offer",1152,810);
        check=apply=>{if(apply)applies++;return "+"+later;};
        updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(applies==0 && !reboot && available=="" && update.Contains("变化"),"unconfirmed version installed");
        check=apply=>"已是本机最新版本 "+version;
        updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(checkedAt!="" && !reboot && update.Contains("最新版本"),"current version message");
        Snapshot("settings-current",1152,810);
        check=apply=>apply?"签名校验失败，已保留原版本。":"+"+next;
        updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));updateAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(!updating&&!reboot && update.Contains("失败"),"failed update restarted app");
        simulatedStartup=false;Snapshot("settings-error",870,650);
        check=realCheck;simulatedStartup=true;update="已更新至 v"+version+"，已重新启动。";
        pathsVisible=true;Snapshot("settings-expanded",1152,960);pathsVisible=false;
        Snapshot("settings-return",1152,810);update="";
        Snapshot("local-status",1152,690,1,true);
        Snapshot("local-status-125",1536,824,1.25,true);
        Assert(!autoCheck,"unexpected default poll");
        Navigate(4);Snapshot("changelog",1152,925);
        Snapshot("changelog-small",870,650);
        ToggleSchedule();Assert(autoCheck,"schedule did not enable");ToggleSchedule();Assert(!autoCheck,"schedule did not disable");
        Navigate(3);
        File.WriteAllText(FilePathFor("settings-tests.txt"),"Check only, changed package, invalid signature, latest version, success feedback, return intent match/expiry passed.");
    }
}
}

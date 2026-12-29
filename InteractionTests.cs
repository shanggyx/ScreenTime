using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ScreenTime {
public partial class Desk {
    static void TestBlockedActions(Desk d,Desk viewer){
        Assert(d.storageBusy && d.MigrationLocked && !d.shell.IsEnabled && !d.shell.IsHitTestVisible,"transfer did not guard window");
        Assert(d.moveCancel==null && d.activePanel==PanelKind.None,"confirmed move was cancellable");
        var job=d.plan;
        var old=d.locations;
        bool startup=d.Startup(),paused=d.rec.Paused,auto=d.autoCheck;
        d.Snapshot("migration-progress",1152,710,1,true);
        for(int i=0;i<3;i++){
            d.navItems[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            d.backButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            d.profileButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            d.closeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            d.Pause();d.Quit();d.ToggleStartup();d.ToggleSchedule();d.Export();d.OpenSearch();
            d.EditStorage();d.CancelMove();d.DismissMove();d.ExecuteStorage();d.CheckUpdate();
        }
        Assert(d.page==3 && d.Startup()==startup && d.rec.Paused==paused && d.autoCheck==auto && !d.quitting &&
            !d.quitAfterMove && !d.checking && !d.updating && d.exported=="" && d.activePanel==PanelKind.None &&
            d.MigrationLocked && d.plan==job && d.locations==old,"an action escaped the migration guard");
        Assert(d.migrationHint.Text.Contains("暂时无法操作"),"missing click feedback");
        d.DrawProgress();
        d.Snapshot("migration-blocked",870,570,1,true);
        d.Snapshot("migration-feedback",1152,726,1,true);
        Assert(viewer.SyncMigration() && viewer.MigrationLocked,"independent statistics did not lock");
        int original=viewer.page;
        viewer.Navigate(3);viewer.OpenSearch();viewer.Export();
        Assert(viewer.page==original && viewer.activePanel==PanelKind.None && viewer.exported=="" &&
            !viewer.shell.IsEnabled && viewer.migrationHint.Text.Contains("正在迁移"),"viewer interaction escaped");
    }
    void TestInteraction(string folder){
        var d=Fixture(folder,true);
        var ctx=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try{
            d.Navigate(3);d.EditStorage();
            var blocked=Path.Combine(folder,"Occupied");
            d.SelectFolder(0,blocked);
            ClickStorage(d);Assert(d.plan!=null && !d.MigrationLocked,"preflight shouldn't lock after preview");
            WriteFixture(Path.Combine(blocked,"other.txt"),"unrelated");
            ClickStorage(d,()=>Assert(d.MigrationLocked,"no guard on failed transfer"));
            Assert(!d.storageBusy && !d.MigrationLocked && !d.OtherWindowMoving() && d.shell.IsEnabled &&
                d.moveError && d.locations.Commits.Length==0 && d.plan==null,"failed move did not release guard");
            Assert(File.ReadAllText(Path.Combine(blocked,"other.txt"))=="unrelated","overwrote destination");
            d.navItems[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(d.page==1,"navigation did not resume after rollback");
            d.Navigate(3);d.DismissMove();
            d.Snapshot("local-caption",870,570,1,true);
            var status=FindGroup(d.frame,"LocalStatus");
            var dot=(FrameworkElement)status.Children[0];var label=(TextBlock)status.Children[1];
            var runs=label.Inlines.OfType<System.Windows.Documents.Run>().ToArray();
            Assert(runs.Length==2 && runs[0].Text=="仅保存在本机" && runs[1].Text.Contains("恢复点") &&
                label.ActualHeight>0 && label.ActualHeight<26,"local note line "+runs.Length+" height "+label.ActualHeight);
            Assert(Math.Abs(CenterY(dot,status)-CenterY(label,status))<=2,"local badge vertical alignment");
            foreach(int count in new[]{1,2,5,6,7,19}){
                var entries=Enumerable.Range(0,count).Select(i=>new Stat{
                    Key=i==0?"very-long-process-name-with-汉字-and-numbers-0123456789":"example"+i,
                    Seconds=i==0?6000:Math.Max(1,20-i),Count=1
                }).ToList();
                double total=entries.Sum(x=>x.Seconds);
                var share=d.TimeShare(entries,total);
                var host=new Grid();TextElementStyle(host);host.Children.Add(share);
                host.Measure(new Size(258,450));host.Arrange(new Rect(0,0,258,450));host.UpdateLayout();
                var legend=FindGroup(host,"ShareLegend");
                Assert(legend.Children.Count==Math.Min(count,6),"wrong legend length");
                double last=-1;
                for(int i=0;i<legend.Children.Count;i++){
                    var row=(Grid)legend.Children[i];
                    var symbol=(FrameworkElement)row.Children[0];
                    var badge=(FrameworkElement)row.Children[1];
                    var name=(TextBlock)row.Children[2];
                    var value=(TextBlock)row.Children[3];
                    double y=CenterY(row,legend);
                    Assert(last<0 || y-last>=23,"legend is not a single column");last=y;
                    Assert(new FrameworkElement[]{symbol,badge,name,value}.All(e=>Math.Abs(CenterY(e,legend)-y)<=1),"legend item center");
                    Assert(Math.Abs(value.TranslatePoint(new Point(value.ActualWidth,0),legend).X-legend.ActualWidth)<1 &&
                        name.TranslatePoint(new Point(name.ActualWidth,0),row).X+8<=value.TranslatePoint(new Point(),row).X,"percentage spacing");
                    bool other=i==5 && count>6;
                    Assert((name.Text=="其他")==other && (badge is Image)==!other,"unexpected aggregate or missing icon");
                    double seconds=other?entries.Skip(i).Sum(s=>s.Seconds):entries[i].Seconds;
                    Assert(value.Text==SharePercent(seconds/total),"incorrect percentage");
                }
            }
            File.WriteAllText(FilePathFor("interaction-ok.txt"),
                "PASS guarded copy, progress and click feedback, blocked repeated actions, viewer cooperation, unlock on failure and success.\n"+
                "PASS local status baseline, one-column legend for 1, 2, 5, 6, 7 and 19 apps, long labels, right-aligned percentages, icons and aggregate.");
        }finally{SynchronizationContext.SetSynchronizationContext(ctx);}
    }
    static double CenterY(FrameworkElement child,FrameworkElement parent){
        return child.TranslatePoint(new Point(0,child.ActualHeight/2),parent).Y;
    }
    static Panel FindGroup(DependencyObject root,string name){
        var p=root as Panel;
        if(p!=null && p.Name==name)return p;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var match=FindGroup(VisualTreeHelper.GetChild(root,i),name);
            if(match!=null)return match;
        }
        return null;
    }

    // Routed events exercise the window's handlers on the isolated desktop.
    // This never moves the pointer or injects system input.
    void CheckMigrationInput(){
        if(!qa || !OnTestDesktop())throw new Exception("Private desktop required");
        int original=page;var state=win.WindowState;
        var hwnd=new WindowInteropHelper(win).Handle;
        EventWaitHandle signal=null;
        try{
            if(browsing){
                signal=new EventWaitHandle(true,EventResetMode.ManualReset,MigrationSignalName);
                Assert(SyncMigration(),"viewer missed signal");
            }else Assert(EnterMigration("正在复制并校验文件…"),"failed to signal migration");
            win.UpdateLayout();
            Assert(!shell.IsEnabled && !navItems[0].IsEnabled && !closeButton.IsEnabled,"underlay still enabled");
            foreach(FrameworkElement item in new FrameworkElement[]{navItems[1],searchHost,bellButton,minimizeButton,maximizeButton,closeButton}){
                var xy=item.TranslatePoint(new Point(item.ActualWidth/2,item.ActualHeight/2),frame);
                var hit=frame.InputHitTest(xy) as DependencyObject;
                Assert(hit==migrationShade || hit!=null && migrationShade.IsAncestorOf(hit),"click missed modal");
            }
            Assert(HitTestWindow(hwnd,frame,frame.ActualWidth*.54,32)==1,"drag area remained interactive");
            var mouse=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent};
            migrationShade.RaiseEvent(mouse);
            Assert(mouse.Handled && migrationHint.Text.Contains("正在迁移"),"mouse feedback unavailable");
            foreach(var key in new[]{Key.K,Key.P,Key.F5,Key.Escape,Key.Left,Key.Return,Key.Tab}){
                var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(win),Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                migrationShade.RaiseEvent(e);
                Assert(e.Handled,"shortcut escaped");
            }
            navItems[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(!browsing){
                bool wasPaused=rec.Paused;
                tray.ContextMenuStrip.Items["PauseRecorder"].PerformClick();
                tray.ContextMenuStrip.Items["ExitRecorder"].PerformClick();
                Assert(rec.Paused==wasPaused && !quitAfterMove,"tray action bypassed the dialog");
            }
            win.Close();
            Assert(win.IsVisible && win.WindowState==state && !quitting && page==original,"closed or navigated while locked");
            File.AppendAllText(FilePathFor("migration-guard.txt"),"PASS dialog, toolbar, caption, sidebar, keyboard, click feedback and close"+Environment.NewLine);
        }finally{
            if(signal!=null)signal.Dispose();
            if(browsing)SyncMigration();else LeaveMigration();
            win.UpdateLayout();
        }
        Assert(shell.IsEnabled && !MigrationLocked && closeButton.IsEnabled && !OtherWindowMoving(),"guard remained active");
    }
}
}

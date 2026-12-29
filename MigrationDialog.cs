using System;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;

namespace ScreenTime {
public partial class Desk {
    // A session-local signal lets the separate statistics process join the
    // guard without reading paths or treating an old crash receipt as a lock.
    EventWaitHandle migrationSignal;
    string migrationSignalName;
    string MigrationSignalName {
        get{
            if(migrationSignalName==null){
                var key=Encoding.UTF8.GetBytes(storage.AppFolder.ToUpperInvariant());
                migrationSignalName=@"Local\ScreenTime.Move."+RemoteUpdate.Digest(key);
            }
            return migrationSignalName;
        }
    }
    DockPanel shell;
    Grid migrationShade;
    TextBlock phaseLabel,migrationHint;
    Popup calendarPopup;
    bool MigrationLocked {get{return migrationShade!=null;}}
    bool EnterMigration(string phase){
        if(MigrationLocked || browsing || quitting)return false;
        try{
            bool created;
            var handle=new EventWaitHandle(true,EventResetMode.ManualReset,MigrationSignalName,out created);
            if(!created && handle.WaitOne(0)){handle.Dispose();return false;}
            migrationSignal=handle;
            if(!created)handle.Set();
            ShowMigration(phase);
            return true;
        }catch{
            LeaveMigration();
            return false;
        }
    }
    bool OtherWindowMoving(){
        EventWaitHandle handle;
        try{
            if(EventWaitHandle.TryOpenExisting(MigrationSignalName,out handle))
                using(handle)return handle.WaitOne(0);
        }catch(UnauthorizedAccessException){return System.IO.File.Exists(storage.Transfer);}
        catch(System.IO.IOException){return System.IO.File.Exists(storage.Transfer);}
        return false;
    }
    bool SyncMigration(){
        if(!browsing)return MigrationLocked;
        if(OtherWindowMoving()){
            if(!MigrationLocked)ShowMigration("主程序正在处理存储位置，请稍候。");
            return true;
        }
        if(MigrationLocked){
            // Reload the committed map before allowing a viewer action again.
            try{SyncReader();}finally{LeaveMigration();}
        }
        return false;
    }
    void ShowMigration(string phase){
        HidePanel();
        if(calendarPopup!=null)calendarPopup.IsOpen=false;
        var shade=new Grid{Background=C("#4120242C"),Cursor=Cursors.Arrow,ForceCursor=true,Focusable=true};
        WindowChrome.SetIsHitTestVisibleInChrome(shade,true);
        AutomationProperties.SetName(shade,"正在迁移数据");
        var panel=Stack();
        var title=Stack(true);
        var glyph=Box(Icon(StorageIcon,Orange,21),Pale,10,8,false);
        title.Children.Add(glyph);
        title.Children.Add(Margin(Strong("正在迁移数据",18),12));
        panel.Children.Add(title);
        phaseLabel=Txt(phase,14,Ink,true);
        moveCounter=Txt("",13,Secondary);
        panel.Children.Add(Margin(Pair(phaseLabel,moveCounter),0,20,0,10));
        moveBar=new ProgressBar{Height=6,Foreground=C(Orange),Background=C(Line),BorderThickness=new Thickness(0),
            IsIndeterminate=browsing || recoveringMove || plan==null || plan.Total==0};
        AutomationProperties.SetName(moveBar,"迁移进度");
        panel.Children.Add(moveBar);
        migrationHint=Note("完成后会自动恢复操作，请勿断开相关磁盘。");
        panel.Children.Add(Margin(migrationHint,0,14));
        var card=new Grid{Width=434,HorizontalAlignment=H.Center,VerticalAlignment=V.Center};
        var shadow=Box(null,White,16,0,false);
        shadow.Effect=new System.Windows.Media.Effects.DropShadowEffect{
            Color=Colors.Black,Opacity=.13,BlurRadius=30,ShadowDepth=6
        };
        card.Children.Add(shadow);
        card.Children.Add(Box(panel,White,16,24));
        shade.Children.Add(card);
        migrationShade=shade;
        frame.Children.Add(shade);
        shell.IsEnabled=false;
        shell.IsHitTestVisible=false;
        if(win!=null && win.IsActive && win.IsKeyboardFocusWithin)shade.Focus();
        DrawProgress();
    }
    void MigrationStage(string phase){
        if(!MigrationLocked)return;
        phaseLabel.Text=phase;
        moveCounter.Text="";
        moveBar.IsIndeterminate=true;
    }
    void DrawProgress(){
        if(!MigrationLocked || moveBar.IsIndeterminate || plan==null)return;
        long done=Math.Min(plan.Total,Interlocked.Read(ref moveBytes));
        moveBar.Value=100.0*done/Math.Max(1,plan.Total);
        moveCounter.Text=FileSize(done)+" / "+FileSize(plan.Total);
    }
    // No OS dialog, forced activation or queued action after the move.
    bool BlockMigrationInput(){
        bool wasLocked=MigrationLocked;
        if(!SyncMigration())return wasLocked;
        migrationHint.Text="数据正在迁移，暂时无法操作。请等待迁移完成。";
        migrationHint.Foreground=C(Accent);
        return true;
    }
    void LeaveMigration(){
        if(migrationShade!=null){
            frame.Children.Remove(migrationShade);
            migrationShade=null;phaseLabel=null;migrationHint=null;
            moveBar=null;moveCounter=null;
            shell.IsHitTestVisible=true;shell.IsEnabled=true;
        }
        if(migrationSignal!=null){
            using(migrationSignal)migrationSignal.Reset();
            migrationSignal=null;
        }
    }
    void ProtectWindow(Window window){
        window.PreviewMouseDown+=(o,e)=>{if(BlockMigrationInput())e.Handled=true;};
        window.PreviewMouseWheel+=(o,e)=>{if(BlockMigrationInput())e.Handled=true;};
        window.PreviewTouchDown+=(o,e)=>{if(BlockMigrationInput())e.Handled=true;};
        window.PreviewTextInput+=(o,e)=>{if(BlockMigrationInput())e.Handled=true;};
        window.Closing+=(o,e)=>{if(!quitting && BlockMigrationInput())e.Cancel=true;};
    }
}
}

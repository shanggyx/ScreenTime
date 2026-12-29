using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;

namespace ScreenTime {
public partial class Desk {
    string[] movePaths;
    string moveNotice="",movePhase="";
    bool storageBusy,moveError,quitAfterMove;
    StorageMove plan;
    CancellationTokenSource moveCancel;
    ProgressBar moveBar;
    TextBlock moveCounter;
    Button moveNext;
    long moveBytes;
    static string FileSize(long bytes){
        if(bytes<1024)return bytes+" B";
        if(bytes<1048576)return (bytes/1024.0).ToString("0.#")+" KB";
        if(bytes<1073741824)return (bytes/1048576.0).ToString("0.#")+" MB";
        return (bytes/1073741824.0).ToString("0.##")+" GB";
    }
    string QuotaHint(){
        int left=2-locations.Used(DateTime.UtcNow);
        if(left==0){
            var when=locations.AvailableAt.ToLocalTime();
            if(when.Ticks%TimeSpan.TicksPerSecond!=0)when=when.AddSeconds(1);
            return "最近 7 天已迁移 2 次。下次可迁移时间为 "+Date(when,"yyyy.MM.dd HH:mm:ss")+"。";
        }
        return "滚动 7 天内最多迁移 2 次，还可迁移 "+left+" 次。一起迁移只算 1 次，取消或失败不计。";
    }
    void RefreshStorage(bool reveal=true){
        if(quitting || page!=3)return;
        Refresh(false);
        if(reveal && !qa)root.Dispatcher.BeginInvoke(new Action(()=>{
            if(!quitting && page==3 && scroller!=null)scroller.ScrollToEnd();
        }),DispatcherPriority.Loaded);
    }
    bool CanMove(){
        if(MigrationLocked || storageBusy || browsing || quitting)return false;
        if(recoveringMove || File.Exists(storage.Transfer))moveNotice="上次迁移尚有清理工作，请检查相关磁盘，稍后重试。";
        else if(offline||rec.Fault||!mapReadable)moveNotice="原存储位置暂不可用，请先恢复磁盘连接或写入权限。";
        else if(checking||updating)moveNotice="请等本次更新操作结束后再迁移。";
        else if(locations.Used(DateTime.UtcNow)>=2)moveNotice=QuotaHint();
        else return true;
        moveError=true;RefreshStorage();return false;
    }
    bool recoveringMove;
    async void RecoverInterruptedMove(){
        if(recoveringMove || storageBusy || checking || updating || browsing || quitting || !mapReadable || !File.Exists(storage.Transfer))return;
        recoveringMove=true;
        if(!EnterMigration("正在恢复上次中断的迁移…")){recoveringMove=false;return;}
        try{
            int skipped=await Task.Run(()=>StorageMove.RecoverTransfer(storage));
            moveError=skipped!=0;
            moveNotice=moveError?"已按上次保存的位置启动，部分副本未清理，请核对原目录和目标目录。":
                "已处理上次中断的迁移，当前使用的位置可在「查看路径」中核对。";
        }catch{
            moveError=true;moveNotice="已保留当前存储设置。请连接迁移涉及的原磁盘和目标磁盘，拾时将自动重试清理。";
        }finally{recoveringMove=false;LeaveMigration();RefreshStorage(false);}
    }
    void EditStorage(){
        if(!CanMove())return;
        plan=null;movePaths=(string[])locations.Folders.Clone();
        moveNotice="";moveError=false;pathsVisible=false;RefreshStorage();
    }
    void DismissMove(){
        if(BlockMigrationInput())return;
        if(storageBusy){CancelMove();return;}
        plan=null;movePaths=null;moveNotice="";moveError=false;RefreshStorage(false);
    }
    sealed class PickerOwner:Forms.IWin32Window {
        public IntPtr Handle{get;private set;}
        internal PickerOwner(Window owner){Handle=new WindowInteropHelper(owner).Handle;}
    }
    void PickFolder(int index){
        if(qa || win==null || movePaths==null || plan!=null || storageBusy)return;
        try{
            using(var picker=new Forms.FolderBrowserDialog()){
                picker.ShowNewFolderButton=true;
                picker.Description=index<0?"请选择上级目录，拾时会分别使用 Data、Backups 和 Updates 子目录。":
                    "为「"+LocalFolders.Names[index]+"」选择空的本地专用文件夹。";
                if(picker.ShowDialog(new PickerOwner(win))!=Forms.DialogResult.OK)return;
                SelectFolder(index,picker.SelectedPath);
            }
        }catch{moveError=true;moveNotice="无法选择文件夹，可直接输入本机目录的完整路径。";}
        RefreshStorage();
    }
    void SelectFolder(int index,string path){
        if(index<0){
            for(int i=0;i<3;i++)movePaths[i]=Path.Combine(path,LocalFolders.Suffix[i]);
        }else movePaths[index]=path;
        moveNotice="";moveError=false;
    }
    FrameworkElement FolderRow(int i){
        var row=Cols(101,0,-1);
        Put(row,Strong(LocalFolders.Names[i],13.5),0);
        var input=new TextBox{Text=movePaths[i],FontSize=13.5,MinHeight=36,MaxLength=220,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=V.Center,
            Padding=new Thickness(9,6,8,6),Background=C(White),Foreground=C(Ink),BorderBrush=C("#DEDDD9"),BorderThickness=new Thickness(1)};
        System.Windows.Automation.AutomationProperties.SetName(input,LocalFolders.Names[i]+"新目录");
        var values=movePaths;
        input.TextChanged+=delegate{values[i]=input.Text;};
        Put(row,input,1);
        var choose=Btn("选择…",()=>PickFolder(i),White,Ink,36,14,true);
        System.Windows.Automation.AutomationProperties.SetName(choose,"选择"+LocalFolders.Names[i]+"目录");
        Put(row,Margin(choose,10),2);return row;
    }
    FrameworkElement PreviewRow(int i){
        var group=Stack();
        var count=Strong(plan.Counts[i]+" 个文件  ·  "+FileSize(plan.Sizes[i]),13,Secondary);
        group.Children.Add(Pair(Strong(LocalFolders.Names[i],14),count));
        group.Children.Add(Margin(Note("原位置　"+locations.Folders[i]),0,3));
        group.Children.Add(Margin(Note("新位置　"+plan.After.Folders[i],Green),0,2));
        return group;
    }
    FrameworkElement StorageEditor(){
        var editor=Stack();
        if(plan==null){
            var all=Btn("统一选择上级目录",()=>PickFolder(-1),White,Ink,34,13,true);
            editor.Children.Add(Pair(Strong("更改存储位置",16),all));
            editor.Children.Add(Margin(Note("只改需要移动的目录，其他项保持原样。统一选择后会分别创建 Data、Backups、Updates。"),0,5,0,3));
            for(int i=0;i<3;i++)editor.Children.Add(Margin(FolderRow(i),0,9));
            editor.Children.Add(Margin(Note("请选择本机 NTFS 固定盘上的空目录或新目录，避开共享或同步文件夹。"),0,10));
        }else{
            editor.Children.Add(Pair(Strong("确认迁移范围",16),
                Strong("合计 "+plan.Count+" 个文件  ·  "+FileSize(plan.Total),13,Accent)));
            for(int i=0;i<3;i++)if(plan.Changed(i)){
                editor.Children.Add(Margin(Rule(),0,12,0,10));
                editor.Children.Add(PreviewRow(i));
            }
            if(plan.Changed(0))editor.Children.Add(Margin(Note("使用记录包含历史、偏好、已缓存的应用图标和导出的 CSV 文件。"),0,9));
            editor.Children.Add(Margin(Note("只移动以上项目。复制校验通过后统一切换目录，再清理原文件。"),0,5));
            editor.Children.Add(Margin(Note("确认后无法中途取消。迁移期间拾时会暂时锁定操作，后台记录保持原状态。",Accent),0,5));
        }
        editor.Children.Add(Margin(Note(QuotaHint(),Dark),0,5));
        if(moveNotice!="")editor.Children.Add(Margin(Note(moveNotice,moveError?Accent:Green),0,9));
        var actions=Stack(true);actions.HorizontalAlignment=H.Right;
        if(plan!=null)actions.Children.Add(Margin(Btn("上一步",()=>{plan=null;moveNotice="";RefreshStorage();},White,Ink,38,16,true),0,0,9));
        actions.Children.Add(Btn("取消",DismissMove,White,Ink,38,16,true));
        moveNext=plan==null?AccentButton("预览迁移",PreviewStorage):AccentButton("确认迁移",ExecuteStorage);
        actions.Children.Add(Margin(moveNext,10));editor.Children.Add(Margin(actions,0,11));
        return Box(editor,Bg,10,16,false);
    }
    FrameworkElement StorageProgress(){
        var p=Stack();
        p.Children.Add(Strong(movePhase,15));
        p.Children.Add(Margin(new ProgressBar{Height=6,Foreground=C(Orange),Background=C(Line),BorderThickness=new Thickness(0),
            IsIndeterminate=true},0,13,0,12));
        if(moveCancel!=null && !moveCancel.IsCancellationRequested)
            p.Children.Add(Pair(Note("正在准备预览，尚未移动文件。"),Btn("取消预览",CancelMove,White,Ink,32,13,true)));
        return Box(p,Bg,10,16,false);
    }
    void CancelMove(){
        if(BlockMigrationInput() || moveCancel==null || moveCancel.IsCancellationRequested)return;
        moveCancel.Cancel();movePhase="正在取消预览…";RefreshStorage();
    }
    void StartMove(string phase){
        HidePanel();pictures.Suspend();storageBusy=true;moveNotice="";moveError=false;
        if(plan==null)moveCancel=new CancellationTokenSource();
        movePhase=phase;Interlocked.Exchange(ref moveBytes,0);
        RefreshStorage();
    }
    void EndMove(){
        if(moveCancel!=null)moveCancel.Dispose();
        moveCancel=null;storageBusy=false;
        LeaveMigration();
        pictures.Resume(offline?null:locations);
        if(quitAfterMove){Quit();return;}
        if(page==3)RefreshStorage();else if(!quitting)Refresh(false);
    }
    void ShowMoveFailure(Exception ex){
        moveError=!(ex is OperationCanceledException);
        moveNotice=!moveError?"已取消。原位置和剩余次数不变。":
            ex is MoveProblem?ex.Message:
            ex is UnauthorizedAccessException?"目录读写权限不足，已保留原位置。":
            ex is PathTooLongException?"文件路径过长，请选择更短的目录。":
            "无法完成迁移。请检查磁盘空间、目录权限或文件占用。原位置和剩余次数不变。";
        plan=null;
    }
    async void PreviewStorage(){
        if(movePaths==null || plan!=null || !CanMove())return;
        string[] requested=(string[])movePaths.Clone();
        StartMove("正在检查目录与可用空间…");
        try{
            var token=moveCancel.Token;
            var proposal=await Task.Run(()=>new StorageMove(storage,locations,requested,DateTime.UtcNow),token);
            token.ThrowIfCancellationRequested();
            plan=proposal;
        }catch(Exception ex){ShowMoveFailure(ex);}
        finally{EndMove();}
    }
    async void ExecuteStorage(){
        if(plan==null||!CanMove())return;
        var job=plan;
        Interlocked.Exchange(ref moveBytes,0);
        const string copying="正在复制并校验文件…";
        if(!EnterMigration(copying)){
            moveError=true;moveNotice="暂时无法锁定存储位置，原文件未移动，请稍后重试。";RefreshStorage();return;
        }
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
        timer.Tick+=delegate{DrawProgress();};
        Exception failure=null;
        try{
            StartMove(copying);timer.Start();
            await Task.Run(()=>job.Prepare(CancellationToken.None,n=>Interlocked.Add(ref moveBytes,n)));
            MigrationStage("正在核对最新记录并切换目录…");
            await Dispatcher.Yield(DispatcherPriority.Background);
            if(quitting||offline||rec.Fault)throw new IOException();
            HidePanel();
            if(watch!=null)watch.Tick();
            if(rec.Fault)throw new IOException();
            rec.Flush();
            var next=job.After.OpenJournal();
            job.Commit();
            locations=job.After;rec.UseJournal(next);
            MigrationStage("正在清理已迁移的原文件…");
            int skipped=await Task.Run(()=>job.Finish());
            movePaths=null;plan=null;pathsVisible=page==3 && (qa||win!=null&&win.IsVisible);moveError=skipped!=0;
            moveNotice=skipped==0?"迁移完成，已使用新位置。本次计 1 次。":
                "已切换到新位置。部分原文件被占用或已变化，仍保留在原位置，请核对。";
        }catch(Exception ex){failure=ex;}
        try{
            if(failure!=null && job.Committed){
                locations=job.After;rec.UseJournal(locations.OpenJournal());
                plan=null;movePaths=null;pathsVisible=false;moveError=true;
                moveNotice="已切换到新位置，请检查原目录是否有未清理的文件。";
            }else if(failure!=null){
                MigrationStage("正在恢复原存储位置…");
                int remaining=await Task.Run(()=>job.Rollback());
                ShowMoveFailure(failure);
                if(remaining!=0){moveError=true;moveNotice+=" 部分临时副本未能清理，请检查目标磁盘。";}
            }
            // Drain already queued clicks while the guard is still in place.
            await Dispatcher.Yield(DispatcherPriority.Background);
        }finally{timer.Stop();EndMove();}
    }
}
}

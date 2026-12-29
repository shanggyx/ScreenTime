using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ScreenTime {
public partial class Desk {
    static void Refused(Action attempt,string scope){
        bool stopped=false;
        try{attempt();}
        catch(IOException){stopped=true;}
        catch(UnauthorizedAccessException){stopped=true;}
        catch(OperationCanceledException){stopped=true;}
        catch(System.Security.Cryptography.CryptographicException){stopped=true;}
        Assert(stopped,"unexpected success: "+scope);
    }
    static string[] Targets(StoreMap old,string parent,int mask){
        return Enumerable.Range(0,3).Select(i=>(mask&(1<<i))!=0?
            Path.Combine(parent,LocalFolders.Suffix[i]):old.Folders[i]).ToArray();
    }
    static void WriteFixture(string path,string value){
        Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,value);
    }
    static DateTime DataDay=new DateTime(2026,12,31,23,59,55);
    static DateTime MoveStart=new DateTime(2027,1,3,23,59,59,DateTimeKind.Utc);
    Desk Fixture(string folder,bool seed){
        var d=new Desk{qa=true,version=version,home=Path.Combine(folder,"Home")};
        d.Init();
        if(seed){
            Assert(!d.offline,"fixture offline");
            d.rec.Log.Save(new Span(DataDay,DataDay.AddSeconds(10),"example"));
            d.rec.Log.Checkpoint(new Span(DataDay.AddSeconds(10),DataDay.AddSeconds(13),"example"));
            d.rec.IdleSeconds=180;d.rec.Paused=true;d.SaveConfig();
            d.autoCheck=true;Assert(d.SaveSchedule(),"schedule");
            WriteFixture(Path.Combine(d.home,"Exports","old","sample.csv"),"fixture");
            WriteFixture(Path.Combine(d.home,"Publisher","do-not-move.txt"),"private");
            WriteFixture(Path.Combine(d.locations.Data,"nested","sample.txt"),"archive");
            WriteFixture(d.CachedPackage,"cache");
            WriteFixture(Path.Combine(d.locations.Folders[2],"unrelated.txt"),"other");
        }
        return d;
    }
    static void AssertHistory(Desk d,double seconds){
        Assert(!d.offline && d.rec.Paused && d.rec.IdleSeconds==180 && d.autoCheck,"preferences lost");
        var rows=d.rec.Log.Read(DataDay.Date,DataDay.Date.AddDays(2),null);
        Assert(rows.Sum(s=>s.Seconds)==seconds,"cross-year history changed");
        Assert(File.ReadAllText(Path.Combine(d.Profile,"Exports","old","sample.csv"))=="fixture","export lost");
        Assert(File.ReadAllText(Path.Combine(d.locations.Data,"nested","sample.txt"))=="archive","nested history");
        Assert(File.ReadAllText(Path.Combine(d.home,"Publisher","do-not-move.txt"))=="private" &&
            !Directory.Exists(Path.Combine(d.locations.Data,"Publisher")),"unrelated profile contents");
        Assert(File.ReadAllText(Path.Combine(d.storage.Default.Folders[2],"unrelated.txt"))=="other","unrelated cache contents");
    }
    void CheckEachLocation(string parent){
        foreach(int mask in new[]{1,2,4,3,5,6,7}){
            string root=Path.Combine(parent,"set-"+mask);
            var d=Fixture(root,true);
            var original=d.locations.Copy();
            var input=Targets(original,Path.Combine(root,"First"),mask);
            for(int i=0;i<3;i++)if((mask&(1<<i))!=0)Directory.CreateDirectory(input[i]);
            var first=new StorageMove(d.storage,original,input,MoveStart);
            Assert(first.Count>0 && first.Total>0,"empty preview");
            first.Prepare(CancellationToken.None,null);
            // A new session and an export arrive after the background pass.
            d.rec.Log.Recover();d.rec.Log.Save(new Span(DataDay.AddSeconds(13),DataDay.AddSeconds(17),"late"));
            WriteFixture(Path.Combine(d.Profile,"Exports","late.csv"),"late");
            first.Commit(MoveStart);
            Assert(first.Committed && first.Finish()==0,"first cleanup "+mask);
            var opened=Fixture(root,false);
            AssertHistory(opened,17);
            Assert(File.ReadAllText(opened.CachedPackage)=="cache" && File.Exists(Path.Combine(opened.Profile,"Exports","late.csv")),"late files");
            Assert(opened.locations.Same(first.After) && opened.locations.Used(MoveStart)==1,"restart/quota");
            var bytes=File.ReadAllBytes(d.storage.Locator);
            Assert(!Encoding.UTF8.GetString(bytes).Contains("First") && !Encoding.Unicode.GetString(bytes).Contains("First"),"plaintext locator");
            for(int i=0;i<3;i++){
                bool moved=(mask&(1<<i))!=0;
                Assert(moved==first.Changed(i) && moved==(opened.locations.Marks[i]!=""),"wrong selected set");
                if(moved)LocalFolders.CheckPrivate(opened.locations.Folders[i]);
                string file=i==2?"latest.st":"2026-12-31.tsv";
                Assert(File.Exists(Path.Combine(original.Folders[i],file))!=moved && File.Exists(Path.Combine(opened.locations.Folders[i],file)),"original handling");
            }
            var next=MoveStart.AddSeconds(2);
            var second=new StorageMove(opened.storage,opened.locations,Targets(opened.locations,Path.Combine(root,"Second"),7),next);
            second.Prepare(CancellationToken.None,null);second.Commit(next);
            Assert(second.Finish()==0,"second cleanup "+mask);
            var again=Fixture(root,false);AssertHistory(again,17);
            Assert(again.locations.Used(next)==2 && again.locations.AvailableAt==MoveStart.AddDays(7),"quota reset on Monday");
            var third=Targets(again.locations,Path.Combine(root,"Third"),1);
            Refused(()=>new StorageMove(again.storage,again.locations,third,MoveStart.AddDays(7).AddTicks(-1)),"last tick of rolling week");
            Assert(new StorageMove(again.storage,again.locations,third,MoveStart.AddDays(7)).Changed(0),"exact 168 hours");
            Assert(again.locations.Used(next.AddDays(7))==0,"rolling expiry");
            if(mask!=7)continue;
            var mainFile=Path.Combine(again.locations.Data,"2026-12-31.tsv");
            File.Move(mainFile,mainFile+".offline");
            var index=SearchIndex(again.locations.Data,DataDay.AddMinutes(1),CancellationToken.None,again.locations.Backups);
            Assert(index.Sum(row=>row.Seconds)==17,"search did not follow backup");
            var marker=Path.Combine(again.locations.Backups,StoreMap.Marker(again.locations.Marks[1]));
            File.Move(marker,marker+".hold");
            var absent=Fixture(root,false);
            Assert(absent.offline && !Directory.Exists(original.Data),"lost volume fell back to default");
            Refused(()=>again.rec.Log.Checkpoint(new Span(DataDay,DataDay.AddSeconds(1),"missing")),"write on replaced volume");
            File.Move(marker+".hold",marker);absent.LoadStorage();AssertHistory(absent,17);
            File.Move(again.storage.Locator,again.storage.Locator+".missing");
            var missingIndex=Fixture(root,false);AssertHistory(missingIndex,17);
            Assert(missingIndex.locations.Used(next)==2,"missing primary reset quota");
            File.WriteAllBytes(again.storage.Locator,new byte[]{1,2,3});
            AssertHistory(Fixture(root,false),17);
            File.WriteAllBytes(again.storage.Mirror,new byte[]{1,2,3});
            var invalid=Fixture(root,false);
            Assert(invalid.offline && !invalid.mapReadable && !Directory.Exists(original.Data),"corrupt locator fell back");
        }
    }
    void CheckRefusals(string root){
        var d=Fixture(root,true);var a=d.locations;
        string dest=Path.Combine(root,"New");
        var correct=Targets(a,dest,7);
        Action<string[]> reject=paths=>Refused(()=>new StorageMove(d.storage,a,paths,MoveStart),"path check");
        foreach(string path in new[]{@"..\relative",@"\\localhost\share\test",@"\\?\C:\private",@"C:\",@"C:\aux",
            dest+@"\..\bad",dest+"\\bad.",dest+@"\bad:stream",dest+@"\OneDrive\Data",a.Data.ToUpperInvariant(),a.Backups,
            Path.Combine(a.Data,"Child"),d.home,d.storage.AppFolder,Path.Combine(d.storage.AppFolder,"cache"),
            Path.Combine(d.home,"Publisher","Private"),Path.Combine(d.home,"Exports","private")}){
            var trial=(string[])a.Folders.Clone();trial[0]=path;reject(trial);
        }
        reject(new[]{dest,dest.ToUpperInvariant(),correct[2]});
        reject(new[]{LocalFolders.Resolve(a.Data),a.Backups,a.Folders[2]});
        string alias=Path.Combine(home,"TestLinks","Alias");
        Assert(Directory.Exists(alias) && (File.GetAttributes(alias)&FileAttributes.ReparsePoint)!=0,"junction fixture missing");
        reject(new[]{Path.Combine(alias,"Child"),a.Backups,a.Folders[2]});
        reject(new[]{dest,correct[1],correct[2]});
        string existing=Path.Combine(dest,"occupied","untouched.txt");
        WriteFixture(existing,"keep");reject(new[]{Path.GetDirectoryName(existing),correct[1],correct[2]});
        WriteFixture(Path.Combine(dest,"repo",".git","HEAD"),"test");
        reject(new[]{Path.Combine(dest,"repo","local"),correct[1],correct[2]});
        Assert(File.ReadAllText(existing)=="keep","overwrote an unrelated file");
        var cancelled=new StorageMove(d.storage,a,correct,MoveStart);
        using(var token=new CancellationTokenSource()){
            Refused(()=>cancelled.Prepare(token.Token,n=>token.Cancel()),"cancel");
            Assert(cancelled.Rollback()==0 && !File.Exists(d.storage.Locator),"cancel rollback");
        }
        Directory.CreateDirectory(correct[0]);
        var race=new StorageMove(d.storage,a,correct,MoveStart);
        race.Prepare(CancellationToken.None,null);
        WriteFixture(Path.Combine(correct[2],"arrived.txt"),"keep");
        Refused(()=>race.Commit(MoveStart),"collision after preview");
        Assert(race.Rollback()==0 && Directory.Exists(correct[0]) && !Directory.EnumerateFileSystemEntries(correct[0]).Any(),"restore empty directory");
        Assert(!Directory.Exists(correct[1]) && File.ReadAllText(Path.Combine(correct[2],"arrived.txt"))=="keep","partial rollback");
        var changed=Targets(a,Path.Combine(root,"Tamper"),1);
        var corrupt=new StorageMove(d.storage,a,changed,MoveStart);
        corrupt.Prepare(CancellationToken.None,null);
        var temp=Directory.GetDirectories(Path.GetDirectoryName(changed[0]),".st-move-*").Single();
        var staged=Path.Combine(temp,"nested","sample.txt");
        File.WriteAllText(staged,"invalid");
        Refused(()=>corrupt.Commit(MoveStart),"same size corruption");
        Assert(corrupt.Rollback()==0,"corrupt rollback");
        var locked=new StorageMove(d.storage,a,changed,MoveStart);
        locked.Prepare(CancellationToken.None,null);
        using(var hold=new FileStream(Path.Combine(a.Data,"nested","sample.txt"),FileMode.Open,FileAccess.Read,FileShare.Read))
            Refused(()=>locked.Commit(MoveStart),"non-deletable source");
        Assert(locked.Rollback()==0 && !File.Exists(d.storage.Locator),"lock rollback");
        d.rec.Log.Recover();AssertHistory(d,13);
        var clock=a.Copy();clock.CommitAt(MoveStart);
        Refused(()=>clock.CommitAt(MoveStart.AddSeconds(-1)),"clock rollback");
    }
    static void ClickStorage(Desk d,Action during=null){
        var button=d.moveNext;
        Assert(button!=null && button.IsEnabled,"move action disabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(during!=null)during();
        if(!d.storageBusy)return;
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};
        int ticks=0;
        timer.Tick+=delegate{if(!d.storageBusy||++ticks>1400)frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
        Assert(!d.storageBusy,"storage operation timeout");
    }
    void CheckStorageUI(string folder){
        var d=Fixture(folder,true);
        d.rec.Log.Recover();
        var view=new Desk{qa=true,version=version,browsing=true,home=d.home};view.Init();
        var prior=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try{
            d.Navigate(3);d.EditStorage();
            d.SelectFolder(-1,@"F:\个人存储\拾时");
            d.SelectFolder(1,@"F:\备份\拾时");
            d.Snapshot("storage-example",1152,665,1,true);
            d.SelectFolder(-1,Path.Combine(folder,"DesktopData"));
            Assert(d.movePaths.SequenceEqual(Targets(d.locations,Path.Combine(folder,"DesktopData"),7)),"group selection");
            d.SelectFolder(2,Path.Combine(folder,"PatchOnly"));
            d.Snapshot("storage-edit",1152,810,1,true);
            d.Snapshot("storage-small",870,570,1,true);
            ClickStorage(d);
            Assert(d.plan!=null && d.plan.Changed(0) && d.plan.Changed(2),"preview failed: "+d.moveNotice);
            Assert(!Directory.Exists(d.movePaths[0])&&!File.Exists(d.storage.Locator),"preview wrote files");
            d.Snapshot("storage-confirm",1152,810,1,true);
            d.DismissMove();
            Assert(d.locations.Commits.Length==0,"cancel counted");
            d.EditStorage();d.SelectFolder(-1,Path.Combine(folder,"DesktopData"));
            ClickStorage(d);Assert(d.plan!=null,"second preview");
            d.rec.Pending=new Span(DataDay.AddSeconds(13),DataDay.AddSeconds(17),"pending");
            ClickStorage(d,()=>TestBlockedActions(d,view));
            Assert(!d.MigrationLocked && !view.SyncMigration() && d.shell.IsEnabled && view.shell.IsEnabled,"guard not removed");
            Assert(!d.moveError && d.plan==null && d.locations.Commits.Length==1,"UI migration failed: "+d.moveNotice);
            AssertHistory(d,17);
            view.SyncReader();Assert(view.locations.Same(d.locations) && view.rec.Log.Backup==d.locations.Backups,"viewer path refresh");
            d.rec.Paused=false;d.rec.Sample(DataDay.AddSeconds(20),"after",0,false);
            d.rec.Sample(DataDay.AddSeconds(22),"after",0,false);d.rec.Flush();
            d.rec.Paused=true;d.SaveConfig();
            AssertHistory(Fixture(folder,false),19);
            d.Snapshot("storage-done",1152,810,1,true);
        }finally{SynchronizationContext.SetSynchronizationContext(prior);}
    }
    void CheckCustomCache(string root){
        var d=Fixture(root,true);
        var pkg=RemoteUpdate.Read(File.ReadAllBytes(Path.Combine(home,"Updates","latest.json")));
        var bytes=File.ReadAllBytes(CachedPackage);
        File.WriteAllBytes(d.CachedPackage,bytes);
        var target=Targets(d.locations,Path.Combine(root,"Chosen"),4);
        var job=new StorageMove(d.storage,d.locations,target,MoveStart);
        job.Prepare(CancellationToken.None,null);job.Commit(MoveStart);Assert(job.Finish()==0,"cache cleanup");
        d.LoadStorage();
        Assert(!File.Exists(d.storage.Default.Package) && File.Exists(d.CachedPackage),"old cache retained");
        var install=Path.Combine(home,"PatchCheck","Installed");
        string oldFile=Path.Combine(install,"app.st");
        var old=File.ReadAllBytes(oldFile);string from=File.ReadAllText(Path.Combine(home,"PatchCheck","from.txt")).Trim();
        Assert(Version.Parse(from)<Version.Parse(pkg.version),"test needs an older host");
        bytes[40]^=1;File.WriteAllBytes(d.CachedPackage,bytes);
        bool rejected=false;
        try{RemoteUpdate.ApplyCached(pkg,from,d.CachedPackage,install);}catch(InvalidDataException){rejected=true;}
        Assert(rejected,"tampered custom cache");
        Assert(File.ReadAllBytes(oldFile).SequenceEqual(old),"tamper replaced program");
        bytes[40]^=1;File.WriteAllBytes(d.CachedPackage,bytes);
        RemoteUpdate.ApplyCached(pkg,from,d.CachedPackage,install);
        Assert(File.ReadAllBytes(oldFile).SequenceEqual(bytes),"custom cache did not update app");
        var mark=Path.Combine(d.locations.Folders[2],StoreMap.Marker(d.locations.Marks[2]));
        File.Move(mark,mark+".absent");
        var missing=Fixture(root,false);
        AssertHistory(missing,13);
        Refused(()=>missing.locations.Validate(2),"unavailable cache");
        Assert(!File.Exists(missing.storage.Default.Package),"cache fell back to C");
    }
    void CheckLongHistory(string folder){
        var d=Fixture(folder,true);
        string archive=Path.Combine(d.locations.Data,"archive");
        Directory.CreateDirectory(archive);
        for(int i=0;i<730;i++){
            string name=DataDay.AddDays(-i).ToString("yyyy-MM-dd")+".tsv";
            File.WriteAllText(Path.Combine(archive,name),"synthetic "+i);
        }
        string bulk=Path.Combine(d.Profile,"Exports","long.csv");
        File.WriteAllBytes(bulk,new byte[4194304]);
        var next=Targets(d.locations,Path.Combine(folder,"Moved"),7);
        var move=new StorageMove(d.storage,d.locations,next,MoveStart);
        bool late=false;
        move.Prepare(CancellationToken.None,bytes=>{
            if(late)return;
            late=true;d.rec.Log.Recover();
            d.rec.Log.Save(new Span(DataDay.AddSeconds(13),DataDay.AddSeconds(17),"during-copy"));
        });
        var duration=System.Diagnostics.Stopwatch.StartNew();
        move.Commit(MoveStart);duration.Stop();
        Assert(move.Finish()==0,"archive cleanup");
        var opened=Fixture(folder,false);AssertHistory(opened,17);
        Assert(Directory.GetFiles(Path.Combine(opened.locations.Data,"archive")).Length==730 &&
            new FileInfo(Path.Combine(opened.Profile,"Exports","long.csv")).Length==4194304,"archive incomplete");
        File.WriteAllText(Path.Combine(home,"storage-timing.txt"),move.Count+" files plus concurrent writes. Final switch "+duration.ElapsedMilliseconds+" ms");
    }
    void TestStorage(){
        Assert(qa && win==null && !browsing,"storage tests require a private, windowless fixture");
        string parent=Path.Combine(home,"StorageCheck");
        Assert(!Directory.Exists(parent),"do not reuse fixtures");
        Directory.CreateDirectory(parent);
        CheckEachLocation(parent);
        CheckRefusals(Path.Combine(parent,"Reject"));
        CheckStorageUI(Path.Combine(parent,"UI"));
        TestInteraction(Path.Combine(parent,"Guard"));
        CheckLongHistory(Path.Combine(parent,"Long"));
        CheckCustomCache(Path.Combine(parent,"Cache"));
        File.WriteAllText(Path.Combine(home,"storage-ok.txt"),
            "PASS 7 combinations, 2 migrations each, restart, rolling boundary, late writes, exports, preferences and recovery\n"+
            "PASS overlap, nonempty folder, private ACL, encrypted locator, offline drive, cancellation, tamper, file lock, rollback\n"+
            "PASS windowless preview and confirmation, viewer sync, backup search, signed custom-cache update and tamper refusal");
    }
    void InterruptStorage(){
        Assert(qa && win==null && !browsing,"QA only");
        string baseDir=Path.Combine(home,"StorageStop");
        Assert(!Directory.Exists(baseDir),"do not reuse interruption fixtures");
        for(int i=0;i<3;i++){
            string folder=Path.Combine(baseDir,i.ToString());
            var d=Fixture(folder,true);
            var names=Targets(d.locations,Path.Combine(folder,"Private"),7);
            Directory.CreateDirectory(names[0]);
            var move=new StorageMove(d.storage,d.locations,names,MoveStart);
            move.Prepare(CancellationToken.None,null);
            if(i==1)move.PublishCopies(MoveStart);
            if(i==2)move.Commit(MoveStart);
            Assert(File.Exists(d.storage.Transfer),"missing receipt");
            Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(d.storage.Transfer)).Contains("Private"),"receipt paths exposed");
            // No Finish/Rollback or other application shutdown handlers.
        }
        Environment.Exit(0);
    }
    void CheckInterruptedStorage(){
        for(int i=0;i<3;i++){
            string folder=Path.Combine(home,"StorageStop",i.ToString());
            var d=Fixture(folder,false);
            Assert(d.locations.Commits.Length==(i==2?1:0),"interrupted move counted incorrectly");
            AssertHistory(d,13);
            int leftover=StorageMove.RecoverTransfer(d.storage);
            Assert(leftover==0 && !File.Exists(d.storage.Transfer),"cleanup after interruption "+i+" failed");
            Assert(StorageMove.RecoverTransfer(d.storage)==0,"second restart repeated cleanup");
            var opened=Fixture(folder,false);AssertHistory(opened,13);
            Assert(opened.locations.Commits.Length==(i==2?1:0),"interrupted restart counted incorrectly");
            string newParent=Path.Combine(folder,"Private");
            Assert(!Directory.GetDirectories(newParent,".st-move-*").Any(),"staging folder survived restart");
            Assert(File.Exists(Path.Combine(d.storage.Default.Data,"nested","sample.txt"))==(i!=2),"wrong source retired");
            Assert(File.Exists(Path.Combine(newParent,"Data","nested","sample.txt"))==(i==2),"wrong destination retired");
            if(i!=2)Assert(Directory.Exists(Path.Combine(newParent,"Data")) && !Directory.EnumerateFileSystemEntries(Path.Combine(newParent,"Data")).Any(),"lost empty folder");
        }
    }
    void ReopenStorage(){
        Assert(qa && win==null,"QA only");
        var folder=Path.Combine(home,"StorageCheck","UI");
        var d=Fixture(folder,false);
        AssertHistory(d,19);
        Assert(d.locations.Commits.Length==1 && d.locations.Marks.All(s=>s!=""),"restart lost map");
        CheckInterruptedStorage();
        File.WriteAllText(Path.Combine(home,"storage-reopen.txt"),version+" restarted, 19s and all locations restored; 3 interruption points passed");
    }
}
}

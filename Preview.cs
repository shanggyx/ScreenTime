using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;

namespace ScreenTime {
public partial class Desk {
    List<Span> Example(DateTime a,DateTime b){
        var list=new List<Span>();
        string[] keys={"code","msedge","codex","weixin","daylog","explorer","typora"};
        if(range==Period.Live){
            int[] ends={11,21,24,32,45,53,60};int[] indices={1,0,-1,3,0,2,1};var p=a;
            for(int i=0;i<ends.Length;i++){
                var q=a.AddSeconds(ends[i]);
                if(indices[i]>=0)Journal.Add(list,new Span(p,q,keys[indices[i]]),a,b);
                p=q;
            }
            return list;
        }
        if((b-a).TotalDays>1461)a=b.AddDays(-1461);
        for(var d=a.Date;d<b;d=d.AddDays(1)){
            var random=new Random(d.DayOfYear);
            int[] minutes={0,0,0,0,0,0,0,8,23,47,55,42,11,26,49,56,44,31,12,33,47,29,13,0};
            for(int h=7;h<23;h++){
                int n=minutes[h]-(d==DateTime.Today?0:random.Next(0,Math.Min(22,minutes[h])));
                DateTime t=d.AddHours(h).AddMinutes(random.Next(0,Math.Max(1,57-n)));
                int j=0;
                while(n>0){
                    int k=j==0?new[]{1,3,0,0,2,1,0,0,1,0,2,3,1,0,4,2}[h-7]:random.Next(0,7);
                    int v=Math.Min(n,j==0?random.Next(17,36):random.Next(4,14));
                    Journal.Add(list,new Span(t,t.AddMinutes(v),keys[k]),a,b);
                    t=t.AddMinutes(v);n-=v;j++;
                }
            }
        }
        return list;
    }
    void Snapshot(string name,int w,int h,double scale=1,bool bottom=false){
        Refresh();
        frame.Measure(new Size(w,h));frame.Arrange(new Rect(0,0,w,h));frame.UpdateLayout();
        if(bottom){scroller.ScrollToEnd();frame.UpdateLayout();}
        CheckFrameLayout();
        var bitmap=new RenderTargetBitmap((int)Math.Round(w*scale),(int)Math.Round(h*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(frame);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var file=File.Create(Path.Combine(home,name+".png")))png.Save(file);
    }
    static void Assert(bool ok,string msg){if(!ok)throw new Exception(msg);}
    void Test(string[] args){
        if(args.Contains("--icon-tests")){TestIcons(args.Contains("--require-icon-pair"));return;}
        if(args.Contains("--reopen-icons")){ReopenIcons();return;}
        if(args.Contains("--storage-interrupt")){InterruptStorage();return;}
        if(args.Contains("--storage-reopen")){ReopenStorage();return;}
        if(args.Contains("--storage-tests")){TestStorage();return;}
        if(args.Contains("--verify-manifest")){TestRemoteInput();return;}
        if(args.Contains("--verify-release")){
            var doc=RemoteUpdate.Check();
            Assert(doc.version==version && doc.Entry().version==version,"remote latest version");
            RemoteUpdate.VerifyPayload(doc,File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"app.st")));
            if(args.Contains("--custom-storage")){
                Assert(locations.Marks.All(m=>m!="") && locations.Commits.Length==1 && !File.Exists(storage.Default.Package),
                    "lost migration or used legacy cache");
                RemoteUpdate.VerifyPayload(doc,File.ReadAllBytes(CachedPackage));
            }
            File.WriteAllText(Path.Combine(home,"live-release.txt"),doc.version+" "+doc.sha256);return;
        }
        if(args.Contains("--seed")){
            bool customStorage=args.Contains("--custom-storage");
            if(customStorage)Assert(qa && win==null && locations.Commits.Length==0 &&
                !Directory.EnumerateFileSystemEntries(locations.Data).Any() &&
                !Directory.EnumerateFileSystemEntries(locations.Backups).Any() && !File.Exists(Config) &&
                !File.Exists(SchedulePath) && !Directory.Exists(Path.Combine(home,"Exports")) &&
                !Directory.Exists(locations.Folders[2]),"expected empty custom fixture");
            rec.IdleSeconds=180;rec.Paused=true;SaveConfig();
            rec.Log.Save(new Span(new DateTime(2026,1,1,1,0,0),new DateTime(2026,1,1,1,10,0),"test"));
            if(customStorage){
                var target=new[]{"HistoryStore","RecoveryStore","UpdateStore"}.Select(n=>Path.Combine(home,n)).ToArray();
                var job=new StorageMove(storage,locations,target,DateTime.UtcNow);
                job.Prepare(System.Threading.CancellationToken.None,null);job.Commit();
                Assert(job.Finish()==0 && !File.Exists(storage.Default.Package),"test setup migration");
            }
            File.WriteAllText(Path.Combine(home,"seed.txt"),version);return;
        }
        if(args.Contains("--restarted")){
            Assert(rec.Paused&&rec.IdleSeconds==180,"preferences lost");
            Assert(rec.Log.Read(new DateTime(2026,1,1),new DateTime(2026,1,2),null).Sum(s=>s.Seconds)==600,"history lost");
            File.WriteAllText(Path.Combine(home,"upgrade-ok.txt"),version);return;
        }
        if(args.Contains("--cut")){
            DateTime start=DateTime.Now.Date.AddHours(6);
            var sim=new Recorder(rec.Log);
            for(int i=0;i<=5;i++){
                if(i>0)System.Threading.Thread.Sleep(1000);
                sim.Sample(start.AddSeconds(i),"simulated",0,false);
            }
            System.Threading.Thread.Sleep(350);
            Environment.Exit(0); // no Stop or Flush
        }
        if(args.Contains("--recover")){
            var all=rec.Log.Read(DateTime.Today,DateTime.Today.AddDays(1),null);
            Assert(all.Count==1 && all[0].Seconds==5,"checkpoint recovery");
            rec.Log.Recover();
            Assert(rec.Log.Read(DateTime.Today,DateTime.Today.AddDays(1),null).Sum(s=>s.Seconds)==5,"duplicate recovery");
            File.WriteAllText(Path.Combine(home,"recovered.txt"),"5.35 s abrupt exit, recovered 5 s without duplication");
            return;
        }
        var probe=new Journal(Path.Combine(home,"torn-"+Guid.NewGuid().ToString("N")));
        DateTime baseTime=new DateTime(2026,1,1);
        probe.Checkpoint(new Span(baseTime,baseTime.AddSeconds(1),"test"));
        probe.Checkpoint(new Span(baseTime,baseTime.AddSeconds(2),"test"));
        File.WriteAllBytes(Path.Combine(probe.Backup,"pending-1.bin"),new byte[]{1,2});
        probe.Recover();
        Assert(probe.Read(baseTime,baseTime.AddDays(1),null).Single().Seconds==1,"torn checkpoint");
        File.WriteAllText(Path.Combine(probe.Dir,"2026-01-01.tsv"),"partial");
        Assert(probe.Read(baseTime,baseTime.AddDays(1),null).Single().Seconds==1,"mirror fallback");
        string tmp=Path.Combine(home,Guid.NewGuid().ToString("N"));
        var log=new Journal(tmp);
        var r=new Recorder(log){IdleSeconds=60};
        DateTime a=new DateTime(2026,12,31,23,59,57);
        for(int i=0;i<=65;i++)r.Sample(a.AddSeconds(i),i<6?"a":"b",i,false);
        r.Sample(a.AddSeconds(66),"a",0,false);
        r.Sample(a.AddSeconds(67),"b",0,true);
        r.Sample(a.AddSeconds(68),"a",0,false);
        r.Sample(a.AddHours(2),"a",0,false);
        r.Paused=true;r.Sample(a.AddHours(2).AddSeconds(1),"a",0,false);
        r.Sample(a.AddHours(2).AddSeconds(2),"a",0,false);
        var samples=log.Read(a,a.AddDays(1),null);
        Assert(samples.Count==4 && samples.Sum(s=>s.Seconds)==62,"idle/lock/pause/resume");
        Assert(log.Read(a,a.Date.AddDays(1),null).Single().Seconds==3,"day rollover");
        Assert(log.Read(a.AddSeconds(2),a.AddSeconds(7),null).Sum(s=>s.Seconds)==5,"clipping");
        Assert(Journal.Buckets(samples,new List<DateTime>{a,a.AddSeconds(3),a.AddSeconds(61),a.AddDays(1)}).SequenceEqual(new double[]{3,57,2}),"buckets");
        File.AppendAllText(Path.Combine(tmp,"2026-12-31.tsv"),"bad\trow\n");
        Assert(log.Read(a,a.AddDays(1),null).Count==4,"malformed");
        Journal.Export(Path.Combine(tmp,"test.csv"),samples);
        Assert(File.ReadAllLines(Path.Combine(tmp,"test.csv")).Length==5,"csv");
        rec.Paused=false;rec.IdleSeconds=300;rec.Current="test";
        using(var fg=new Foreground(new Recorder(log))){fg.Tick();}
        PeriodTests();
        TestToolbar();
        range=Period.Day;follow=true;demo=false;
        Snapshot("empty",1152,810);
        demo=true;Snapshot("overview",1152,810);
        Snapshot("overview-minimum",870,570);
        SetMaximized(true);Snapshot("overview-125",1536,824,1.25);SetMaximized(false);
        Snapshot("compact",865,610);
        clockOverride=new DateTime(2026,12,29,19,38,55);
        range=Period.Live;Snapshot("live",1152,810);
        clockOverride=new DateTime(2027,1,1,0,0,22);
        Snapshot("live-midnight",870,670);
        clockOverride=new DateTime(2026,12,29,14,38,55);
        range=Period.Hour;Snapshot("hour",1152,810);Snapshot("hour-small",870,670);
        range=Period.Week;Snapshot("week",1152,810);
        range=Period.Month;Snapshot("month",1152,810);
        range=Period.Year;Snapshot("year",1152,810);
        range=Period.Custom;custom=new TimeWindow(Period.Custom,new DateTime(2026,12,31,10,30,25),new DateTime(2027,1,1,19,15,30));
        Snapshot("custom",870,670);Snapshot("custom-wide",1152,810);
        range=Period.Day;page=1;Snapshot("apps",1152,810);
        page=2;Snapshot("timeline",1152,810);
        page=3;demo=false;simulatedStartup=true;TestSettings();
        simulatedStartup=false;Snapshot("settings-off",870,670);
        clockOverride=null;
        File.WriteAllText(Path.Combine(home,"tests-ok.txt"),version);
    }
}
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ScreenTime {
public partial class Desk {
    static bool Identical(BitmapSource a,BitmapSource b){
        return a!=null && b!=null && IconArchive.Pixels(a).SequenceEqual(IconArchive.Pixels(b));
    }
    static IEnumerable<BitmapSource> ShownImages(DependencyObject node){
        var img=node as Image;
        if(img!=null && img.Source is BitmapSource)yield return (BitmapSource)img.Source;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            foreach(var src in ShownImages(VisualTreeHelper.GetChild(node,i)))yield return src;
    }
    static void CheckPictures(DependencyObject node,Dictionary<string,BitmapSource> expected,string stage){
        var shown=ShownImages(node).ToList();
        foreach(var entry in expected)Assert(shown.Any(src=>Identical(src,entry.Value)),stage+": missing original "+entry.Key);
    }
    static void WaitPictures(Desk d,string[] keys){
        var loop=new DispatcherFrame();
        var timeout=System.Diagnostics.Stopwatch.StartNew();
        var t=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(30)};
        t.Tick+=delegate{if(keys.All(key=>!d.pictures.Slot(key).Loading) || timeout.ElapsedMilliseconds>22000)loop.Continue=false;};
        t.Start();try{Dispatcher.PushFrame(loop);}finally{t.Stop();}
        Assert(keys.All(k=>d.pictures.Slot(k).Source!=null),"asynchronous icon loading");
    }
    void TestIcons(bool requirePair){
        Assert(qa&&win==null,"icon tests require an isolated folder");
        string parent=Path.Combine(home,"IconCheck");
        Assert(!Directory.Exists(parent),"fresh icon fixture required");
        var d=Fixture(parent,false);
        var report=new List<string>();
        var source=new Dictionary<string,BitmapSource>();
        foreach(string key in new[]{"weixin","clash-verge","screentime"}){
            var live=IconResolver.Running(key);
            var install=IconResolver.Installed(key,Name(key));
            report.Add(key+" running="+(live!=null)+" installed="+(install!=null));
            var picture=live??install;
            if(picture!=null)source.Add(key,picture);
            else Assert(!requirePair && key!="screentime","missing icon resource for "+key);
        }
        if(requirePair){
            Assert(!Identical(source["weixin"],source["clash-verge"]),"two applications returned the same generic icon");
            var packages=System.Diagnostics.Process.GetProcessesByName("ChatGPT");
            try{report.Add("Packaged app icon="+packages.Any(p=>IconResolver.Packaged(p.Id)!=null));}
            finally{foreach(var app in packages)app.Dispose();}
        }
        Assert(IconResolver.Extract(@"\\not-local\never\app.exe")==null && IconResolver.Extract("not-a-file")==null,"remote or relative icon source");
        var first=new DateTime(2026,12,29,15,0,0);
        int n=0;
        foreach(var pair in source){
            d.rec.Log.Save(new Span(first.AddMinutes(n),first.AddMinutes(n+1),pair.Key));n++;
        }
        d.pictures=new ApplicationIcons(Dispatcher.CurrentDispatcher,true,true);
        d.pictures.Resume(d.locations);
        d.RememberIcon("screentime",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ScreenTime.exe"),IntPtr.Zero,1);
        d.clockOverride=first.AddHours(1);d.range=Period.Day;d.follow=true;
        d.Navigate(2);
        WaitPictures(d,source.Keys.ToArray());
        foreach(var entry in source){
            Assert(Identical(entry.Value,IconArchive.Load(d.locations,entry.Key)),"persisted pixels "+entry.Key);
            Assert(Identical(entry.Value,d.pictures.Slot(entry.Key).Source as BitmapSource),"displayed pixels "+entry.Key);
        }
        foreach(var view in new[]{0,1,2}){
            d.Navigate(view);
            d.Snapshot("icons-"+view,1152,810);
            CheckPictures(d.frame,source,"view "+view);
        }
        d.OpenSearch();d.searchField.Text="2026-12-29";
        d.Snapshot("icons-search",1152,810);
        CheckPictures(d.panelItems,source,"search");d.HidePanel();
        var primary=source["screentime"];
        string dir=Path.Combine(d.locations.Data,IconArchive.DirectoryName);
        int before=Directory.GetFiles(dir,"*.img").Length;
        IconArchive.Save(d.locations,"alias",primary);
        Assert(Directory.GetFiles(dir,"*.img").Length==before && Identical(primary,IconArchive.Load(d.locations,"alias")),"deduplicated bitmap");
        foreach(string entry in Directory.GetFiles(dir)){
            var raw=File.ReadAllBytes(entry);
            var text=Encoding.UTF8.GetString(raw)+Encoding.Unicode.GetString(raw)+Path.GetFileName(entry);
            Assert(!text.Contains("weixin") && !text.Contains("clash-verge") && !text.Contains(AppDomain.CurrentDomain.BaseDirectory),"cleartext icon cache");
        }
        var damaged=Path.Combine(dir,RemoteUpdate.Digest(IconArchive.Pixels(primary))+".img");
        var bytes=File.ReadAllBytes(damaged);bytes[bytes.Length/2]^=1;File.WriteAllBytes(damaged,bytes);
        Assert(IconArchive.Load(d.locations,"alias")==null,"modified cache accepted");
        IconArchive.Save(d.locations,"screentime",primary);
        Assert(Identical(primary,IconArchive.Load(d.locations,"alias")),"damaged cache not repaired");
        var moved=Targets(d.locations,Path.Combine(parent,"Relocated"),1);
        d.pictures.Suspend();
        var job=new StorageMove(d.storage,d.locations,moved,MoveStart);
        job.Prepare(System.Threading.CancellationToken.None,null);job.Commit();
        Assert(job.Finish()==0 && !Directory.Exists(dir),"icon folder relocation");
        d.LoadStorage();
        foreach(var entry in source)Assert(Identical(entry.Value,IconArchive.Load(d.locations,entry.Key)),"moved icon "+entry.Key);
        File.WriteAllLines(Path.Combine(parent,"signatures.txt"),source.Select(p=>p.Key+" "+RemoteUpdate.Digest(IconArchive.Pixels(p.Value))));
        // This preview uses only the fixed, synthetic demo list, never the user's journal.
        d.pictures=new ApplicationIcons(Dispatcher.CurrentDispatcher,false,false);
        foreach(string key in new[]{"code","msedge","codex","weixin","daylog","explorer","typora"}){
            var icon=IconResolver.Running(key)??IconResolver.Installed(key,Name(key));
            if(icon!=null)d.pictures.Slot(key).Show(icon);
            report.Add("example "+key+" original="+(icon!=null));
        }
        Assert(!Identical(d.pictures.Slot("codex").Source as BitmapSource,d.pictures.Slot("explorer").Source as BitmapSource),
            "launcher icon used for another application");
        d.demo=true;d.clockOverride=new DateTime(2026,12,29,14,38,55);d.Navigate(0);
        d.Snapshot("icons-example",1152,960);d.Snapshot("icons-small",870,570);
        d.Snapshot("share-125",1536,824,1.25,true);
        d.Snapshot("share-small",870,570,1,true);
        report.Add("PASS rendered original pixels on overview, apps, timeline and search; cache integrity, deduplication, migration");
        File.WriteAllLines(Path.Combine(home,"icons-ok.txt"),report);
    }
    void ReopenIcons(){
        Assert(qa && win==null,"QA only");
        var root=Path.Combine(home,"IconCheck");
        var d=Fixture(root,false);
        var expected=new Dictionary<string,BitmapSource>();
        foreach(string line in File.ReadAllLines(Path.Combine(root,"signatures.txt"))){
            var fields=line.Split(' ');
            var bitmap=IconArchive.Load(d.locations,fields[0]);
            Assert(bitmap!=null && RemoteUpdate.Digest(IconArchive.Pixels(bitmap))==fields[1],"offline icon lookup after restart");
            expected.Add(fields[0],bitmap);
        }
        var viewer=new Desk{qa=true,browsing=true,home=d.home,version=version};
        viewer.Init();viewer.pictures=new ApplicationIcons(Dispatcher.CurrentDispatcher,true,false);
        viewer.pictures.Resume(viewer.locations);
        viewer.clockOverride=new DateTime(2026,12,29,16,0,0);viewer.Navigate(2);
        WaitPictures(viewer,expected.Keys.ToArray());
        viewer.Snapshot("icons-viewer",1152,810);
        CheckPictures(viewer.frame,expected,"independent viewer");
        File.WriteAllText(Path.Combine(home,"icons-reopen.txt"),"PASS account-protected offline icon cache after restart and read-only viewer");
    }
}
}

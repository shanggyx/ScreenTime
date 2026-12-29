using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ScreenTime {
// Store frozen pixel buffers, not executable paths, window contents or source
// file metadata. Identical icons share one content-addressed, DPAPI-protected blob.
internal static class IconArchive {
    internal const string DirectoryName="AppIcons.v1";
    static readonly byte[] Context=Encoding.UTF8.GetBytes("ScreenTime.AppIcons.1");
    static string Folder(StoreMap map,bool create){
        map.Require(0);
        string dir=Path.Combine(map.Data,DirectoryName);
        if(!Directory.Exists(dir)){
            if(!create || !Directory.Exists(map.Data))return null;
            Directory.CreateDirectory(dir,LocalFolders.UserOnly());
        }
        LocalFolders.Plain(dir);
        LocalFolders.CheckPrivate(dir,map.Marks[0]!="");
        return dir;
    }
    static string Index(string dir,string key){
        return Path.Combine(dir,RemoteUpdate.Digest(Encoding.UTF8.GetBytes(key.ToLowerInvariant()))+".ref");
    }
    internal static byte[] Pixels(BitmapSource src){
        if(src.Format!=PixelFormats.Pbgra32 || src.PixelWidth>128 || src.PixelHeight>128)throw new InvalidDataException();
        int stride=src.PixelWidth*4;
        var bytes=new byte[stride*src.PixelHeight+2];
        bytes[0]=(byte)src.PixelWidth;bytes[1]=(byte)src.PixelHeight;
        src.CopyPixels(bytes,stride,2);
        return bytes;
    }
    static void Put(string path,byte[] bytes){
        bool exists=LocalFolders.Exists(path);
        if(exists)LocalFolders.Plain(path);
        var encrypted=ProtectedData.Protect(bytes,Context,DataProtectionScope.CurrentUser);
        StorageCatalog.AtomicWrite(path,encrypted,exists);
    }
    static byte[] Read(string path){
        if(!File.Exists(path))return null;
        LocalFolders.Plain(path);
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
        using(var r=new BinaryReader(f)){
            if(f.Length<8||f.Length>131072)return null;
            return ProtectedData.Unprotect(r.ReadBytes((int)f.Length),Context,DataProtectionScope.CurrentUser);
        }
    }
    static bool Equal(string file,byte[] bytes){
        try{var current=Read(file);return current!=null && current.SequenceEqual(bytes);}
        catch{return false;}
    }
    internal static void Save(StoreMap map,string key,BitmapSource src){
        string dir=Folder(map,true);if(dir==null)return;
        byte[] bytes=Pixels(src);
        string digest=RemoteUpdate.Digest(bytes);
        string blob=Path.Combine(dir,digest+".img");
        if(!Equal(blob,bytes))Put(blob,bytes);
        string reference=Index(dir,key);
        var id=Encoding.ASCII.GetBytes(digest);
        if(!Equal(reference,id))Put(reference,id);
    }
    internal static BitmapSource Load(StoreMap map,string key){
        try{
            string directory=Folder(map,false);if(directory==null)return null;
            foreach(string name in IconResolver.Alternatives(key)){
                byte[] id=Read(Index(directory,name));
                if(id==null || id.Length!=64)continue;
                var digest=Encoding.ASCII.GetString(id);
                if(!digest.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f'))continue;
                var bytes=Read(Path.Combine(directory,digest+".img"));
                if(bytes==null || bytes.Length<6 || RemoteUpdate.Digest(bytes)!=digest)continue;
                int w=bytes[0],h=bytes[1];
                if(w<1 || h<1 || w>128 || h>128 || bytes.Length!=w*h*4+2)continue;
                var source=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,bytes.Skip(2).ToArray(),w*4);
                source.Freeze();return source;
            }
        }catch{}
        return null;
    }
}
internal sealed class ApplicationPicture:INotifyPropertyChanged {
    public ImageSource Source {get;private set;}
    internal uint ProcessId;
    internal bool Loading,Remembered;
    internal DateTime Retry;
    public event PropertyChangedEventHandler PropertyChanged;
    internal void Show(BitmapSource src){
        Source=src;
        var handler=PropertyChanged;
        if(handler!=null)handler(this,new PropertyChangedEventArgs("Source"));
    }
}
internal sealed class ApplicationIcons {
    readonly Dispatcher ui;
    readonly bool enabled,writable;
    readonly Dictionary<string,ApplicationPicture> pictures=new Dictionary<string,ApplicationPicture>(StringComparer.OrdinalIgnoreCase);
    readonly SemaphoreSlim workers=new SemaphoreSlim(2);
    readonly object gate=new object();
    readonly Dictionary<string,BitmapSource> backlog=new Dictionary<string,BitmapSource>();
    StoreMap current;
    bool paused;
    internal ApplicationIcons(Dispatcher dispatcher,bool active,bool mayWrite){
        ui=dispatcher;enabled=active;writable=mayWrite;
    }
    internal void Suspend(){
        lock(gate)paused=true;
    }
    internal void Resume(StoreMap map){
        lock(gate){
            current=map;paused=false;
            if(backlog.Count>0 && map!=null){
                var waiting=backlog.ToArray();backlog.Clear();
                Task.Run(()=>{foreach(var pair in waiting)Save(pair.Key,pair.Value);});
            }
        }
    }
    void Save(string key,BitmapSource image){
        if(!writable || image==null)return;
        lock(gate){
            if(paused){backlog[key]=image;return;}
            if(current==null)return;
            try{IconArchive.Save(current,key,image);}catch{}
        }
    }
    internal ApplicationPicture Slot(string key){
        ApplicationPicture picture;
        if(!pictures.TryGetValue(key,out picture)){picture=new ApplicationPicture();pictures[key]=picture;}
        return picture;
    }
    // Invoked by both the live sampler (including while hidden) and the view.
    // Bounded background work keeps the journal timer independent of shell I/O.
    internal ApplicationPicture Request(string key,string title,bool demo,string path=null,IntPtr window=default(IntPtr),uint pid=0){
        var slot=Slot(key);
        if(!enabled || !IconResolver.KeyAllowed(key))return slot;
        bool live=path!=null;
        if(slot.Loading)return slot;
        bool changed=live && pid!=slot.ProcessId;
        if(!changed && !demo && writable && slot.Source!=null && !slot.Remembered){
            slot.Remembered=true;
            var picture=(BitmapSource)slot.Source;
            Task.Run(()=>Save(key,picture));
        }
        if(!changed && (slot.Source!=null || slot.Retry>DateTime.UtcNow))return slot;
        if(live)slot.ProcessId=pid;
        slot.Loading=true;
        StoreMap location=current;
        Task.Run(async delegate{
            await workers.WaitAsync().ConfigureAwait(false);
            BitmapSource found=null;bool cached=false;
            try{
                if(live)found=IconResolver.Extract(path)??IconResolver.Packaged((int)pid)??IconResolver.ClassIcon(window,pid);
                if(found==null && location!=null){found=IconArchive.Load(location,key);cached=found!=null;}
                if(found==null)found=IconResolver.Running(key)??IconResolver.Installed(key,title);
                if(found!=null && !cached && !demo)Save(key,found);
            }catch{}
            finally{workers.Release();}
            if(ui.HasShutdownStarted)return;
            try{
                await ui.InvokeAsync(()=>{
                    slot.Loading=false;slot.Retry=DateTime.UtcNow.AddMinutes(2);
                    if(found!=null){slot.Remembered=cached || !demo;slot.Show(found);}
                },DispatcherPriority.Background).Task.ConfigureAwait(false);
            }catch(OperationCanceledException){}catch(InvalidOperationException){}
        });
        return slot;
    }
}
public partial class Desk {
    ApplicationIcons pictures;
    static ImageSource missingApp;
    static ImageSource MissingApplication(){
        if(missingApp==null){
            var group=new DrawingGroup();
            using(var dc=group.Open()){
                dc.DrawRoundedRectangle(C("#EEF0F2"),null,new Rect(0,0,28,28),7,7);
                var pen=new Pen(C("#7F8790"),1.5);
                dc.DrawRoundedRectangle(null,pen,new Rect(6,7,16,14),2,2);
                dc.DrawLine(pen,new Point(6,11.5),new Point(22,11.5));
            }
            missingApp=new DrawingImage(group);missingApp.Freeze();
        }
        return missingApp;
    }
    void RememberIcon(string key,string file,IntPtr window,uint pid){
        pictures.Request(key,Name(key),false,file,window,pid);
    }
    Image Badge(string key,int size=25){
        var slot=pictures.Request(key,Name(key),demo);
        var image=new Image{Width=size,Height=size,HorizontalAlignment=HorizontalAlignment.Left,
            VerticalAlignment=VerticalAlignment.Center,Stretch=Stretch.Uniform,SnapsToDevicePixels=true};
        System.Windows.Automation.AutomationProperties.SetName(image,Name(key)+" 图标");
        image.SetBinding(Image.SourceProperty,new Binding("Source"){Source=slot,Mode=BindingMode.OneWay,
            TargetNullValue=MissingApplication(),FallbackValue=MissingApplication()});
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        return image;
    }
}
}

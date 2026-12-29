using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ScreenTime {
// No window titles, application arguments, screenshots or web lookups.
// Paths are short-lived hints for finding an icon resource on this computer.
internal static class IconResolver {
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHDefExtractIconW(string file,int index,uint flags,out IntPtr large,IntPtr small,uint size);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")]static extern IntPtr CopyIcon(IntPtr icon);
    [DllImport("user32.dll",ExactSpelling=true)]static extern IntPtr GetClassLongPtrW(IntPtr hwnd,int index);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint id);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint access,bool inherit,int id);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process,uint flags,StringBuilder buffer,ref int size);

    internal static bool KeyAllowed(string key){
        return !String.IsNullOrWhiteSpace(key) && key.Length<256 && key!="." && key!=".." &&
            key.IndexOfAny(Path.GetInvalidFileNameChars())<0;
    }
    static bool Local(string path){
        try{
            if(String.IsNullOrWhiteSpace(path) || path.Length<4 || path[1]!=':' || path[2]!='\\' ||
                !Char.IsLetter(path[0]) || path.IndexOf(':',2)>=0)return false;
            DriveType drive=new DriveInfo(path.Substring(0,3)).DriveType;
            return drive==DriveType.Fixed || drive==DriveType.Removable || drive==DriveType.Ram;
        }catch{return false;}
    }
    static BitmapSource Freeze(IntPtr icon){
        if(icon==IntPtr.Zero)return null;
        var raw=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
        return FreezePixels(raw);
    }
    static BitmapSource FreezePixels(BitmapSource raw){
        var image=new FormatConvertedBitmap(raw,PixelFormats.Pbgra32,null,0);
        int w=image.PixelWidth,h=image.PixelHeight;
        if(w<=0||w>128||h<=0||h>128)return null;
        var pixels=new byte[w*h*4];image.CopyPixels(pixels,w*4,0);
        bool visible=false;
        for(int i=3;i<pixels.Length;i+=4)if(pixels[i]!=0){visible=true;break;}
        if(!visible)return null;
        var src=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);
        src.Freeze();return src;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetPackagesByPackageFamily(string family,ref uint count,IntPtr names,ref uint length,IntPtr buffer);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetPackagePathByFullName(string name,ref uint size,StringBuilder path);
    // A saved shortcut can still name a retired WindowsApps version. Resolve
    // the same package family for this user and keep its relative resource path.
    static string CurrentResource(string path){
        const string root=@"\WindowsApps\";
        int pivot=path.IndexOf(root,StringComparison.OrdinalIgnoreCase);
        if(pivot<0)return path;
        string rest=path.Substring(pivot+root.Length);
        int slash=rest.IndexOf('\\');
        if(slash<1)return path;
        string package=rest.Substring(0,slash),tail=rest.Substring(slash+1);
        if(Path.IsPathRooted(tail)||tail.Contains("..") || tail.Contains(":"))return path;
        string[] fields=package.Split('_');Version parsed;
        if(fields.Length!=5 || !Version.TryParse(fields[1],out parsed))return path;
        string family=fields[0]+"_"+fields[4];
        uint count=0,size=0;
        if(GetPackagesByPackageFamily(family,ref count,IntPtr.Zero,ref size,IntPtr.Zero)!=122 ||
            count==0 || count>1024 || size==0 || size>1048576)return path;
        var names=Marshal.AllocHGlobal((int)count*IntPtr.Size);
        var buffer=Marshal.AllocHGlobal(2*(int)size);
        try{
            if(GetPackagesByPackageFamily(family,ref count,names,ref size,buffer)!=0)return path;
            for(int i=0;i<count;i++){
                var id=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,i*IntPtr.Size));
                uint chars=4096;
                var folder=new StringBuilder((int)chars);
                if(GetPackagePathByFullName(id,ref chars,folder)!=0)continue;
                var candidate=Path.Combine(folder.ToString(),tail);
                if(Local(candidate) && File.Exists(candidate))return candidate;
            }
        }finally{Marshal.FreeHGlobal(buffer);Marshal.FreeHGlobal(names);}
        return path;
    }
    internal static BitmapSource Extract(string path,int index=0){
        if(!Local(path))return null;
        IntPtr icon=IntPtr.Zero;
        try{
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext!=".exe" && ext!=".ico" && ext!=".dll" && ext!=".icl")return null;
            if(!File.Exists(path))path=CurrentResource(path);
            if(!File.Exists(path))return null;
            LocalFolders.Plain(path);
            if(SHDefExtractIconW(path,index,0,out icon,IntPtr.Zero,48)!=0 || icon==IntPtr.Zero)return null;
            return Freeze(icon);
        }catch{return null;}
        finally{if(icon!=IntPtr.Zero)DestroyIcon(icon);}
    }
    // Read the application class icon only. Never message the foreground
    // window or collect per-document icons (for example, website favicons).
    internal static BitmapSource ClassIcon(IntPtr window,uint owner){
        if(window==IntPtr.Zero || owner==0)return null;
        IntPtr owned=IntPtr.Zero;
        try{
            uint id;GetWindowThreadProcessId(window,out id);if(id!=owner)return null;
            var icon=GetClassLongPtrW(window,-14);
            if(icon==IntPtr.Zero)icon=GetClassLongPtrW(window,-34);
            if(icon==IntPtr.Zero)return null;
            owned=CopyIcon(icon);
            return Freeze(owned);
        }catch{return null;}
        finally{if(owned!=IntPtr.Zero)DestroyIcon(owned);}
    }
    internal static string[] Alternatives(string key){
        switch(key){
            case "weixin":return new[]{"weixin","wechat"};
            case "wechat":return new[]{"wechat","weixin"};
            case "clash-verge":return new[]{"clash-verge","clash-verge-rev"};
            case "clash-verge-rev":return new[]{"clash-verge-rev","clash-verge"};
            default:return new[]{key};
        }
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetApplicationUserModelId(IntPtr process,ref uint count,StringBuilder id);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,out IAppImage image);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr bitmap);
    [StructLayout(LayoutKind.Sequential)]struct IconSize{internal int width,height;}
    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    interface IAppImage {
        [PreserveSig]int GetImage(IconSize size,uint flags,out IntPtr bitmap);
    }
    // Ask the installed AppsFolder item for its icon only, never a thumbnail.
    internal static BitmapSource Packaged(int pid){
        if(pid<=0)return null;
        IntPtr handle=OpenProcess(0x1000,false,pid);
        if(handle==IntPtr.Zero)return null;
        IAppImage factory=null;IntPtr bitmap=IntPtr.Zero;
        try{
            uint size=512;var app=new StringBuilder((int)size);
            if(GetApplicationUserModelId(handle,ref size,app)!=0)return null;
            string id=app.ToString();
            if(!id.Contains("!") || id.IndexOfAny(new[]{'\\','/',':'})>=0)return null;
            Guid iid=typeof(IAppImage).GUID;
            if(SHCreateItemFromParsingName(@"shell:AppsFolder\"+id,IntPtr.Zero,ref iid,out factory)!=0 || factory==null)return null;
            if(factory.GetImage(new IconSize{width=48,height=48},4,out bitmap)!=0 || bitmap==IntPtr.Zero)return null;
            return FreezePixels(Imaging.CreateBitmapSourceFromHBitmap(bitmap,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions()));
        }catch{return null;}
        finally{
            if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
            CloseHandle(handle);
            if(factory!=null)Marshal.ReleaseComObject(factory);
        }
    }
    static string ProcessPath(int id){
        var handle=OpenProcess(0x1000,false,id);
        if(handle==IntPtr.Zero)return null;
        try{
            int count=4096;var text=new StringBuilder(count);
            return QueryFullProcessImageName(handle,0,text,ref count)?text.ToString():null;
        }finally{CloseHandle(handle);}
    }
    internal static BitmapSource Running(string key){
        if(!KeyAllowed(key))return null;
        try{
            foreach(string name in Alternatives(key)){
                var running=Process.GetProcessesByName(name);
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try{
                    foreach(var p in running){
                        try{
                            string path=ProcessPath(p.Id);
                            if(!Local(path) || !seen.Add(path) ||
                                !name.Equals(Path.GetFileNameWithoutExtension(path),StringComparison.OrdinalIgnoreCase))continue;
                            var icon=Extract(path)??Packaged(p.Id);
                            if(icon!=null)return icon;
                        }catch{}
                    }
                }finally{foreach(var p in running)p.Dispose();}
            }
        }catch{}
        return null;
    }
    static string Match(string name){
        return String.Concat((name??"").Where(Char.IsLetterOrDigit)).ToLowerInvariant();
    }
    static bool Launcher(string path,string key){
        var file=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return file!=key && new[]{"explorer","rundll32","cmd","powershell","pwsh","msiexec","update","schtasks","wscript","cscript"}.Contains(file);
    }
    static BitmapSource FromValue(string value,string key,bool titleMatches){
        if(String.IsNullOrWhiteSpace(value))return null;
        string path=Environment.ExpandEnvironmentVariables(value.Trim());int index=0;
        int comma=path.LastIndexOf(',');
        if(comma>0 && Int32.TryParse(path.Substring(comma+1),out index))path=path.Substring(0,comma);
        path=path.Trim().Trim('"');
        if(!Local(path) || Launcher(path,key) || !titleMatches && Match(Path.GetFileNameWithoutExtension(path))!=Match(key))return null;
        return Extract(path,index);
    }
    static BitmapSource Registered(string key,string title){
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine}){
            foreach(string prefix in new[]{@"SOFTWARE\",@"SOFTWARE\WOW6432Node\"}){
                try{
                    string baseKey=prefix+@"Microsoft\Windows\CurrentVersion\";
                    using(var app=hive.OpenSubKey(baseKey+@"App Paths\"+key+".exe")){
                        if(app!=null){
                            var found=FromValue(app.GetValue("") as string,key,true);
                            if(found!=null)return found;
                        }
                    }
                    using(var root=hive.OpenSubKey(baseKey+"Uninstall")){
                        if(root==null)continue;
                        foreach(string id in root.GetSubKeyNames()){
                            try{
                                using(var software=root.OpenSubKey(id)){
                                    if(software==null)continue;
                                    var label=Match(software.GetValue("DisplayName") as string);
                                    bool matched=label==Match(title) || label==Match(key);
                                    var img=FromValue(software.GetValue("DisplayIcon") as string,key,matched);
                                    if(img!=null)return img;
                                    if(!matched)continue;
                                    var parent=(software.GetValue("InstallLocation") as string??"").Trim().Trim('"');
                                    if(Local(parent)){
                                        img=Extract(Path.Combine(parent,key+".exe"));
                                        if(img!=null)return img;
                                    }
                                }
                            }catch{}
                        }
                    }
                }catch{}
            }
        }
        return null;
    }
    [ComImport,Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink{}
    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("000214F9-0000-0000-C000-000000000046")]
    interface ILink {
        [PreserveSig]int GetPath([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int length,IntPtr info,uint flags);
        void GetIDList();void SetIDList();void GetDescription();void SetDescription();
        void GetWorkingDirectory();void SetWorkingDirectory();void GetArguments();void SetArguments();
        void GetHotkey();void SetHotkey();void GetShowCmd();void SetShowCmd();
        [PreserveSig]int GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder file,int length,out int index);
    }
    // Read a matching shortcut's raw path. Do not invoke Resolve, activate
    // the link, search a drive or touch network targets.
    static BitmapSource LinkIcon(string shortcut,string key){
        object link=null;
        try{
            LocalFolders.Plain(shortcut);
            link=new ShellLink();
            ((IPersistFile)link).Load(shortcut,0);
            var raw=new StringBuilder(2048);int index;
            if(((ILink)link).GetIconLocation(raw,raw.Capacity,out index)==0){
                var src=Extract(Environment.ExpandEnvironmentVariables(raw.ToString()),index);
                if(src!=null)return src;
            }
            raw.Length=0;
            if(((ILink)link).GetPath(raw,raw.Capacity,IntPtr.Zero,4)!=0)return null;
            string target=Environment.ExpandEnvironmentVariables(raw.ToString());
            return !Local(target)||Launcher(target,key)?null:Extract(target);
        }catch{return null;}
        finally{if(link!=null)Marshal.FinalReleaseComObject(link);}
    }
    static BitmapSource Menu(string path,HashSet<string> labels,int depth,string key){
        if(!Local(path))return null;
        try{
            LocalFolders.Plain(path);
            foreach(string file in Directory.EnumerateFiles(path,"*.lnk")){
                if(!labels.Contains(Match(Path.GetFileNameWithoutExtension(file))))continue;
                var src=LinkIcon(file,key);if(src!=null)return src;
            }
            if(depth>0)foreach(string sub in Directory.EnumerateDirectories(path)){
                var src=Menu(sub,labels,depth-1,key);if(src!=null)return src;
            }
        }catch{}
        return null;
    }
    internal static BitmapSource Installed(string key,string title){
        if(!KeyAllowed(key))return null;
        foreach(string name in Alternatives(key)){
            foreach(string dir in new[]{Environment.SystemDirectory,Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                AppDomain.CurrentDomain.BaseDirectory}){
                var builtin=Extract(Path.Combine(dir,name+".exe"));if(builtin!=null)return builtin;
            }
            var entry=Registered(name,title);if(entry!=null)return entry;
        }
        var labels=new HashSet<string>(Alternatives(key).Select(Match)){Match(title)};
        foreach(var type in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms}){
            var result=Menu(Environment.GetFolderPath(type),labels,2,key);
            if(result!=null)return result;
        }
        return null;
    }
}
}

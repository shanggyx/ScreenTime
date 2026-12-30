using System.IO;
namespace ScreenTime {
internal static class StorageDefaults {
    internal static string Home {get{return UserPaths.Resolve(UserPaths.Local,"ScreenTime");}}
    internal static string DataRoot {get{return Path.GetDirectoryName(Home);}}
    internal static string ForHost(string root){
        string file=Path.Combine(root,"data.path");
        string path;
        try{path=File.ReadAllText(file).Trim();}
        catch(FileNotFoundException){return Home;}
        if(!System.Text.RegularExpressions.Regex.IsMatch(path,@"^[a-zA-Z]:\\")||!Directory.Exists(path))
            throw new IOException("请恢复原数据目录。");
        return path;
    }
}
}
// Per-account deployment pointers live outside the application and its updates.
internal static class UserPaths {
    internal static string Local {
        get {
            var path=System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            if(string.IsNullOrEmpty(path))throw new System.IO.IOException("当前用户的本地目录不可用。");
            return path;
        }
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path,uint access,uint share,System.IntPtr security,uint mode,uint flags,System.IntPtr template);
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle,System.Text.StringBuilder path,uint size,uint flags);
    internal static string Actual(string path){
        using(var h=CreateFile(path,0,7,System.IntPtr.Zero,3,0x02000000,System.IntPtr.Zero)){
            var result=new System.Text.StringBuilder(32768);
            uint n=h.IsInvalid?0:GetFinalPathNameByHandle(h,result,32768,0);
            if(n<5||n>=32768||!result.ToString().StartsWith(@"\\?\"))throw new System.IO.IOException("无法确认原路径，请检查磁盘和权限。");
            return result.ToString().Substring(4);
        }
    }
    internal static string Read(string local,string app){
        string[] paths;
        string file=System.IO.Path.Combine(local,"PersonalAppPaths",app+".path");
        try{paths=System.IO.File.ReadAllLines(file);}
        catch(System.IO.FileNotFoundException){if(System.IO.File.Exists(file+".required"))throw;return null;}
        catch(System.IO.DirectoryNotFoundException){return null;}
        if(paths.Length!=2||!System.Text.RegularExpressions.Regex.IsMatch(paths[0],@"^[a-zA-Z]:\\")||
           !string.Equals(Actual(paths[0]),paths[1],System.StringComparison.OrdinalIgnoreCase))
            throw new System.IO.IOException("原位置已改变，请恢复 "+app+" 的数据路径。");
        return paths[0];
    }
    internal static string Resolve(string local,string app){
        var saved=Read(local,app);
        if(saved==null)return System.IO.Path.Combine(local,app);
        if(!System.IO.Directory.Exists(System.IO.Path.Combine(saved,"Data")) &&
           !System.IO.File.Exists(System.IO.Path.Combine(saved,"location.json")))
            throw new System.IO.IOException("原数据目录不可用，已停止初始化。");
        return saved;
    }
}

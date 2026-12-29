using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ScreenTime {
internal sealed class MoveProblem:IOException {
    internal MoveProblem(string message):base(message){}
}

// The tiny per-install locator is independent of all three movable folders.
// Keep the last two commits and the current locations in the SAME atomic write.
internal sealed class StoreMap {
    public string[] Folders {get;set;}
    public string[] Marks {get;set;}
    public long[] Commits {get;set;}
    public StoreMap(){Marks=new[]{"","",""};Commits=new long[0];}
    internal string Data {get{return Folders[0];}}
    internal string Backups {get{return Folders[1];}}
    internal string Package {get{return Path.Combine(Folders[2],"latest.st");}}
    internal string Profile(string fallback){return Marks[0]==""?fallback:Data;}
    internal StoreMap Copy(){
        return new StoreMap{Folders=(string[])Folders.Clone(),Marks=(string[])Marks.Clone(),Commits=(long[])Commits.Clone()};
    }
    internal bool Same(StoreMap other){
        return Folders.SequenceEqual(other.Folders,StringComparer.OrdinalIgnoreCase) &&
            Marks.SequenceEqual(other.Marks) && Commits.SequenceEqual(other.Commits);
    }
    internal const long PeriodTicks=7*TimeSpan.TicksPerDay;
    internal int Used(DateTime utc){return Commits.Count(t=>t>utc.Ticks-PeriodTicks);}
    internal DateTime AvailableAt {get{return new DateTime(Commits[0]+PeriodTicks,DateTimeKind.Utc);}}
    internal void CheckLimit(DateTime utc){
        if(Used(utc)>=2)throw new MoveProblem("最近 7 天已迁移 2 次，请在可用时间后重试。");
        if(Commits.Length>0 && Commits.Last()>utc.Ticks)throw new MoveProblem("系统时间早于上次迁移，请先检查电脑时间。");
    }
    internal void CommitAt(DateTime utc){
        CheckLimit(utc);
        Commits=Commits.Where(t=>t>utc.Ticks-PeriodTicks).Concat(new[]{utc.Ticks}).ToArray();
    }
    internal static string Marker(string id){return ".screentime-"+id+".id";}
    internal void Require(int i){
        if(Marks[i]=="")return;
        string marker=Path.Combine(Folders[i],Marker(Marks[i]));
        if(!File.Exists(marker))throw new MoveProblem("指定目录不可用或识别标记不匹配。请连接原数据盘。");
        LocalFolders.Plain(Folders[i]);LocalFolders.Plain(marker);
    }
    internal void Validate(int i){
        Require(i);
        if(Marks[i]=="")return;
        if(!LocalFolders.Same(LocalFolders.Resolve(Folders[i]),Folders[i]))
            throw new MoveProblem("目录的实际位置发生变化，请重新连接原数据盘。");
        LocalFolders.Plain(Path.Combine(Folders[i],Marker(Marks[i])));
        LocalFolders.PrivateTarget(Folders[i]);
        LocalFolders.CheckPrivate(Folders[i]);
    }
    internal void RequireRecords(){Require(0);Require(1);}
    internal Journal OpenJournal(){return new Journal(Data,Backups,RequireRecords);}
}

internal sealed class StorageCatalog {
    internal readonly string Home,AppFolder,Locator;
    internal string Transfer {get{return Path.Combine(AppFolder,"storage.move");}}
    internal string Mirror {get{return Path.Combine(AppFolder,"storage.recovery");}}
    internal readonly StoreMap Default;
    static readonly byte[] Entropy=Encoding.UTF8.GetBytes("ScreenTime.Storage.v1");
    internal StorageCatalog(string home,string appFolder,string cache){
        Home=Path.GetFullPath(home);
        AppFolder=Path.GetFullPath(appFolder).TrimEnd('\\');
        Locator=Path.Combine(AppFolder,"storage.local");
        Default=new StoreMap{Folders=new[]{Path.Combine(Home,"Data"),Path.Combine(Home,"Backups"),Path.GetFullPath(cache)}};
    }
    internal StoreMap Read(){
        try{return ReadFile(Locator);}
        catch(FileNotFoundException){
            try{return ReadFile(Mirror);}catch(FileNotFoundException){return Default.Copy();}
        }
        catch(InvalidDataException){return ReadFile(Mirror);}
        catch(CryptographicException){return ReadFile(Mirror);}
    }
    StoreMap ReadFile(string path){
        byte[] raw;
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
        using(var reader=new BinaryReader(file)){
            if(file.Length<8 || file.Length>65536)throw new InvalidDataException();
            raw=reader.ReadBytes((int)file.Length);
        }
        var json=Encoding.UTF8.GetString(ProtectedData.Unprotect(raw,Entropy,DataProtectionScope.CurrentUser));
        var map=new JavaScriptSerializer{RecursionLimit=8,MaxJsonLength=65536}.Deserialize<StoreMap>(json);
        if(map==null || map.Folders==null || map.Folders.Length!=3 || map.Marks==null || map.Marks.Length!=3 ||
            map.Commits==null || map.Commits.Length<1 || map.Commits.Length>2 ||
            map.Commits.Any(t=>t<=0 || t>DateTime.MaxValue.Ticks-StoreMap.PeriodTicks) ||
            !map.Commits.SequenceEqual(map.Commits.OrderBy(t=>t)))throw new InvalidDataException();
        for(int i=0;i<3;i++){
            Guid id;
            if(!LocalFolders.Same(LocalFolders.Normalize(map.Folders[i]),map.Folders[i]) ||
                (map.Marks[i]==""?!LocalFolders.Same(map.Folders[i],Default.Folders[i]):!Guid.TryParseExact(map.Marks[i],"N",out id)))
                throw new InvalidDataException();
            for(int j=0;j<i;j++)if(LocalFolders.Overlap(map.Folders[i],map.Folders[j]))throw new InvalidDataException();
        }
        return map;
    }
    internal void Replace(StoreMap old,StoreMap next){
        if(!Read().Same(old))throw new MoveProblem("存储配置已变化，请重新预览。");
        byte[] raw=ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(next)),Entropy,DataProtectionScope.CurrentUser);
        AtomicWrite(Locator,raw,LocalFolders.Exists(Locator));
    }
    // Old data is only retired once there are two independent, readable
    // copies of the committed location and quota, including on the first move.
    internal void Preserve(StoreMap map){
        if(!ReadFile(Locator).Same(map))throw new MoveProblem("存储配置已变化，原文件仍保留。");
        AtomicWrite(Mirror,File.ReadAllBytes(Locator),LocalFolders.Exists(Mirror));
        if(!ReadFile(Mirror).Same(map))throw new InvalidDataException();
    }
    internal static void AtomicWrite(string output,byte[] raw,bool replace){
        string tmp=Path.Combine(Path.GetDirectoryName(output),".st-"+Guid.NewGuid().ToString("N")+".tmp");
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                f.Write(raw,0,raw.Length);f.Flush(true);
            }
            if(replace)File.Replace(tmp,output,null);
            else File.Move(tmp,output);
        }finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}

internal static class LocalFolders {
    internal static readonly string[] Names={"使用记录","恢复与备份","增量包缓存"};
    internal static readonly string[] Suffix={"Data","Backups","Updates"};
    static readonly StringComparison Ignore=StringComparison.OrdinalIgnoreCase;
    internal static bool Same(string a,string b){return String.Equals(a.TrimEnd('\\'),b.TrimEnd('\\'),Ignore);}
    internal static bool Within(string child,string parent){
        return Same(child,parent)||child.StartsWith(parent.TrimEnd('\\')+"\\",Ignore);
    }
    internal static bool Overlap(string a,string b){return Within(a,b)||Within(b,a);}
    static MoveProblem Bad(){return new MoveProblem("请输入本机目录的完整路径，不能使用盘符根目录、相对路径或网络地址。");}
    internal static string Normalize(string input){
        string p=(input??"").Trim().Replace('/','\\').TrimEnd('\\');
        if(p.Length<4 || !((p[0]>='a' && p[0]<='z')||(p[0]>='A' && p[0]<='Z')) || p[1]!=':' || p[2]!='\\' || p.Length>210)throw Bad();
        foreach(string name in p.Substring(3).Split('\\')){
            if(String.IsNullOrWhiteSpace(name)||name.Trim()!=name||name.EndsWith(".")||
                name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                System.Text.RegularExpressions.Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))throw Bad();
        }
        return Path.GetFullPath(p);
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,uint sharing,IntPtr security,uint mode,uint flags,IntPtr template);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder result,uint size,uint flags);
    [StructLayout(LayoutKind.Sequential)]struct BasicInfo{
        internal long Created,Access,Write,Changed;
        internal uint Attributes;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int type,out BasicInfo info,int size);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file,int type,ref int data,int size);
    // NTFS change time, unlike last-write time, also detects a same-size edit
    // followed by a tool restoring the file's timestamp.
    internal static long Stamp(string path,bool checkDelete=false){
        using(var handle=CreateFile(path,checkDelete?0x10080u:0x80u,7,IntPtr.Zero,3,0x00200000,IntPtr.Zero)){
            BasicInfo info;
            if(handle.IsInvalid || !GetFileInformationByHandleEx(handle,0,out info,Marshal.SizeOf(typeof(BasicInfo))) ||
                (info.Attributes & (uint)FileAttributes.ReparsePoint)!=0 ||
                (checkDelete && (info.Attributes & (uint)FileAttributes.ReadOnly)!=0))
                throw new MoveProblem("有文件正被占用或无法移动，请关闭占用文件的程序后重试。");
            return info.Changed;
        }
    }
    // Hold the exact source file open against writes and renames between the
    // final digest comparison and deletion. Never recursively remove a tree.
    internal static bool Retire(string path,byte[] digest){
        using(var handle=CreateFile(path,0x80010000,1,IntPtr.Zero,3,0x00200000,IntPtr.Zero)){
            if(handle.IsInvalid)return false;
            Plain(path);
            using(var input=new FileStream(handle,FileAccess.Read))
            using(var sha=SHA256.Create()){
                if(!sha.ComputeHash(input).SequenceEqual(digest))return false;
                int remove=1;
                return SetFileInformationByHandle(handle,4,ref remove,sizeof(int));
            }
        }
    }
    static string Actual(string directory){
        using(var handle=CreateFile(directory,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero)){
            if(handle.IsInvalid)throw new MoveProblem("无法核对目录位置，请检查磁盘和读取权限。");
            var s=new StringBuilder(1024);
            uint n=GetFinalPathNameByHandle(handle,s,(uint)s.Capacity,0);
            var path=s.ToString();
            if(n==0 || n>=s.Capacity || !path.StartsWith(@"\\?\") || path.StartsWith(@"\\?\UNC\",Ignore))throw Bad();
            path=path.Substring(4);
            if(path.Length<3 || path[1]!=':' || path[2]!='\\')throw Bad();
            return path;
        }
    }
    internal static bool Exists(string path){
        try{File.GetAttributes(path);return true;}
        catch(FileNotFoundException){return false;}catch(DirectoryNotFoundException){return false;}
    }
    internal static void Plain(string path){
        if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Offline|(FileAttributes)0x00440000))!=0)
            throw new MoveProblem("发现目录联接、链接文件或云端占位文件，无法安全迁移。");
    }
    internal static string Resolve(string input){
        string path=Normalize(input);
        if(new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)throw new MoveProblem("请使用在线的本地固定磁盘。");
        string part=Path.GetPathRoot(path);
        foreach(string name in path.Substring(3).Split('\\')){
            part=Path.Combine(part,name);
            if(!Exists(part))continue;
            if(!Directory.Exists(part))throw new MoveProblem("路径中有同名文件，请更换文件夹。");
            // The default data root may be a local compatibility junction.
            if((File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0){
                if(!Same(part,StorageDefaults.DataRoot) || !Same(Path.GetPathRoot(Actual(part)),Path.GetPathRoot(part)))throw Bad();
            }else Plain(part);
            part=Actual(part);
            if(new DriveInfo(Path.GetPathRoot(part)).DriveType!=DriveType.Fixed)throw Bad();
        }
        return Normalize(part);
    }
    // Reject known sync roots and local SMB shares before creating anything.
    static IEnumerable<string> PrivateExclusions(){
        foreach(var name in new[]{"OneDrive","OneDriveConsumer","OneDriveCommercial","PUBLIC","windir","ProgramFiles","ProgramFiles(x86)"}){
            var path=Environment.GetEnvironmentVariable(name);
            if(!String.IsNullOrWhiteSpace(path))yield return path;
        }
        foreach(var hive in new[]{Registry.CurrentUser,Registry.LocalMachine}){
            using(var roots=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager")){
                if(roots==null)continue;
                foreach(string key in roots.GetSubKeyNames()){
                    using(var users=roots.OpenSubKey(key+@"\UserSyncRoots")){
                        if(users==null)continue;
                        foreach(var name in users.GetValueNames()){
                            string path=users.GetValue(name) as string;
                            if(!String.IsNullOrWhiteSpace(path))yield return path;
                        }
                    }
                }
            }
        }
        using(var shares=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Shares")){
            if(shares==null)yield break;
            foreach(string key in shares.GetValueNames()){
                foreach(var line in shares.GetValue(key) as string[]??new string[0]){
                    if(line.StartsWith("Path=",Ignore) && line.Length>5)yield return line.Substring(5);
                }
            }
        }
    }
    internal static void PrivateTarget(string path){
        var drive=new DriveInfo(Path.GetPathRoot(path));
        if(!drive.IsReady || drive.DriveType!=DriveType.Fixed || !String.Equals(drive.DriveFormat,"NTFS",Ignore))
            throw new MoveProblem("请选择可用的本机 NTFS 固定磁盘，以便设置私有访问权限。");
        var blocked=new MoveProblem("请选择未共享、未同步的本地专用目录，避开系统目录和代码仓库。");
        foreach(string name in path.Split('\\')){
            if(new[]{"OneDrive","Dropbox","Google Drive","GoogleDrive","iCloudDrive","iCloud Drive","BaiduSyncdisk","百度网盘","坚果云","Nutstore","SynologyDrive","MEGAsync","Nextcloud","ownCloud","$Recycle.Bin","System Volume Information"}
                .Any(v=>name.Equals(v,Ignore)||name.StartsWith(v+" - ",Ignore)))throw blocked;
        }
        foreach(string folder in PrivateExclusions()){
            if(Within(path,folder))throw blocked;
            // A share/sync root may have been registered through the legacy junction.
            string alias=StorageDefaults.DataRoot;
            if(Within(folder,alias) && Directory.Exists(alias) &&
                Within(path,Actual(alias).TrimEnd('\\')+folder.Substring(alias.Length)))throw blocked;
        }
        for(string p=path;p!=null;p=Path.GetDirectoryName(p)){
            if(Exists(Path.Combine(p,".git"))||Exists(Path.Combine(p,".svn"))||Exists(Path.Combine(p,".hg")))throw blocked;
        }
    }
    static SecurityIdentifier CurrentUser(){using(var id=WindowsIdentity.GetCurrent())return id.User;}
    internal static DirectorySecurity UserOnly(){
        var acl=new DirectorySecurity();
        acl.SetAccessRuleProtection(true,false);
        foreach(var sid in new[]{CurrentUser(),new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)})
            acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        return acl;
    }
    internal static void CheckPrivate(string path,bool allowInherited=false){
        var acl=Directory.GetAccessControl(path);
        var owner=CurrentUser();
        bool user=false;
        if(!allowInherited && !acl.AreAccessRulesProtected)throw new MoveProblem("目标目录继承了其他用户的权限，已停止。");
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier))){
            if(rule.AccessControlType!=AccessControlType.Allow)continue;
            var sid=(SecurityIdentifier)rule.IdentityReference;
            if(sid.Equals(owner))user=true;
            else if(!sid.IsWellKnown(WellKnownSidType.LocalSystemSid))throw new MoveProblem("无法限制目录的访问权限，已停止。");
        }
        if(!user)throw new MoveProblem("目标目录缺少当前用户的访问权限。");
    }
}
}

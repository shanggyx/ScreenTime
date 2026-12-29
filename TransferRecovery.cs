using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ScreenTime {
// A short-lived, account-protected receipt covers the interval between
// staging on different volumes and retiring the originals. Only storage.local
// commits a change. Neither the presence of copies nor a receipt counts.
internal sealed partial class StorageMove {
    sealed class Record {
        public int Folder {get;set;}
        public string Name {get;set;}
        public bool Profile {get;set;}
        public long Length {get;set;}
        public string Checksum {get;set;}
        public Record(){}
    }
    sealed class Transfer {
        public StoreMap From {get;set;}
        public StoreMap To {get;set;}
        public bool Ready {get;set;}
        public Record[] Files {get;set;}
        public string[][] Subdirs {get;set;}
        public Transfer(){}
    }
    bool receipt;
    static JavaScriptSerializer Codec(){return new JavaScriptSerializer{MaxJsonLength=16777216,RecursionLimit=12};}
    static byte[] Context(StorageCatalog store){
        return Encoding.UTF8.GetBytes("ScreenTime.Move.1|"+store.AppFolder.ToUpperInvariant());
    }
    void SaveTransfer(IEnumerable<Item> items,bool ready){
        var transfer=new Transfer{From=before,To=After,Ready=ready,Subdirs=new string[3][]};
        foreach(var p in parts)transfer.Subdirs[p.Index]=p.Dirs.ToArray();
        transfer.Files=items.Select(item=>new Record{
            Folder=item.Part.Index,Name=item.Name,Length=item.Bytes,
            Profile=!LocalFolders.Within(item.Source,item.Part.Source),
            Checksum=ready?Convert.ToBase64String(item.Hash):null
        }).ToArray();
        var bytes=Encoding.UTF8.GetBytes(Codec().Serialize(transfer));
        if(bytes.Length>16*1024*1024)throw new MoveProblem("目录中的文件数量过多，无法安全保存迁移进度。");
        var encoded=ProtectedData.Protect(bytes,Context(catalog),DataProtectionScope.CurrentUser);
        StorageCatalog.AtomicWrite(catalog.Transfer,encoded,receipt);
        receipt=true;
    }
    int EndTransfer(int failed){
        if(receipt){
            try{File.Delete(catalog.Transfer);receipt=false;}catch{failed++;}
        }
        return failed;
    }
    static bool MatchesPrefix(string file,long length,byte[] expected){
        LocalFolders.Plain(file);
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var hash=SHA256.Create()){
            if(stream.Length<length)return false;
            var buffer=new byte[65536];
            while(length>0){
                int n=stream.Read(buffer,0,(int)Math.Min(length,buffer.Length));
                if(n<=0)return false;
                hash.TransformBlock(buffer,0,n,buffer,0);length-=n;
            }
            hash.TransformFinalBlock(buffer,0,0);
            return hash.Hash.SequenceEqual(expected);
        }
    }
    static string Child(string root,string name){
        if(String.IsNullOrEmpty(name) || Path.IsPathRooted(name) || name.Contains(":"))throw Conflict();
        var path=Path.GetFullPath(Path.Combine(root,name));
        if(!LocalFolders.Within(path,root) || LocalFolders.Same(path,root) ||
            !LocalFolders.Same(Path.Combine(root,name),path))throw Conflict();
        return path;
    }
    // Resolve a crash using the authoritative map. Never resume a copy or
    // count another move. Unknown files and changed originals stay untouched.
    internal static int RecoverTransfer(StorageCatalog catalog){
        if(!File.Exists(catalog.Transfer))return 0;
        LocalFolders.Plain(catalog.Transfer);
        if(new FileInfo(catalog.Transfer).Length>17*1024*1024)throw Conflict();
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(catalog.Transfer),Context(catalog),DataProtectionScope.CurrentUser);
        var transfer=Codec().Deserialize<Transfer>(Encoding.UTF8.GetString(bytes));
        var job=new StorageMove(catalog,transfer);
        return job.Committed?job.Finish():job.Rollback();
    }
    StorageMove(StorageCatalog store,Transfer saved){
        catalog=store;before=saved.From;After=saved.To;
        var active=store.Read();
        Committed=saved.Ready && After.Same(active);
        if(!Committed && !before.Same(active))throw Conflict();
        active.RequireRecords();
        string home=LocalFolders.Resolve(catalog.Home);
        for(int i=0;i<3;i++){
            if(before.Marks[i]==After.Marks[i])continue;
            Guid mark;
            if(!Guid.TryParseExact(After.Marks[i],"N",out mark))throw Conflict();
            var dir=LocalFolders.Resolve(After.Folders[i]);
            string source=LocalFolders.Resolve(before.Folders[i]);
            if(!LocalFolders.Same(dir,After.Folders[i]) || LocalFolders.Overlap(dir,source))throw Conflict();
            string stage=Path.Combine(Path.GetDirectoryName(dir),".st-move-"+After.Marks[i]);
            var p=new Part{Index=i,Source=source,Target=dir,Stage=stage,Empty=stage+".empty",
                Marker=StoreMap.Marker(After.Marks[i]),Parked=Directory.Exists(stage+".empty")};
            p.Published=File.Exists(Path.Combine(dir,p.Marker));
            p.Created=p.Published||File.Exists(Path.Combine(stage,p.Marker));
            if(Committed && !p.Published)throw Conflict();
            if(p.Created)CheckWorking(p);
            if(i<2)sourceDirs.Add(source);
            foreach(string name in saved.Subdirs[i]){
                Child(p.Working,name);p.Dirs.Add(name);
                string root=i==0 && before.Marks[i]=="" && LocalFolders.Within(name,"Exports")?home:source;
                sourceDirs.Add(Child(root,name));
            }
            parts.Add(p);
        }
        foreach(var record in saved.Files){
            var part=parts.Single(p=>p.Index==record.Folder);
            if(!part.Created)continue;
            if(record.Profile && (part.Index!=0 || before.Marks[0]!="" || !(record.Name=="preferences.txt" ||
                record.Name=="update-preferences.txt" || LocalFolders.Within(record.Name,"Exports"))))throw Conflict();
            string input=Child(record.Profile?home:part.Source,record.Name);
            string output=Child(part.Working,record.Name);
            if(!File.Exists(output))continue;
            if(!SafeFolder(Path.GetDirectoryName(output)) || !SafeFolder(Path.GetDirectoryName(input)) ||
                !File.Exists(input))continue;
            LocalFolders.Plain(input);LocalFolders.Plain(output);
            var digest=saved.Ready?Convert.FromBase64String(record.Checksum):Hash(output);
            if(Committed){
                if(!MatchesPrefix(output,record.Length,digest))continue;
            }else{
                if(saved.Ready && !Hash(output).SequenceEqual(digest))continue;
                if(!MatchesPrefix(input,new FileInfo(output).Length,digest))continue;
            }
            copies.Add(output,new Item{Part=part,Source=input,Name=record.Name,Hash=digest,Owned=true,Bytes=record.Length});
        }
        receipt=true;
    }
}
}

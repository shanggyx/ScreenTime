using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace ScreenTime {
// The live writer stays on the old journal during the bulk copy. The dispatcher
// flushes it once, reconciles changed files and commits the locator in one turn.
internal sealed partial class StorageMove {
    sealed class Part {
        internal int Index;
        internal string Source,Target,Stage,Empty,Marker;
        internal bool Published,Parked,Created;
        internal string Working {get{return Published?Target:Stage;}}
        internal HashSet<string> Dirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }
    sealed class Item {
        internal Part Part;
        internal string Source,Name;
        internal long Bytes,Time,SourceStamp,OutputStamp;
        internal bool Owned;
        internal byte[] Hash;
        internal string Output {get{return Path.Combine(Part.Working,Name);}}
        internal bool Unchanged(Item other){
            return Source==other.Source && SourceStamp==other.SourceStamp && Time==other.Time && Bytes==other.Bytes && Hash!=null;
        }
    }
    readonly StorageCatalog catalog;
    readonly List<Part> parts=new List<Part>();
    readonly Dictionary<string,Item> copies=new Dictionary<string,Item>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> sourceDirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly StoreMap before;
    internal readonly StoreMap After;
    internal int[] Counts=new int[3];
    internal long[] Sizes=new long[3];
    internal bool Committed {get;private set;}
    internal bool Changed(int i){return parts.Any(p=>p.Index==i);}
    internal long Total {get{return Sizes.Sum();}}
    internal int Count {get{return Counts.Sum();}}
    static MoveProblem Conflict(){return new MoveProblem("目录不能相同、互相包含或与旧目录和程序目录重叠。请更换位置。");}
    static void EmptyTarget(string path){
        if(!LocalFolders.Exists(path))return;
        LocalFolders.Plain(path);
        if(!Directory.Exists(path) || Directory.EnumerateFileSystemEntries(path).Any())
            throw new MoveProblem("目标文件夹已有内容。请选择空文件夹或输入新目录，不会合并或覆盖文件。");
    }
    internal StorageMove(StorageCatalog store,StoreMap source,string[] requested,DateTime utc){
        catalog=store;before=source.Copy();After=source.Copy();
        before.CheckLimit(utc);
        if(requested==null || requested.Length!=3)throw Conflict();
        if(!store.Read().Same(before))throw new MoveProblem("存储配置已更改，请重新打开设置。");
        before.Validate(0);before.Validate(1);
        var old=before.Folders.Select(LocalFolders.Resolve).ToArray();
        var dest=requested.Select(LocalFolders.Resolve).ToArray();
        var program=LocalFolders.Resolve(store.AppFolder);
        var home=LocalFolders.Resolve(store.Home);
        for(int i=0;i<3;i++){
            for(int j=0;j<i;j++)if(LocalFolders.Overlap(dest[i],dest[j]) || LocalFolders.Overlap(old[i],old[j]))throw Conflict();
            if(LocalFolders.Same(old[i],dest[i]))continue;
            if(old.Any(p=>LocalFolders.Overlap(p,dest[i])) || LocalFolders.Overlap(program,dest[i]) ||
                LocalFolders.Within(home,dest[i]) || new[]{"Exports","Publisher","Builds","Temp","QA"}.Any(n=>
                LocalFolders.Overlap(Path.Combine(home,n),dest[i])))throw Conflict();
            if(i<2 && !Directory.Exists(old[i]))throw new MoveProblem("原数据目录不可用，无法确认全部历史记录。");
            before.Validate(i);
            LocalFolders.PrivateTarget(dest[i]);
            EmptyTarget(dest[i]);
            var id=Guid.NewGuid().ToString("N");
            var stage=Path.Combine(Path.GetDirectoryName(dest[i]),".st-move-"+id);
            After.Folders[i]=dest[i];After.Marks[i]=id;
            parts.Add(new Part{Index=i,Source=old[i],Target=dest[i],Stage=stage,Empty=stage+".empty",Marker=StoreMap.Marker(id)});
        }
        if(parts.Count==0)throw new MoveProblem("存储位置没有变化，不会迁移或扣减次数。");
        foreach(var item in Inventory()){
            Counts[item.Part.Index]++;
            Sizes[item.Part.Index]=checked(Sizes[item.Part.Index]+item.Bytes);
        }
        Space();
    }
    void Space(){
        foreach(var disk in parts.GroupBy(p=>Path.GetPathRoot(p.Target),StringComparer.OrdinalIgnoreCase)){
            long bytes=disk.Sum(p=>Sizes[p.Index]+4096L*(Counts[p.Index]+1));
            if(new DriveInfo(disk.Key).AvailableFreeSpace<bytes+1024*1024)
                throw new MoveProblem("目标磁盘空间不足，已保留原位置。请释放空间后再试。");
        }
    }
    static void Add(List<Item> list,Part part,string file,string name){
        LocalFolders.Plain(file);
        var info=new FileInfo(file);
        if(Path.Combine(part.Stage,name).Length>=255 || Path.Combine(part.Target,name).Length>=255 ||
            String.Equals(info.Name,"signing.dat",StringComparison.OrdinalIgnoreCase))
            throw new MoveProblem("原位置存在无法安全迁移的文件或路径过长，未切换目录。");
        list.Add(new Item{Part=part,Source=file,Name=name,Time=info.LastWriteTimeUtc.Ticks,Bytes=info.Length,SourceStamp=LocalFolders.Stamp(file)});
    }
    void Tree(List<Item> list,Part part,string source,string rel){
        LocalFolders.Plain(source);sourceDirs.Add(source);
        if(rel!="")part.Dirs.Add(rel);
        foreach(string path in Directory.EnumerateFileSystemEntries(source)){
            string name=Path.GetFileName(path);
            var mark=before.Marks[part.Index];
            if(rel=="" && mark!="" && name==StoreMap.Marker(mark))continue;
            LocalFolders.Plain(path);
            string child=Path.Combine(rel,name);
            if(Directory.Exists(path))Tree(list,part,path,child);
            else Add(list,part,path,child);
        }
    }
    List<Item> Inventory(){
        var list=new List<Item>();
        foreach(var part in parts){
            if(!LocalFolders.Same(LocalFolders.Resolve(before.Folders[part.Index]),part.Source))throw Conflict();
            if(part.Index==2){
                var package=Path.Combine(part.Source,"latest.st");
                if(LocalFolders.Exists(package))Add(list,part,package,"latest.st");
                continue;
            }
            Tree(list,part,part.Source,"");
            // On the first move only, collect profile files from the legacy
            // parent. Never enumerate that parent (it can hold build tools).
            if(part.Index==0 && before.Marks[0]==""){
                string legacy=LocalFolders.Resolve(catalog.Home);
                foreach(string name in new[]{"preferences.txt","update-preferences.txt"}){
                    string file=Path.Combine(legacy,name);
                    if(LocalFolders.Exists(file))Add(list,part,file,name);
                }
                string exports=Path.Combine(legacy,"Exports");
                if(LocalFolders.Exists(exports))Tree(list,part,exports,"Exports");
            }
        }
        if(list.GroupBy(i=>i.Output,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1))throw Conflict();
        return list;
    }
    static byte[] Hash(string file){
        using(var sha=SHA256.Create())
        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            return sha.ComputeHash(stream);
    }
    static void Copy(Item item,CancellationToken token,Action<long> progress){
        string output=item.Output;
        using(var src=new FileStream(item.Source,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var dest=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var hash=SHA256.Create()){
            item.Owned=true;
            byte[] buffer=new byte[128*1024];int n;
            while((n=src.Read(buffer,0,buffer.Length))!=0){
                token.ThrowIfCancellationRequested();
                dest.Write(buffer,0,n);hash.TransformBlock(buffer,0,n,buffer,0);
                if(progress!=null)progress(n);
            }
            hash.TransformFinalBlock(buffer,0,0);
            dest.Flush(true);item.Hash=hash.Hash;
        }
        if(!item.Hash.SequenceEqual(Hash(output)))throw new MoveProblem("文件内容校验失败，已保留原位置。");
        File.SetLastWriteTimeUtc(output,new DateTime(item.Time,DateTimeKind.Utc));
        item.OutputStamp=LocalFolders.Stamp(output);
    }
    void Validate(Part p){
        if(!LocalFolders.Same(LocalFolders.Resolve(p.Target),p.Target))throw Conflict();
        LocalFolders.PrivateTarget(p.Target);EmptyTarget(p.Target);
    }
    static void CheckWorking(Part part){
        if(!part.Created || !LocalFolders.Same(LocalFolders.Resolve(part.Working),part.Working))throw Conflict();
        LocalFolders.CheckPrivate(part.Working);
        if(!File.Exists(Path.Combine(part.Working,part.Marker)))throw Conflict();
    }
    void Reconcile(List<Item> items,bool final,CancellationToken token,Action<long> progress){
        foreach(var part in parts){
            CheckWorking(part);
            foreach(string dir in part.Dirs){
                string path=Path.Combine(part.Stage,dir);
                if(!LocalFolders.Same(LocalFolders.Resolve(path),path))throw Conflict();
                Directory.CreateDirectory(path);
            }
        }
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in items){
            token.ThrowIfCancellationRequested();
            names.Add(item.Output);
            Item old;
            if(copies.TryGetValue(item.Output,out old)){
                // CheckContents validates every staged stamp before publishing.
                if(old.Unchanged(item) && old.Owned)continue;
                if(old.OutputStamp!=LocalFolders.Stamp(old.Output) || !old.Owned)
                    throw new MoveProblem("迁移中的副本已被修改，原位置保持不变。");
                LocalFolders.Plain(old.Output);File.Delete(old.Output);
            }
            else if(LocalFolders.Exists(item.Output))throw Conflict();
            // The two tiny checkpoints can be rewritten every second.
            if(!final && item.Part.Index==1 && (item.Name=="pending-0.bin"||item.Name=="pending-1.bin"))continue;
            copies[item.Output]=item;
            Copy(item,token,progress);
            if(final && (new FileInfo(item.Source).Length!=item.Bytes || LocalFolders.Stamp(item.Source)!=item.SourceStamp))
                throw new MoveProblem("原文件在校验期间发生变化，请重新迁移。");
        }
        if(final && copies.Keys.Any(name=>!names.Contains(name)))
            throw new MoveProblem("原文件列表发生变化，请重新预览。");
    }
    bool prepared;
    internal void Prepare(CancellationToken cancel,Action<long> progress){
        if(prepared || Committed)throw Conflict();
        cancel.ThrowIfCancellationRequested();Space();
        var initial=Inventory();
        SaveTransfer(initial,false);
        foreach(var p in parts){
            Validate(p);
            string parent=Path.GetDirectoryName(p.Target);
            if(!Directory.Exists(parent))Directory.CreateDirectory(parent,LocalFolders.UserOnly());
            if(LocalFolders.Exists(p.Stage))throw Conflict();
            Directory.CreateDirectory(p.Stage,LocalFolders.UserOnly());p.Created=true;
            LocalFolders.CheckPrivate(p.Stage);
            var marker=Path.Combine(p.Stage,p.Marker);
            using(var f=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.WriteByte(1);f.Flush(true);}
            File.SetAttributes(marker,FileAttributes.Hidden);
        }
        Reconcile(initial,false,cancel,progress);
        cancel.ThrowIfCancellationRequested();prepared=true;
    }

    static void CheckTree(string folder,HashSet<string> known){
        foreach(var path in Directory.EnumerateFileSystemEntries(folder)){
            LocalFolders.Plain(path);
            if(!known.Remove(path))throw Conflict();
            if(Directory.Exists(path))CheckTree(path,known);
        }
    }
    void CheckContents(Part p){
        var expected=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        expected.Add(Path.Combine(p.Working,p.Marker));
        foreach(string dir in p.Dirs)expected.Add(Path.Combine(p.Working,dir));
        foreach(var file in copies.Values.Where(f=>f.Part==p)){
            expected.Add(file.Output);
            if(LocalFolders.Stamp(file.Output)!=file.OutputStamp ||
                LocalFolders.Stamp(file.Source,true)!=file.SourceStamp)throw Conflict();
        }
        CheckTree(p.Working,expected);
        if(expected.Count!=0)throw Conflict();
    }
    internal void Commit(DateTime? utc=null){
        PublishCopies(utc);
        catalog.Replace(before,After);
        Committed=true;
    }
    internal void PublishCopies(DateTime? utc=null){
        if(!prepared || Committed)throw Conflict();
        before.CheckLimit(utc??DateTime.UtcNow);before.RequireRecords();
        Reconcile(Inventory(),true,CancellationToken.None,null);
        foreach(var p in parts){Validate(p);CheckWorking(p);CheckContents(p);}
        After.CommitAt(utc??DateTime.UtcNow);
        SaveTransfer(copies.Values,true);
        foreach(var p in parts){
            Validate(p);CheckWorking(p);
            if(Directory.Exists(p.Target)){
                Directory.Move(p.Target,p.Empty);p.Parked=true;EmptyTarget(p.Empty);
            }
            Directory.Move(p.Stage,p.Target);p.Published=true;
            CheckWorking(p);
            After.Validate(p.Index);
        }
        After.RequireRecords();
    }
    static bool SafeFolder(string path){
        return Directory.Exists(path) && LocalFolders.Same(LocalFolders.Resolve(path),path);
    }
    static bool RemoveEmpty(string dir){
        if(!LocalFolders.Exists(dir))return true;
        if(!SafeFolder(dir) || Directory.EnumerateFileSystemEntries(dir).Any())return false;
        Directory.Delete(dir,false);
        return true;
    }
    // Only our own marker and known files may be rolled back. Restore any
    // original empty directory, including its ACL, if publishing failed.
    internal int Rollback(){
        if(Committed)return 0;
        int failed=0;
        foreach(var p in parts.AsEnumerable().Reverse()){
            try{
                if(p.Created && SafeFolder(p.Working)){
                    string marker=Path.Combine(p.Working,p.Marker);
                    if(File.Exists(marker)){
                        CheckWorking(p);
                        foreach(var item in copies.Values.Where(f=>f.Part==p && f.Owned)){
                            if(!File.Exists(item.Output))continue;
                            if(!SafeFolder(Path.GetDirectoryName(item.Output)))throw Conflict();
                            LocalFolders.Plain(item.Output);
                            File.Delete(item.Output);
                        }
                        foreach(var sub in p.Dirs.OrderByDescending(s=>s.Length))RemoveEmpty(Path.Combine(p.Working,sub));
                        File.Delete(marker);
                    }
                    if(!RemoveEmpty(p.Working))failed++;
                }
            }catch{failed++;}
            if(p.Parked){
                try{if(!SafeFolder(p.Empty))throw Conflict();EmptyTarget(p.Empty);Directory.Move(p.Empty,p.Target);}
                catch{failed++;}
            }
        }
        return EndTransfer(failed);
    }
    // A reader may still have a file open. Leave that specific source in
    // place and report it; a cleanup problem can never revert a committed map.
    internal int Finish(){
        if(!Committed)throw Conflict();
        catalog.Preserve(After);
        int failed=0;
        foreach(var p in parts){
            try{
                CheckWorking(p);
                if(!LocalFolders.Same(LocalFolders.Resolve(p.Source),p.Source))throw Conflict();
                if(p.Parked && !RemoveEmpty(p.Empty))failed++;
                foreach(var item in copies.Values.Where(f=>f.Part==p).OrderBy(f=>f.Name.StartsWith("pending-")?0:1)){
                    try{
                        if(!LocalFolders.Exists(item.Source))continue;
                        if(!SafeFolder(Path.GetDirectoryName(item.Source)) || !File.Exists(item.Output) ||
                            (LocalFolders.Stamp(item.Output)!=item.OutputStamp && !MatchesPrefix(item.Output,item.Bytes,item.Hash)) ||
                            !LocalFolders.Retire(item.Source,item.Hash))failed++;
                    }catch{failed++;}
                }
                string oldMark=before.Marks[p.Index];
                if(oldMark!="" && File.Exists(Path.Combine(p.Source,StoreMap.Marker(oldMark)))){
                    var file=Path.Combine(p.Source,StoreMap.Marker(oldMark));
                    LocalFolders.Plain(file);File.Delete(file);
                }
                if(p.Index==2)RemoveEmpty(p.Source);
            }catch{failed++;}
        }
        foreach(string dir in sourceDirs.OrderByDescending(s=>s.Length)){
            try{RemoveEmpty(dir);}catch{failed++;}
        }
        return EndTransfer(failed);
    }
}
}

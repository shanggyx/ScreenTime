using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Globalization;

namespace ScreenTime {
public sealed class Span {
    public DateTime A,B;
    public string Key;
    public double Seconds { get {return (B-A).TotalSeconds;} }
    public Span(DateTime a,DateTime b,string key){ A=a; B=b; Key=key; }
}
public class Journal {
    public readonly string Dir;
    public readonly string Backup;
    int slot;
    bool dry;
    readonly Action ensure;
    public Journal(string path):this(path,null,null){}
    internal Journal(string path,string backup,Action validate){
        Dir=path;ensure=validate;dry=ensure==null && Path.GetFileName(Dir)=="Smoke";
        Backup=backup??(Path.GetFileName(path)=="Data"?Path.Combine(Path.GetDirectoryName(path),"Backups"):path+".bak");
    }
    string FileFor(DateTime day){return Path.Combine(Dir,day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+".tsv");}
    string Slot(int i){return Path.Combine(Backup,"pending-"+i+".bin");}
    static string Line(DateTime a,DateTime b,string key){return a.Ticks+"\t"+b.Ticks+"\t"+key;}
    static Span Parse(string line){
        var p=line.Split('\t');long a,b;
        if(p.Length!=3||!long.TryParse(p[0],out a)||!long.TryParse(p[1],out b)||a<0||b<=a||
           b>DateTime.MaxValue.Ticks||String.IsNullOrWhiteSpace(p[2]))return null;
        return new Span(new DateTime(a),new DateTime(b),p[2]);
    }
    static byte[] Hash(byte[] bytes){
        using(var sha=System.Security.Cryptography.SHA256.Create())return sha.ComputeHash(bytes);
    }
    public void Checkpoint(Span s){
        if(dry||s==null)return;
        if(ensure!=null)ensure();
        Directory.CreateDirectory(Backup);
        byte[] bytes=Encoding.UTF8.GetBytes(Line(s.A,s.B,s.Key)), tag=Hash(bytes);
        using(var stream=new FileStream(Slot(slot),FileMode.Create,FileAccess.Write,FileShare.Read)){
            stream.Write(bytes,0,bytes.Length);stream.Write(tag,0,tag.Length);stream.Flush(true);
        }
        slot=1-slot;
    }
    public void Recover(){
        if(dry)return;
        if(ensure!=null)ensure();
        Directory.CreateDirectory(Dir);Directory.CreateDirectory(Backup);
        Span latest=null;
        for(int i=0;i<2;i++){
            if(!File.Exists(Slot(i)))continue;
            var raw=File.ReadAllBytes(Slot(i));
            if(raw.Length<=32||raw.Length>16384)continue;
            var body=raw.Take(raw.Length-32).ToArray();
            if(!Hash(body).SequenceEqual(raw.Skip(body.Length)))continue;
            var s=Parse(Encoding.UTF8.GetString(body));
            if(s!=null&&s.Seconds<=60&&(latest==null||s.B>latest.B)){latest=s;slot=1-i;}
        }
        if(latest!=null){
            // A checkpoint may already have been committed to either daily file.
            for(DateTime a=latest.A;a<latest.B;){
                DateTime end=Min(latest.B,a.Date.AddDays(1));
                string path=FileFor(a);
                foreach(string target in new[]{path,Path.Combine(Backup,Path.GetFileName(path))}){
                    DateTime last=a;
                    if(File.Exists(target)){
                        foreach(string line in File.ReadLines(target)){
                            var prior=Parse(line);
                            if(prior!=null && prior.A.Date==a.Date && prior.B<=a.Date.AddDays(1))last=Max(last,prior.B);
                        }
                    }
                    if(last<end)Append(target,Line(last,end,latest.Key));
                }
                a=end;
            }
        }
    }
    static void Append(string path,string line){
        using(var stream=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.Read)){
            if(stream.Length>0){
                stream.Seek(-1,SeekOrigin.End);
                if(stream.ReadByte()!=10)stream.WriteByte(10);
            }
            var bytes=Encoding.UTF8.GetBytes(line+"\n");stream.Write(bytes,0,bytes.Length);stream.Flush(true);
        }
    }
    public void Save(Span s){
        if(dry)return;
        if(ensure!=null)ensure();
        Directory.CreateDirectory(Dir);Directory.CreateDirectory(Backup);
        for(DateTime a=s.A;a<s.B;){
            DateTime b=Min(s.B,a.Date.AddDays(1));
            days.Remove(a.Date);
            string path=FileFor(a),line=Line(a,b,s.Key);
            Append(path,line);Append(Path.Combine(Backup,Path.GetFileName(path)),line);
            a=b;
        }
    }
    public static DateTime Min(DateTime a,DateTime b){return a<b?a:b;}
    public static DateTime Max(DateTime a,DateTime b){return a>b?a:b;}
    public static void Add(List<Span> rows,Span s,DateTime from,DateTime to){
        DateTime a=Max(from,s.A), b=Min(to,s.B);
        Span prev=rows.Count==0?null:rows[rows.Count-1];
        if(prev!=null)a=Max(a,prev.B);
        if(a>=b)return;
        if(prev!=null && prev.B==a && s.Key==prev.Key)prev.B=b;
        else rows.Add(new Span(a,b,s.Key));
    }
    sealed class DayCache {
        public long SizeA,SizeB,WriteA,WriteB;
        public List<Span> Spans;
    }
    readonly Dictionary<DateTime,DayCache> days=new Dictionary<DateTime,DayCache>();
    static IEnumerable<string> Lines(string path){
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(file,Encoding.UTF8,true)){
            string line;
            while((line=reader.ReadLine())!=null)yield return line;
        }
    }
    // Read a checkpoint without acquiring write access or running recovery.
    public Span Peek(){
        Span latest=null;
        for(int i=0;i<2;i++){
            try{
                var path=Slot(i);if(!File.Exists(path))continue;
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new BinaryReader(file)){
                    if(file.Length<=32||file.Length>16384)continue;
                    var body=reader.ReadBytes((int)file.Length-32);var tag=reader.ReadBytes(32);
                    if(!Hash(body).SequenceEqual(tag))continue;
                    var s=Parse(Encoding.UTF8.GetString(body));
                    if(s!=null&&s.Seconds<=60&&(latest==null||s.B>latest.B))latest=s;
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return latest;
    }
    List<Span> DayRows(DateTime day){
        string path=FileFor(day);
        var a=new FileInfo(path);var b=new FileInfo(Path.Combine(Backup,a.Name));
        long sizeA=a.Exists?a.Length:-1,sizeB=b.Exists?b.Length:-1;
        long timeA=a.Exists?a.LastWriteTimeUtc.Ticks:-1,timeB=b.Exists?b.LastWriteTimeUtc.Ticks:-1;
        DayCache cache;
        if(days.TryGetValue(day,out cache)&&cache.SizeA==sizeA&&cache.SizeB==sizeB&&
            cache.WriteA==timeA&&cache.WriteB==timeB)return cache.Spans;
        List<Span> daily=new List<Span>(),merged=new List<Span>();
        var next=day.AddDays(1);
        foreach(var source in new[]{a,b}){
            if(!source.Exists)continue;
            foreach(string line in Lines(source.FullName)){
                var s=Parse(line);
                if(s!=null&&s.A.Date==day&&s.B<=next)daily.Add(s);
            }
        }
        foreach(var s in daily.OrderBy(x=>x.A))Add(merged,s,day,next);
        if(days.Count>740)days.Clear();
        days[day]=new DayCache{SizeA=sizeA,SizeB=sizeB,WriteA=timeA,WriteB=timeB,Spans=merged};
        return merged;
    }
    internal IEnumerable<DateTime> Dates(DateTime from,DateTime to){
        if((to-from).TotalDays<35){
            for(var day=from.Date;day<to;day=day.AddDays(1))yield return day;
        }else{
            var available=new SortedSet<DateTime>();
            foreach(var dir in new[]{Dir,Backup}){
                if(!Directory.Exists(dir))continue;
                foreach(var file in Directory.EnumerateFiles(dir,"????-??-??.tsv")){
                    DateTime day;
                    if(DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file),"yyyy-MM-dd",CultureInfo.InvariantCulture,
                        DateTimeStyles.None,out day)&&day>=from.Date&&day<to)available.Add(day);
                }
            }
            foreach(var day in available)yield return day;
        }
    }
    public List<Span> Read(DateTime from,DateTime to,Span ongoing){
        var rows=new List<Span>();
        if(to<=from)return rows;
        foreach(var day in Dates(from,to)){
            foreach(var s in DayRows(day)){
                if(s.A>=to)break;
                if(s.B>from)Add(rows,s,from,to);
            }
        }
        if(ongoing!=null)Add(rows,ongoing,from,to);
        return rows;
    }
    public static double[] Buckets(IEnumerable<Span> rows,List<DateTime> edges){
        double[] seconds=new double[edges.Count-1];
        int i=0;
        foreach(Span s in rows){
            while(i<seconds.Length && edges[i+1]<=s.A)i++;
            for(int j=i;j<seconds.Length && edges[j]<s.B;j++){
                seconds[j]+=Math.Max(0,(Min(edges[j+1],s.B)-Max(edges[j],s.A)).TotalSeconds);
            }
        }
        return seconds;
    }
    public static void Export(string path,IEnumerable<Span> rows){
        using(var w=new StreamWriter(path,false,new UTF8Encoding(true))){
            w.WriteLine("开始时间,结束时间,进程,秒数");
            foreach(var s in rows){
                string name=s.Key.Replace("\"","\"\"");
                if("=+-@".Contains(name.TrimStart().FirstOrDefault()))name="'"+name;
                w.WriteLine(String.Format(CultureInfo.InvariantCulture,"{0:yyyy-MM-dd HH:mm:ss.fff},{1:yyyy-MM-dd HH:mm:ss.fff},\"{2}\",{3:F3}",s.A,s.B,name,s.Seconds));
            }
        }
    }
}
public class Recorder {
    public Journal Log {get;private set;}
    internal void UseJournal(Journal journal){Log=journal;}
    public Span Pending;
    public string Current;
    public bool Paused, Fault;
    public int IdleSeconds=300;
    DateTime last;
    public Recorder(Journal log){Log=log;}
    public void Flush(){
        if(Pending!=null && Pending.B>Pending.A)Log.Save(Pending);
        Pending=null;
    }
    public void Sample(DateTime t,string key,double idle,bool locked){
        try{
            if(Fault)Flush();
            if(last!=default(DateTime) && Current!=null && t>last && (t-last).TotalSeconds<=4){
                DateTime end=t;
                if(IdleSeconds>0 && idle>IdleSeconds)end=t.AddSeconds(IdleSeconds-idle);
                if(end>last){
                    if(Pending==null)Pending=new Span(last,end,Current);
                    else Pending.B=end;
                }
            }
            string next=Paused||locked||(IdleSeconds>0 && idle>=IdleSeconds)?null:key;
            if(next!=Current || (t-last).TotalSeconds>4 || t<last ||
               (Pending!=null && (Pending.Seconds>=30||Pending.A.Date!=t.Date)))Flush();
            else if(Pending!=null)Log.Checkpoint(Pending);
            Current=next; last=t; Fault=false;
        }catch(IOException){Failure();}catch(UnauthorizedAccessException){Failure();}
    }
    void Failure(){Fault=true;Current=null;last=default(DateTime);}
}
public sealed class Foreground:IDisposable {
    [StructLayout(LayoutKind.Sequential)]struct LastInput {public uint size,time;}
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("user32.dll")]static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr handle);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint rights,bool inherit,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool QueryFullProcessImageName(IntPtr h,int flags,StringBuilder text,ref int len);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    delegate void EventProc(IntPtr hook,uint type,IntPtr window,int obj,int child,uint thread,uint ms);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint lo,uint hi,IntPtr dll,EventProc fn,uint pid,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    readonly EventProc callback;
    IntPtr hook;
    readonly Recorder rec;
    internal Action<string,string,IntPtr,uint> Observed;
    public bool Locked;
    public Foreground(Recorder r){
        rec=r; callback=delegate{Tick();};
        hook=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,0);
    }
    public void Tick(){
        LastInput input=new LastInput{size=8};
        double idle=GetLastInputInfo(ref input)?unchecked((uint)Environment.TickCount-input.time)/1000.0:0;
        IntPtr desktop=OpenInputDesktop(0,false,0x100);
        bool blocked=Locked||desktop==IntPtr.Zero;
        if(desktop!=IntPtr.Zero)CloseDesktop(desktop);
        string key=null;
        if(!blocked&&!rec.Paused&&(rec.IdleSeconds==0||idle<rec.IdleSeconds)){
            IntPtr window=GetForegroundWindow();uint pid;GetWindowThreadProcessId(window,out pid);
            IntPtr p=OpenProcess(0x1000,false,pid);
            if(p!=IntPtr.Zero){
                try{
                    int size=4096;var buf=new StringBuilder(size);
                    if(QueryFullProcessImageName(p,0,buf,ref size)){
                        string path=buf.ToString();key=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                        if(key=="lockapp"||key=="logonui"||key=="screensaver"||key=="scrnsave"||key=="dwm")key=null;
                        if(String.IsNullOrWhiteSpace(key))key=null;
                        else if(Observed!=null){try{Observed(key,path,window,pid);}catch{}}
                    }
                }finally{CloseHandle(p);}
            }
        }
        rec.Sample(DateTime.Now,key,idle,blocked);
    }
    public void Dispose(){if(hook!=IntPtr.Zero)UnhookWinEvent(hook);hook=IntPtr.Zero;}
}
}

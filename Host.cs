using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.Windows.Forms;

static class Package {
    public const int Abi=1;
    public static byte[] Check(byte[] bytes,out Version v){
        if(bytes.Length<270||bytes.Length>16*1024*1024)throw new InvalidDataException();
        byte[] data=bytes.Take(bytes.Length-256).ToArray(),sig=bytes.Skip(data.Length).ToArray();
        using(var rsa=new RSACryptoServiceProvider()){
            rsa.PersistKeyInCsp=false;
            using(var sr=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("public")))
                rsa.FromXmlString(sr.ReadToEnd());
            if(!rsa.VerifyData(data,"SHA256",sig))throw new InvalidDataException("签名错误");
        }
        using(var br=new BinaryReader(new MemoryStream(data))){
            if(br.ReadString()!="ScreenTime" || br.ReadInt32()!=Abi)throw new NotSupportedException();
            v=Version.Parse(br.ReadString());
            byte[] payload=br.ReadBytes(data.Length);
            if(payload.Length==0)throw new InvalidDataException();
            return payload;
        }
    }
    public static void Put(string path,byte[] data){
        string tmp=path+".new";
        File.WriteAllBytes(tmp,data);
        if(File.Exists(path))File.Replace(tmp,path,null);
        else File.Move(tmp,path);
    }
}
#if BUILD
class Builder {
    static void Main(string[] args){
        using(var rsa=new RSACryptoServiceProvider(2048)){
            rsa.PersistKeyInCsp=false;
            if(File.Exists("signing.dat"))
                rsa.ImportCspBlob(ProtectedData.Unprotect(File.ReadAllBytes("signing.dat"),null,DataProtectionScope.CurrentUser));
            else File.WriteAllBytes("signing.dat",ProtectedData.Protect(rsa.ExportCspBlob(true),null,DataProtectionScope.CurrentUser));
            File.WriteAllText("public.txt",rsa.ToXmlString(false));
            if(args.Length>0){
                using(var ms=new MemoryStream())using(var bw=new BinaryWriter(ms)){
                    bw.Write("ScreenTime");bw.Write(Package.Abi);bw.Write(args[0]);bw.Write(File.ReadAllBytes(args[1]));
                    byte[] b=ms.ToArray();
                    byte[] package=b.Concat(rsa.SignData(b,"SHA256")).ToArray();
                    File.WriteAllBytes(args[2],package);
                    if(args.Length>3)ScreenTime.RemoteUpdate.WriteRelease(rsa,args[0],package,args[3]);
                }
            }
        }
    }
}
#elif BROWSE
// This optional window never starts a recorder or claims its mutex.
class StatsWindow {
    [STAThread]static int Main(string[] args){
        string root=AppDomain.CurrentDomain.BaseDirectory;
        string home=ScreenTime.StorageDefaults.Home;
        bool test=args.Contains("--qa");
        try{
            if(test){
                home=Path.GetFullPath(Path.Combine(root,@"..\StatsValidation"));
                Directory.CreateDirectory(home);
            }
            else if(File.Exists(Path.Combine(root,"data.path")))home=File.ReadAllText(Path.Combine(root,"data.path")).Trim();
            Version ver;
            byte[] payload=Package.Check(File.ReadAllBytes(Path.Combine(root,"app.st")),out ver);
            var entry=Assembly.Load(payload).GetType("ScreenTime.Desk").GetMethod("Browse");
            entry.Invoke(null,new object[]{home,ver.ToString(),test});return 0;
        }catch(Exception e){
            if(test && Directory.Exists(home))File.WriteAllText(Path.Combine(home,"viewer-error.txt"),e.ToString());
            return 1;
        }
    }
}
#elif INSTALL
class Setup {
    static byte[] Resource(string name){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using(var ms=new MemoryStream()){s.CopyTo(ms);return ms.ToArray();}
    }
    [STAThread]static int Main(string[] args){
        bool test=args.Contains("--qa"),silent=test||args.Contains("--silent");
        try{
            string root=test?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Installed"):
              Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","ScreenTime");
            string app=Path.Combine(root,"app.st"), exe=Path.Combine(root,"ScreenTime.exe");
            Version v,old;byte[] data=Resource("app");Package.Check(data,out v);
            if(File.Exists(app)){
                try{Package.Check(File.ReadAllBytes(app),out old);}
                catch(NotSupportedException){old=new Version(0,0);}
                if(old>v)throw new InvalidOperationException("已安装更新版本");
            }
            Directory.CreateDirectory(root);
            Package.Put(exe,Resource("host"));Package.Put(app,data);
            Package.Put(Path.Combine(root,"ScreenTime.Stats.exe"),Resource("stats"));
            if(!test){
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic link=shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"拾时 ScreenTime.lnk"));
                link.TargetPath=exe;link.Arguments="--open";link.WorkingDirectory=root;link.Save();
                if(!File.Exists(Path.Combine(root,"storage.local")) && !File.Exists(Path.Combine(root,"storage.recovery"))){
                    string feed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenTime","Updates");
                    Directory.CreateDirectory(feed);
                    string patch=Path.Combine(feed,"latest.st");
                    if(!File.Exists(patch))Package.Put(patch,data);
                    else{
                        Version staged;
                        try{Package.Check(File.ReadAllBytes(patch),out staged);}catch{staged=new Version(0,0);}
                        if(staged<=v)Package.Put(patch,data);
                    }
                }
                if(!silent)Process.Start(new ProcessStartInfo(exe,"--tray"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
            }
            return 0;
        }catch(Exception e){if(!silent)MessageBox.Show("安装未完成。请先从托盘退出拾时。\n"+e.Message,"拾时 ScreenTime");return 1;}
    }
}
#else
class Host {
    static string root=AppDomain.CurrentDomain.BaseDirectory;
    static string app=Path.Combine(root,"app.st");
    static string home=ScreenTime.StorageDefaults.Home;
    static Version version;
    static string feedRoot=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenTime");
    static string Update(bool apply){
        try{
            string file=Path.Combine(feedRoot,"Updates","latest.st");
            if(!File.Exists(file))return "本机更新目录中没有可用的更新包。";
            byte[] bytes=File.ReadAllBytes(file);Version next;Package.Check(bytes,out next);
            if(next<=version)return "已是当前版本  "+version;
            if(!apply)return "+"+next;
            Package.Put(app,bytes);
            return "OK";
        }catch(NotSupportedException){return "启动器不兼容，请使用完整安装包。";}
        catch(Exception){return "更新包读取、签名校验或写入失败，已保留原版本。";}
    }
    static void Start(string args){
        Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,args){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden});
    }
    [STAThread]static int Main(string[] args){
        bool qa=args.Contains("--qa");
        if(qa)feedRoot=home=Path.GetFullPath(Path.Combine(root,@"..\Sandbox"));
        string id=qa?"ScreenTimeQA"+root.GetHashCode():"ShishiScreenTime";
        bool restart=false;
        try{
            if(!qa&&File.Exists(Path.Combine(root,"data.path")))home=File.ReadAllText(Path.Combine(root,"data.path")).Trim();
            using(var mutex=new Mutex(false,@"Local\"+id))
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\"+id+"Open")){
                bool own=false;
                try{own=mutex.WaitOne(0);}catch(AbandonedMutexException){own=true;}
                if(!own){if(!qa&&args.Contains("--open")&&!args.Contains("--tray"))signal.Set();return 0;}
                try{
                    byte[] payload=Package.Check(File.ReadAllBytes(app),out version);
                    if(qa){
                        Directory.CreateDirectory(home);
                        File.AppendAllText(Path.Combine(home,"boots.txt"),version.ToString()+Environment.NewLine);
                        if(args.Contains("--upgrade")){
                            if(!Update(false).StartsWith("+")||Update(true)!="OK")throw new Exception("upgrade failed");
                            restart=true;
                        }
                        if(args.Contains("--tamper")&&Update(false).StartsWith("+"))throw new Exception("accepted invalid update");
                    }
                    if(!restart){
                        var run=Assembly.Load(payload).GetType("ScreenTime.Desk").GetMethod("Run");
                        restart=(bool)run.Invoke(null,new object[]{home,version.ToString(),args,signal,new Func<bool,string>(Update)});
                    }
                }finally{mutex.ReleaseMutex();}
            }
            if(restart)Start(qa?"--qa --restarted":"--tray");
            return 0;
        }catch(Exception ex){
            if(qa){try{File.WriteAllText(Path.Combine(home,"error.txt"),ex.ToString());}catch{}}
            else try{if(Directory.Exists(home))File.WriteAllText(Path.Combine(home,"startup-error.log"),DateTime.Now+" "+ex.GetBaseException().GetType().Name);}catch{}
            return 1;
        }
    }
}
#endif

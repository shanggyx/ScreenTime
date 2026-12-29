using System;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Text;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Reflection;
using System.Web.Script.Serialization;

namespace ScreenTime {
public sealed class ReleaseEntry {
    public string version {get;set;}
    public string title {get;set;}
    public string[] features {get;set;}
    public string[] fixes {get;set;}
    public static ReleaseEntry[] All(){
        using(var s=typeof(ReleaseEntry).Assembly.GetManifestResourceStream("releases"))
        using(var r=new StreamReader(s,Encoding.UTF8,true))
            return new JavaScriptSerializer().Deserialize<ReleaseEntry[]>(r.ReadToEnd());
    }
}
public sealed class Manifest {
    public string product {get;set;}
    public string version {get;set;}
    public int abi {get;set;}
    public string asset {get;set;}
    public string sha256 {get;set;}
    public int size {get;set;}
    public string notes {get;set;}
    public string signature {get;set;}
    public byte[] Canonical(){
        return Encoding.UTF8.GetBytes(String.Join("\n",new[]{product,version,abi.ToString(CultureInfo.InvariantCulture),
            asset,sha256,size.ToString(CultureInfo.InvariantCulture),notes}));
    }
    public ReleaseEntry Entry(){
        var item=new JavaScriptSerializer().Deserialize<ReleaseEntry>(Encoding.UTF8.GetString(Convert.FromBase64String(notes)));
        if(item==null||item.version!=version||String.IsNullOrWhiteSpace(item.title)||item.features==null||item.fixes==null)
            throw new InvalidDataException();
        return item;
    }
}
public static class RemoteUpdate {
    const string Project="https://github.com/shanggyx/ScreenTime/releases/";
    public const string Source=Project+"latest/download/latest.json";
    public static string Digest(byte[] data){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
    }
    public static string FileName(string v){return "ScreenTime-Update-"+v+"-x64.st";}
#if BUILD
    public static void WriteRelease(RSACryptoServiceProvider key,string version,byte[] bytes,string history){
        var ser=new JavaScriptSerializer();
        var entry=ser.Deserialize<ReleaseEntry[]>(File.ReadAllText(history)).FirstOrDefault(n=>n.version==version);
        if(entry==null)throw new InvalidOperationException("Add this version to releases.json before publishing.");
        var doc=new Manifest{product="ScreenTime",version=version,abi=1,asset=FileName(version),size=bytes.Length,
            sha256=Digest(bytes),notes=Convert.ToBase64String(Encoding.UTF8.GetBytes(ser.Serialize(entry)))};
        doc.signature=Convert.ToBase64String(key.SignData(doc.Canonical(),"SHA256"));
        File.WriteAllText("latest.json",ser.Serialize(doc),new UTF8Encoding(false));
        File.WriteAllBytes(doc.asset,bytes);
    }
#else
    static bool Verify(byte[] raw,byte[] signature){
        using(var rsa=new RSACryptoServiceProvider()){
            rsa.PersistKeyInCsp=false;
            using(var sr=new StreamReader(Assembly.GetEntryAssembly().GetManifestResourceStream("public")))
                rsa.FromXmlString(sr.ReadToEnd());
            return rsa.VerifyData(raw,"SHA256",signature);
        }
    }
    public static Manifest Read(byte[] manifest){
        if(manifest==null||manifest.Length<128||manifest.Length>131072)throw new InvalidDataException();
        Manifest doc;
        try{
            doc=new JavaScriptSerializer{MaxJsonLength=131072,RecursionLimit=8}.Deserialize<Manifest>(Encoding.UTF8.GetString(manifest));
            Version parsed;
            if(doc==null || doc.product!="ScreenTime" || !Version.TryParse(doc.version,out parsed) ||
                parsed.ToString()!=doc.version || doc.asset!=FileName(doc.version) || doc.size<=256 ||
                doc.size>16*1024*1024 || doc.sha256==null || doc.sha256.Length!=64 ||
                !Verify(doc.Canonical(),Convert.FromBase64String(doc.signature)))throw new InvalidDataException();
            doc.Entry();
        }catch(Exception ex){throw new InvalidDataException("Invalid signed release manifest.",ex);}
        if(doc.abi!=1)throw new NotSupportedException();
        return doc;
    }
    public static void VerifyPayload(Manifest doc,byte[] data){
        if(data.Length!=doc.size||Digest(data)!=doc.sha256||data.Length<257)throw new InvalidDataException();
        var body=data.Take(data.Length-256).ToArray();var sig=data.Skip(body.Length).ToArray();
        if(!Verify(body,sig))throw new InvalidDataException();
        using(var br=new BinaryReader(new MemoryStream(body))){
            if(br.ReadString()!="ScreenTime"||br.ReadInt32()!=doc.abi||br.ReadString()!=doc.version)throw new InvalidDataException();
        }
    }
    static byte[] Fetch(string url,int limit){
        Uri uri=new Uri(url);
        for(int redirect=0;redirect<6;redirect++){
            if(uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo!=""||
                !(uri.Host=="github.com"||uri.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Unexpected download origin");
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent="ScreenTime-Windows/1.0";
            req.Method="GET";req.Timeout=15000;req.ReadWriteTimeout=15000;
            req.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            req.AllowAutoRedirect=false;req.UseDefaultCredentials=false;
            using(var res=(HttpWebResponse)req.GetResponse()){
                int status=(int)res.StatusCode;
                if(status>=300&&status<400){
                    string location=res.Headers["Location"];
                    if(String.IsNullOrEmpty(location))throw new InvalidDataException();
                    uri=new Uri(uri,location);continue;
                }
                if(status!=200||res.ContentLength>limit)throw new InvalidDataException();
                using(var input=res.GetResponseStream())
                using(var ms=new MemoryStream()){
                    var buffer=new byte[16384];int n;
                    while((n=input.Read(buffer,0,buffer.Length))>0){
                        if(ms.Length+n>limit)throw new InvalidDataException();
                        ms.Write(buffer,0,n);
                    }
                    return ms.ToArray();
                }
            }
        }
        throw new WebException("Too many redirects");
    }
    public static Manifest Check(){
        System.Net.ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        return Read(Fetch(Source,131072));
    }
    public static void Stage(Manifest offered,string current,string feed,Action checkFolder=null){
        if(Version.Parse(offered.version)<=Version.Parse(current))throw new InvalidOperationException();
        var confirmed=Check();
        if(confirmed.version!=offered.version || confirmed.signature!=offered.signature)throw new InvalidOperationException();
        var data=Fetch(Project+"download/v"+confirmed.version+"/"+confirmed.asset,confirmed.size);
        if(checkFolder==null)Directory.CreateDirectory(Path.GetDirectoryName(feed));
        else checkFolder();
        WriteVerified(confirmed,data,feed);
    }
    internal static void ApplyCached(Manifest offered,string current,string feed,string program){
        var confirmed=Read(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(offered)));
        if(Version.Parse(confirmed.version)<=Version.Parse(current))throw new InvalidOperationException();
        if(new FileInfo(feed).Length!=confirmed.size)throw new InvalidDataException();
        LocalFolders.Plain(feed);
        string app=Path.Combine(program,"app.st");
        LocalFolders.Plain(app);
        WriteVerified(confirmed,File.ReadAllBytes(feed),app);
    }
    static void WriteVerified(Manifest confirmed,byte[] data,string feed){
        VerifyPayload(confirmed,data);
        string tmp=feed+"."+Guid.NewGuid().ToString("N")+".new";
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                f.Write(data,0,data.Length);f.Flush(true);
            }
            VerifyPayload(confirmed,File.ReadAllBytes(tmp));
            if(File.Exists(feed))File.Replace(tmp,feed,null);else File.Move(tmp,feed);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
#endif
}
}

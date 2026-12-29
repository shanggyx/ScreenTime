using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;

namespace ScreenTime {
public partial class Desk {
    bool checking,autoCheck;
    DateTime nextCheck=DateTime.MinValue;
    Manifest offer;
    bool Online {get{return !qa || qaScenario=="online";}}
    string SchedulePath {get{return Path.Combine(Profile,"update-preferences.txt");}}
    string CachedPackage {get{return locations.Package;}}
    void LoadSchedule(){
        try{
            if(!File.Exists(SchedulePath))return;
            string[] lines=File.ReadAllLines(SchedulePath);
            long stamp;
            autoCheck=lines.Length>0 && lines[0]=="enabled";
            if(lines.Length>1 && long.TryParse(lines[1],out stamp)){
                var next=new DateTime(stamp,DateTimeKind.Utc);
                if(next<=DateTime.UtcNow.AddHours(6))nextCheck=next;
            }
        }catch{autoCheck=false;}
    }
    bool SaveSchedule(){
        if(offline||storageBusy||browsing)return false;
        try{
            locations.Require(0);File.WriteAllLines(SchedulePath,new[]{autoCheck?"enabled":"manual",nextCheck.Ticks.ToString()});
            return true;
        }catch{return false;}
    }
    void ToggleSchedule(){
        if(BlockMigrationInput()||browsing||storageBusy)return;
        autoCheck=!autoCheck;
        if(!SaveSchedule()){autoCheck=!autoCheck;notice="检查偏好未能保存，请检查数据盘。";}
        Refresh(false);
    }
    void MaybeCheck(){
        if(qa||browsing||!autoCheck||offline||quitting||checking||updating||storageBusy||MigrationLocked||DateTime.UtcNow<nextCheck)return;
        CheckUpdate();
    }
    void RedrawVersions(){
        if(!quitting){if(page>=3)Refresh(false);else UpdateToolbar();}
    }
    static string UpdateError(Exception ex,bool install){
        if(ex is MoveProblem)return "增量包缓存不可用，请检查原磁盘和目录权限。记录位置不会改变。";
        if(ex is WebException)return "无法从 GitHub 获取更新，请检查网络后重试。";
        if(ex is NotSupportedException)return "启动器需要升级，请从 GitHub Releases 下载完整安装包。";
        if(ex is InvalidDataException || ex is System.Security.Cryptography.CryptographicException)return "签名或完整性校验失败，已保留当前版本。";
        if(ex is InvalidOperationException)return "远端版本已变化，请重新检查。";
        return install?"更新未能完成，请检查磁盘和网络后重试。":"未能完成 GitHub 检查，请稍后重试。";
    }
    async void CheckUpdate(){
        if(BlockMigrationInput()||checking||updating||storageBusy)return;
        checking=true;offer=null;available="";checkedAt="";update="";
        RedrawVersions();
        try{
            if(Online){
                var doc=await Task.Run(()=>RemoteUpdate.Check());
                if(Version.Parse(doc.version)>Version.Parse(version)){offer=doc;available=doc.version;}
                else update=doc.version==version?"GitHub 已是最新版本":"当前版本高于 GitHub 的最新发布。";
            }else{
                string mock=check(false);
                available=mock.StartsWith("+")?mock.Substring(1):"";
                update=mock.StartsWith("已是")?"GitHub 已是最新版本":available==""?mock:"";
            }
            checkedAt=Date(Clock,"HH:mm:ss")+" 检查";
        }catch(Exception ex){update=UpdateError(ex,false);}
        finally{
            checking=false;
            nextCheck=DateTime.UtcNow.AddHours(6);
            if(autoCheck && !browsing)SaveSchedule();
            RedrawVersions();
        }
    }
    async void InstallUpdate(){
        if(BlockMigrationInput()||checking||updating||browsing||storageBusy||available=="")return;
        string expected=available;
        int origin=page;
        updating=true;RedrawVersions();
        try{
            bool applied=false;
            if(Online){
                var chosen=offer;
                if(chosen==null||chosen.version!=expected)throw new InvalidOperationException();
                if(!mapReadable||!storage.Read().Same(locations))throw new MoveProblem("缓存配置不可用。");
                string path=CachedPackage;
                var target=locations.Copy();
                bool custom=target.Marks[2]!="";
                await Task.Run(()=>{
                    target.Validate(2);
                    RemoteUpdate.Stage(chosen,version,path,custom?(Action)(()=>target.Validate(2)):null);
                    if(custom){
                        target.Validate(2);
                        RemoteUpdate.ApplyCached(chosen,version,path,AppDomain.CurrentDomain.BaseDirectory);
                    }
                });
                applied=custom;
            }else if(check(false)!="+"+expected)throw new InvalidOperationException();
            // Older launchers only know the default cache. A custom cache is
            // authenticated by the same embedded key, then verified again at boot.
            string result=applied?"OK":check(true);
            if(result!="OK"){update=result;return;}
            RequestReturn(expected,origin);
            reboot=true;
            if(qa && win==null)return;
            Quit();
        }catch(Exception ex){update=UpdateError(ex,true);}
        finally{
            if(!reboot){available="";offer=null;checkedAt="";updating=false;RedrawVersions();}
        }
    }
    FrameworkElement VersionPanel(){
        var panel=Stack();panel.Children.Add(UpdateCard());
        if(!browsing){
            var option=SettingSwitch(autoCheck,"每 6 小时自动检查 GitHub 更新",ToggleSchedule);
            var row=Pair(Entry("每 6 小时自动检查","由托盘主程序查询 GitHub，只提示新版本，不自动安装。"),option);
            panel.Children.Add(Margin(Box(row,White,12,16),0,12));
        }
        return panel;
    }
    static void NotesGroup(StackPanel panel,string label,string[] lines,string shade,string fill){
        if(lines==null||lines.Length==0)return;
        var g=Cols(57,0);
        var mark=Box(Strong(label,12,shade),fill,6,0,false);
        mark.HorizontalAlignment=H.Left;mark.VerticalAlignment=V.Top;
        mark.Padding=new Thickness(8,3,8,3);Put(g,mark,0);
        var text=Stack();
        for(int i=0;i<lines.Length;i++){
            var note=Note(lines[i],"#44454A");note.FontSize=14;note.LineHeight=22;
            text.Children.Add(Margin(note,0,i==0?0:6));
        }
        Put(g,text,1);panel.Children.Add(Margin(g,0,12));
    }
    static FrameworkElement ReleaseBlock(ReleaseEntry entry,string state){
        var card=Stack();var meta=Stack(true);
        meta.Children.Add(Strong("v"+entry.version,16,Accent));
        if(state!=""){
            var badge=Box(Strong(state,12,Green),"#E7F4ED",6,0,false);
            badge.Padding=new Thickness(8,3,8,3);meta.Children.Add(Margin(badge,10));
        }
        var title=Cols(-1,0);Put(title,meta,0);Put(title,Margin(Strong(entry.title,16),14),1);
        card.Children.Add(title);
        NotesGroup(card,"新增",entry.features,"#3763A2","#EAF1FD");
        NotesGroup(card,"修复",entry.fixes,Green,"#E7F4ED");
        return Margin(Box(card,White,12,20),0,13);
    }
    void ReleaseHistory(StackPanel body){
        body.Children.Add(VersionPanel());
        if(offer!=null)body.Children.Add(ReleaseBlock(offer.Entry(),"可更新"));
        foreach(var entry in ReleaseEntry.All())body.Children.Add(ReleaseBlock(entry,entry.version==version?"当前版本":""));
    }
}
}

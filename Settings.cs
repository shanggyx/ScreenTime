using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;
using FilePath=System.IO.Path;

namespace ScreenTime {
public partial class Desk {
    const string Accent="#C74818", Secondary="#686970", Dark="#252629";
    const string DownloadIcon="M12 3V15 M7 10L12 15L17 10 M4 15V20H20V15";
    const string StorageIcon="M3 15L6 5H18L21 15V20H3Z M3 14H21 M16 17H18";
    const string PreferencesIcon="M5 4V9 M5 14V20 M12 4V14 M12 19V20 M19 4V6 M19 11V20 M2 9H8V13H2Z M9 14H15V18H9Z M16 6H22V10H16Z";
    bool pathsVisible,updating;
    Button updateAction;
    string checkedAt="",available="";
    static TextBlock Strong(string text,double size=15,string color=Dark){
        var t=Txt(text,size,color,true);t.FontWeight=FontWeights.Bold;return t;
    }
    static TextBlock Note(string text,string color=Secondary){
        var t=Txt(text,13,color);t.TextTrimming=TextTrimming.None;t.TextWrapping=TextWrapping.Wrap;
        t.LineHeight=20;t.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;return t;
    }
    static FrameworkElement SettingTitle(string icon,string title){
        var row=Stack(true);row.Children.Add(Icon(icon,Orange,20));row.Children.Add(Margin(Strong(title,17),10));
        return row;
    }
    static StackPanel Entry(string label,string hint){
        var panel=Stack();panel.VerticalAlignment=V.Center;
        panel.Children.Add(Strong(label));
        panel.Children.Add(Margin(Note(hint),0,5,16));return panel;
    }
    Button AccentButton(string label,Action action){
        var b=Btn(label,action,Accent,White,38,18);b.FontWeight=FontWeights.Bold;b.MinWidth=112;
        b.Template=primaryTemplate??(primaryTemplate=PrimaryTemplate());
        return b;
    }
    static ControlTemplate primaryTemplate;
    static ControlTemplate PrimaryTemplate(){
        var shape=new FrameworkElementFactory(typeof(Border));
        shape.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
        shape.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        shape.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(FrameworkElement.HorizontalAlignmentProperty,H.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty,V.Center);shape.AppendChild(content);
        var style=new ControlTemplate(typeof(Button)){VisualTree=shape};
        var hover=new Trigger{Property=Button.IsMouseOverProperty,Value=true};
        hover.Setters.Add(new Setter(Control.BackgroundProperty,C("#A93912")));style.Triggers.Add(hover);
        var press=new Trigger{Property=Button.IsPressedProperty,Value=true};
        press.Setters.Add(new Setter(Control.BackgroundProperty,C("#882F12")));style.Triggers.Add(press);
        return style;
    }
    FrameworkElement UpdateCard(){
        var grid=Cols(58,0,-1);
        var emblem=Box(Icon(icons[2],White,32),Orange,13,7,false);emblem.Width=emblem.Height=46;
        emblem.HorizontalAlignment=H.Left;emblem.VerticalAlignment=V.Center;Put(grid,emblem,0);
        var stack=Stack();stack.VerticalAlignment=V.Center;
        var title=Stack(true);title.Children.Add(Strong("软件更新",18));
        var tag=Box(Strong("v"+version,12.5,Accent),"#FFF0E6",6,0,false);
        tag.Padding=new Thickness(8,2,8,3);title.Children.Add(Margin(tag,10));
        stack.Children.Add(title);
        string message=update;
        string shade=Secondary;
        if(checking||updating){
            message=checking?"正在向 GitHub 查询最新正式版…":"正在下载并校验增量包…";
            updateAction=AccentButton(checking?"检查中…":"安装中…",()=>{});
        }else if(available!=""){
            message="发现 v"+available+"，签名已验证。"+(browsing?"请到主程序中确认安装。":"安装后将回到此页，保留记录和偏好。");
            shade=Green;
            updateAction=browsing?AccentButton("打开主程序",OpenRecorder):AccentButton("安装 v"+available+" 并重启",InstallUpdate);
        }else{
            if(message=="")message="从 GitHub Releases 检查正式版，验证签名后再安装。";
            if(checkedAt!="")message+="  ·  "+checkedAt;
            if(update.StartsWith("GitHub 已是")||update.StartsWith("已更新")||update.StartsWith("当前版本高于"))shade=Green;
            else if(update!="")shade=Accent;
            updateAction=AccentButton("检查更新",CheckUpdate);
        }
        stack.Children.Add(Margin(Note(message,shade),0,6,16));
        Put(grid,stack,1);updateAction.IsEnabled=!updating&&!checking&&!storageBusy;Put(grid,updateAction,2);
        return Box(grid,White,14,22);
    }
    void OpenRecorder(){
        if(qa)return;
        try{
            string path=FilePath.Combine(AppDomain.CurrentDomain.BaseDirectory,"ScreenTime.exe");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path,"--open"){UseShellExecute=false,CreateNoWindow=true});
        }catch{notice="无法打开主程序，请检查安装目录。";Refresh(false);}
    }
    FrameworkElement IdleOptions(){
        var buttons=Stack(true);
        foreach(int value in new[]{60,180,300,600,900,0}){
            int i=value;bool on=rec.IdleSeconds==i;
            var button=Btn(i==0?"不排除":i/60+" 分钟",()=>{
                if(browsing||storageBusy||offline)return;
                rec.IdleSeconds=i;SaveConfig();Refresh(false);
            },on?White:"Transparent",on?Accent:"#55565C",32,13);
            if(on){
                button.FontWeight=FontWeights.Bold;
                button.BorderThickness=new Thickness(1);button.BorderBrush=C("#F5BA9C");
            }
            buttons.Children.Add(Margin(button,1,0,1));
        }
        var group=Box(buttons,"#F3F3F1",10,4,false);
        group.HorizontalAlignment=H.Left;return group;
    }
    FrameworkElement RecordingCard(){
        var panel=Stack();
        panel.Children.Add(SettingTitle(PreferencesIcon,"记录偏好"));
        var start=Entry("登录后自动启动","登录 Windows 后静默运行，关闭主窗口后仍在托盘记录。");
        panel.Children.Add(Margin(Pair(start,StartupSwitch(Startup())),0,19));
        panel.Children.Add(Margin(Rule(),0,15,0,15));
        if(browsing){
            string current=rec.IdleSeconds==0?"不排除空闲":"空闲 "+rec.IdleSeconds/60+" 分钟后暂停";
            panel.Children.Add(Pair(Entry("空闲计时","如需修改，请在托盘主程序中设置。"),Strong(current,14,Accent)));
        }else{
            panel.Children.Add(Strong("空闲多久后暂停计时"));
            panel.Children.Add(Margin(IdleOptions(),0,11,0,8));
            panel.Children.Add(Note("无键鼠操作达到所选时长后暂停。看长视频可选「不排除」，锁屏和睡眠期间仍会停计。"));
        }
        panel.Children.Add(Margin(Rule(),0,15,0,15));
        var sample=Btn(demo?"返回真实统计":"查看示例",()=>{demo=!demo;range=Period.Day;follow=true;Navigate(0);},White,Ink,34,14,true);
        panel.Children.Add(Pair(Entry("示例数据","预览图表和时间线，不会把示例写入使用记录。"),sample));
        return Box(panel,White,14,22);
    }
    static FrameworkElement PathLine(string name,string path){
        var row=Cols(95,0);
        Put(row,Strong(name,13),0);
        var field=new TextBox{Text=path,IsReadOnly=true,Background=Brushes.Transparent,BorderThickness=new Thickness(0),
            FontSize=13,TextWrapping=TextWrapping.Wrap,Foreground=C(Secondary),VerticalContentAlignment=V.Center,Padding=new Thickness(0)};
        Put(row,field,1);return Margin(row,0,8);
    }
    FrameworkElement LocalCard(){
        var panel=Stack();
        var arrow=Stack(true);arrow.Children.Add(Strong(pathsVisible?"收起路径":"查看路径",13,Secondary));
        arrow.Children.Add(Margin(Icon(pathsVisible?"M6 15L12 9L18 15":"M6 9L12 15L18 9",Secondary,17),5));
        var tools=Stack(true);
        if(movePaths==null && !storageBusy){
            tools.Children.Add(Btn(arrow,()=>{pathsVisible=!pathsVisible;RefreshStorage(pathsVisible);},"Transparent",Ink,30,6));
            if(!browsing && mapReadable){
                var change=Btn("更改位置",EditStorage,Pale,Accent,32,13);
                change.FontWeight=FontWeights.SemiBold;
                tools.Children.Add(Margin(change,10));
            }
        }
        panel.Children.Add(Pair(SettingTitle(StorageIcon,"数据与隐私"),tools));
        // Both phrases share the same text baseline, including at fractional Windows scaling.
        var meta=Cols(15,0);meta.Name="LocalStatus";
        var dot=new Ellipse{Width=7,Height=7,Fill=C(Green),HorizontalAlignment=H.Left,VerticalAlignment=V.Center};
        Put(meta,Margin(dot,0,2),0);
        var status=new TextBlock{FontSize=13.5,Foreground=C(Secondary),VerticalAlignment=V.Center};
        status.Inlines.Add(new System.Windows.Documents.Run("仅保存在本机"){FontWeight=FontWeights.Bold,Foreground=C(Green)});
        status.Inlines.Add(new System.Windows.Documents.Run("　活动时约每秒保存一次恢复点"));
        Put(meta,status,1);
        panel.Children.Add(Margin(meta,0,13,0,5));
        panel.Children.Add(Note("记录进程名和起止时间，在本机缓存应用图标。不保存程序路径、窗口标题、网址或输入内容。"));
        if(storageBusy){
            if(!MigrationLocked)panel.Children.Add(Margin(StorageProgress(),0,16));
        }
        else if(movePaths!=null)panel.Children.Add(Margin(StorageEditor(),0,16));
        else{
            if(moveNotice!="")panel.Children.Add(Margin(Note(moveNotice,moveError?Accent:Green),0,10));
            if(pathsVisible && mapReadable){
                var list=Stack();list.Children.Add(PathLine("使用记录",locations.Data));
                list.Children.Add(PathLine("恢复与备份",locations.Backups));
                list.Children.Add(PathLine("增量包缓存",CachedPackage));
                list.Children.Add(PathLine("GitHub 更新源",RemoteUpdate.Source));
                var paths=Box(list,Bg,9,0,false);paths.Padding=new Thickness(16,4,16,13);
                panel.Children.Add(Margin(paths,0,15));
                if(browsing)panel.Children.Add(Margin(Pair(Note("请在托盘主程序中更改存储位置。"),Btn("打开主程序",OpenRecorder,White,Ink,32,12,true)),0,12));
                else panel.Children.Add(Margin(Note(QuotaHint(),Secondary),0,12));
            }
            if(!mapReadable)panel.Children.Add(Margin(Note("无法读取本机存储配置，未创建新的数据目录。请检查安装目录和登录账户。",Accent),0,8));
        }
        return Box(panel,White,14,22);
    }
    void Settings(StackPanel body){
        var versionPanel=VersionPanel();versionPanel.IsEnabled=!storageBusy;
        var recording=RecordingCard();recording.IsEnabled=!storageBusy;
        body.Children.Add(versionPanel);
        body.Children.Add(Margin(recording,0,15));
        body.Children.Add(Margin(LocalCard(),0,15));
    }
}
}

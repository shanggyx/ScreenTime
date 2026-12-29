using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;

namespace ScreenTime {
public partial class Desk {
    const string Tint="#FCEBE4",Mark="#CC501C",ToolInk="#565854";
    const string SearchIcon="M17 10.5A6.5 6.5 0 1 1 4 10.5A6.5 6.5 0 1 1 17 10.5 M15.5 15.5L21 21";
    const string BellIcon="M6 9A6 6 0 0 1 18 9C18 15 21 15 21 17H3C3 15 6 15 6 9 M10 20Q12 23 14 20";
    const string LocalIcon="M3 13L6 6H18L21 13V19H3Z M3 13H21 M6 16H7 M10 16H11";
    Grid tools;
    Border searchHost,controlGroup,bellDot,flyout;
    Button backButton,nextButton,bellButton,profileButton;
    TextBlock hint,username;
    double userTextWidth;
    TextBox searchField;
    StackPanel panelItems;
    ScrollViewer panelScroll;
    FrameworkElement bodyPanel;
    enum PanelKind { None, Search, Messages, User }
    PanelKind activePanel;
    string LocalName {get{return qa?"Local":String.IsNullOrWhiteSpace(Environment.UserName)?"本机用户":Environment.UserName;}}
    FrameworkElement Brand(){
        var group=Stack(true);group.VerticalAlignment=V.Center;
        var stamp=Box(Icon("M12 2A10 10 0 1 1 11.99 2 M12 6V12L16 14",White,24),Orange,9,5,false);
        stamp.Background=new LinearGradientBrush(Color.FromRgb(255,146,54),Color.FromRgb(234,78,19),80);
        group.Children.Add(stamp);
        group.Children.Add(Margin(Strong("拾时",20,Ink),9));
        group.Children.Add(Margin(Txt("ScreenTime",16,"#99978F",true),6,1));
        var brand=Box(Margin(group,26,7),SidebarFill,0,0);brand.BorderThickness=new Thickness(0,0,1,0);
        return brand;
    }
    static Border KeysHint(string keys){
        var tag=Box(Txt(keys,11,"#93938F"),White,4,0);
        tag.Padding=new Thickness(5,1,5,1);tag.VerticalAlignment=V.Center;return tag;
    }
    Button Tool(object content,string label,Action action,double width,double height){
        var b=new Button{Content=content,Width=width,Height=height,VerticalAlignment=V.Center,Style=WindowButtonStyle(false)};
        b.Click+=delegate{if(!BlockMigrationInput())action();};
        SetControlName(b,label);WindowChrome.SetIsHitTestVisibleInChrome(b,true);
        return b;
    }
    FrameworkElement Toolbar(){
        tools=Cols(-1,-1,0,-1,-1,-1);
        var arrows=Stack(true);arrows.VerticalAlignment=V.Center;
        backButton=Tool(Icon("M20 12H4 M11 5L4 12L11 19",ToolInk,17),"返回 (Alt + ←)",()=>Travel(false),31,30);
        nextButton=Tool(Icon("M4 12H20 M13 5L20 12L13 19",ToolInk,17),"前进 (Alt + →)",()=>Travel(true),31,30);
        arrows.Children.Add(backButton);arrows.Children.Add(Margin(nextButton,3));Put(tools,arrows,0);
        var search=Cols(23,0,-1);
        var glass=Icon(SearchIcon,"#8A8A86",17);glass.HorizontalAlignment=H.Left;Put(search,glass,0);
        var container=new Grid();
        searchField=new TextBox{BorderThickness=new Thickness(0),Background=Brushes.Transparent,
            VerticalContentAlignment=V.Center,FontSize=13,MaxLength=180,Padding=new Thickness(0),Foreground=C(Ink)};
        AutomationProperties.SetName(searchField,"搜索所有记录");
        hint=Txt("搜索所有记录",13,"#8A8A86");hint.IsHitTestVisible=false;
        container.Children.Add(searchField);container.Children.Add(Margin(hint,2));
        Put(search,container,1);Put(search,KeysHint("Ctrl + K"),2);
        searchHost=Box(search,"#F8F8F7",8,0);searchHost.Height=34;searchHost.VerticalAlignment=V.Center;
        searchHost.Padding=new Thickness(11,0,11,0);searchHost.Cursor=Cursors.IBeam;
        WindowChrome.SetIsHitTestVisibleInChrome(searchHost,true);Put(tools,searchHost,1);
        searchHost.PreviewMouseDown+=delegate{OpenSearch();};
        searchField.GotKeyboardFocus+=delegate{OpenSearch();};
        searchField.TextChanged+=delegate{
            hint.Visibility=searchField.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            if(activePanel==PanelKind.Search)RenderSearch();
        };
        var bell=new Grid();
        bell.Children.Add(Icon(BellIcon,Muted,18));
        bellDot=Box(null,Orange,4,0,false);bellDot.Width=bellDot.Height=7;
        bellDot.HorizontalAlignment=H.Right;bellDot.VerticalAlignment=V.Top;bell.Children.Add(bellDot);
        bellButton=Tool(bell,"通知",()=>TogglePanel(PanelKind.Messages),34,34);
        Put(tools,Margin(bellButton,4,0,4),3);
        var person=Cols(-1,0,-1);
        var initial=Strong(System.Globalization.StringInfo.GetNextTextElement(LocalName).ToUpperInvariant(),14,Mark);
        initial.HorizontalAlignment=H.Center;
        var avatar=Box(initial,Tint,14,0,false);avatar.Height=avatar.Width=28;Put(person,avatar,0);
        username=Txt(LocalName,13,"#565651");
        username.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        userTextWidth=Math.Ceiling(username.DesiredSize.Width)+2;
        Put(person,Margin(username,7,0,5),1);
        Put(person,Icon("M6 9L12 15L18 9","#93928D",13),2);
        profileButton=Tool(person,"本机用户 · "+LocalName,()=>TogglePanel(PanelKind.User),116,34);
        Put(tools,profileButton,4);
        controlGroup=WindowControls();Put(tools,controlGroup,5);
        var strip=Box(tools,White,0,0);strip.BorderThickness=new Thickness(0,0,0,1);
        return strip;
    }
    void FitToolbar(){
        bool compact=frame.ActualWidth>0 && frame.ActualWidth<=1120;
        tools.Margin=new Thickness(compact?20:32,0,14,0);
        searchHost.Width=compact?200:262;
        searchHost.Margin=new Thickness(compact?8:14,0,0,0);
        profileButton.Margin=new Thickness(compact?4:12,0,0,0);
        username.Width=Math.Max(compact?38:49,Math.Min(userTextWidth,compact?58:83));
        profileButton.Width=username.Width+67;
        controlGroup.Margin=new Thickness(compact?6:14,0,0,0);
        double pad=compact?20:36;
        if(headerBar!=null)headerBar.Margin=new Thickness(pad,compact?20:26,pad+6,compact?16:21);
        if(bodyPanel!=null)bodyPanel.Margin=new Thickness(pad,0,pad,28);
        if(activePanel!=PanelKind.None)PlacePanel();
    }
    void UpdateToolbar(){
        backButton.IsEnabled=backTrail.Count>0;nextButton.IsEnabled=nextTrail.Count>0;
        backButton.Opacity=backButton.IsEnabled?1:.28;nextButton.Opacity=nextButton.IsEnabled?1:.28;
        bellDot.Visibility=available!=""||offline||rec.Fault?Visibility.Visible:Visibility.Collapsed;
        if(activePanel==PanelKind.Messages)RenderMenu();
    }
    void ToolbarKeys(object sender,KeyEventArgs e){
        if(BlockMigrationInput()){e.Handled=true;return;}
        Key key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.K && Keyboard.Modifiers==ModifierKeys.Control){OpenSearch();searchField.SelectAll();}
        else if(key==Key.Escape && activePanel!=PanelKind.None)HidePanel();
        else if(Keyboard.Modifiers==ModifierKeys.Alt && (key==Key.Left || key==Key.Right))Travel(key==Key.Right);
        else if(Keyboard.Modifiers==ModifierKeys.Control && key==Key.P && !browsing && !offline)Pause();
        else if(key==Key.F5 && browsing)Refresh(false);
        else if(activePanel==PanelKind.Search && key==Key.Enter && searchField.IsKeyboardFocusWithin)ChooseResult();
        else if(activePanel==PanelKind.Search && (key==Key.Down || key==Key.Up))HighlightResult(key==Key.Down?1:-1);
        else return;
        e.Handled=true;
    }
    void InitFlyout(){
        panelItems=Stack();
        panelScroll=new ScrollViewer{Content=panelItems,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        flyout=Box(panelScroll,White,12,10);
        flyout.VerticalAlignment=V.Top;flyout.Visibility=Visibility.Collapsed;
        flyout.Effect=new System.Windows.Media.Effects.DropShadowEffect{Color=Colors.Black,Opacity=.12,BlurRadius=18,ShadowDepth=4};
        frame.Children.Add(flyout);
    }
    void PlacePanel(){
        bool compact=frame.ActualWidth<=1120;
        bool find=activePanel==PanelKind.Search;
        flyout.Width=find?Math.Min(440,Math.Max(320,frame.ActualWidth-350)):286;
        flyout.MaxHeight=Math.Min(438,Math.Max(240,frame.ActualHeight-90));
        flyout.HorizontalAlignment=find?H.Left:H.Right;
        double right=14+114+(compact?6:14)+(activePanel==PanelKind.Messages?profileButton.Width+(compact?4:12):0);
        flyout.Margin=find?new Thickness(SidebarWidth+(compact?93:111),TitleBarHeight+2,0,0):new Thickness(0,TitleBarHeight+2,right,0);
    }
    void HidePanel(){
        if(activePanel==PanelKind.None)return;
        activePanel=PanelKind.None;flyout.Visibility=Visibility.Collapsed;
        searchHost.BorderBrush=C(Line);searchField.Clear();
        if(searchField.IsKeyboardFocusWithin)Keyboard.ClearFocus();
        StopSearch();panelItems.Children.Clear();
    }
    void TogglePanel(PanelKind kind){
        if(BlockMigrationInput())return;
        bool same=kind==activePanel;HidePanel();if(same)return;
        activePanel=kind;PlacePanel();RenderMenu();flyout.Visibility=Visibility.Visible;
    }
    void MenuLink(string label,Action click){
        var b=Btn(label,()=>{HidePanel();click();},"Transparent",Ink,36,10);
        b.HorizontalContentAlignment=H.Left;panelItems.Children.Add(b);
    }
    void RenderMenu(){
        panelItems.Children.Clear();
        bool user=activePanel==PanelKind.User;
        panelItems.Children.Add(Margin(Strong(user?LocalName:"通知",15),10,7,8,4));
        string msg=user?"Windows 本机用户 · 记录保存在本机":
            offline||rec.Fault?"数据盘暂时不可用，正在重试。":
            available!=""?"发现新版本 v"+available+"，可查看更新日志。":
            update!=""?update:"暂无新通知。";
        panelItems.Children.Add(Margin(Note(msg),10,0,10,10));
        panelItems.Children.Add(Rule());
        if(user){
            MenuLink("记录偏好",()=>Navigate(3));
            MenuLink("数据与隐私",()=>{
                pathsVisible=true;Navigate(3);
                if(!qa)root.Dispatcher.BeginInvoke(new Action(()=>scroller.ScrollToEnd()),System.Windows.Threading.DispatcherPriority.Loaded);
            });
        }else{
            MenuLink("查看更新日志",()=>Navigate(4));
            if(!checking&&!updating && available=="")MenuLink("检查更新",()=>{Navigate(4);CheckUpdate();});
        }
    }
}
}

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Collections.Generic;
using V=System.Windows.VerticalAlignment;
namespace ScreenTime {
public partial class Desk {
    static readonly string[] ranges={"实时","小时","日","周","月","年","自定义"};
    static readonly string[] currentNames={"实时","本小时","今天","本周","本月","今年"};
    Period range=Period.Day;
    DateTime anchor=DateTime.Today;
    TimeWindow window,custom=new TimeWindow(Period.Custom,DateTime.Today.AddDays(-6),DateTime.Today.AddDays(1));
    DateTime from {get{return window.Start;}}
    DateTime to {get{return window.End;}}
    DateTime? clockOverride;
    DateTime Clock {get{return clockOverride??DateTime.Now;}}
    TextBlock rollingClock;
    StackPanel results;
    bool customDirty;
    Button exportButton;
    void Range(){
        window=range==Period.Custom?custom:TimeWindow.At(range,follow||range==Period.Live?Clock:anchor);
    }
    void SelectPeriod(Period mode){
        range=mode;follow=true;limit=80;Refresh();
    }
    void Jump(Period mode,DateTime instant){
        range=mode;anchor=instant;
        var target=TimeWindow.At(mode,instant);
        follow=target.Start<=Clock && Clock<target.End;
        limit=80;Refresh();
    }
    void Move(int direction){
        var target=window.Step(direction);
        if(target.Start.Year<1970 || target.Start>Clock)return;
        Jump(range,target.Start);
    }
    void Drill(DateTime a,DateTime b){
        if(range==Period.Year)Jump(Period.Month,a);
        else if(range==Period.Week||range==Period.Month)Jump(Period.Day,a);
        else if(range==Period.Day)Jump(Period.Hour,a);
        else{
            custom=new TimeWindow(Period.Custom,a,b);range=Period.Custom;
            page=2;limit=80;Refresh();
        }
    }
    void ReadRows(){
        rows=new List<Span>();
        if(page>=3||offline)return;
        try{rows=demo?Example(from,to):rec.Log.Read(from,to,browsing?rec.Log.Peek():rec.Pending);}
        catch{notice="无法读取记录，请检查数据盘。";}
    }
    void DrawRows(){
        results.Children.Clear();
        if(page==0)Summary(results);
        if(page==1)Apps(results);
        if(page==2)Timeline(results);
        exportButton.IsEnabled=Filtered().Any()&&!demo&&!customDirty&&!storageBusy;
        exportButton.Opacity=exportButton.IsEnabled?1:.45;
    }
    void AutoRefresh(int tick){
        if(page>=3 || range==Period.Custom)return;
        if(!qa && (win.WindowState==WindowState.Minimized || !win.IsVisible ||
           Mouse.LeftButton==MouseButtonState.Pressed || Mouse.Captured!=null))return;
        if(range!=Period.Live && tick%10!=0)return;
        if(range!=Period.Live && follow && (Clock>=to || Clock<from)){Refresh();return;}
        if(range!=Period.Live && demo)return;
        if(range==Period.Live){
            var next=TimeWindow.At(range,Clock);
            if(window.End==next.End)return;
            window=next;
            rollingClock.Text=window.Label();
        }
        if(notice!="" || rec.Fault || offline){Refresh(false);return;}
        ReadRows();
        if(notice!=""){Refresh(false);return;}
        DrawRows();
        if(statusLabel!=null)statusLabel.Text=Status();
    }
    TextBlock statusLabel;
    UIElement Header(){
        var tabs=Stack(true);
        if(page<3)for(int i=0;i<ranges.Length;i++){
            Period mode=(Period)i;
            var b=Btn(ranges[i],()=>SelectPeriod(mode),range==mode?White:"Transparent",range==mode?Ink:Muted,32,13);
            b.FontSize=13.5;
            if(mode==range)b.FontWeight=FontWeights.Bold;
            if(mode==Period.Live)b.ToolTip="最近 60 秒，每秒刷新";
            if(mode==Period.Hour)b.ToolTip="选择一个自然小时，按分钟统计";
            tabs.Children.Add(b);
        }
        else if(page==3)tabs.Children.Add(Btn("更新日志  ›",()=>Navigate(4),White,Ink,36,14,true));
        else tabs.Children.Add(Btn("返回设置",()=>Navigate(3),White,Ink,36,14,true));
        FrameworkElement actions=tabs;
        if(page<3)actions=Box(tabs,"#EEEDEB",9,3,false);
        actions.VerticalAlignment=V.Center;
        headerBar=Pair(Strong(pages[page],25,Ink),actions);
        headerBar.Height=HeaderHeight;
        return headerBar;
    }
    FrameworkElement DateBar(){
        customDirty=false;
        exportButton=Btn("导出 CSV",Export,White,Ink,32,12,true);
        if(range==Period.Custom)return CustomEditor();
        var row=Stack(true);
        var right=Stack(true);
        if(range==Period.Live){
            row.Children.Add(Box(Txt("最近 60 秒",13,Green,true),"#E3F3EA",7,7,false));
            rollingClock=Txt(window.Label(),14,Ink,true);
            row.Children.Add(Margin(rollingClock,12));
            row.Children.Add(Margin(Txt("每秒刷新",12,Muted),10));
        }else{
            var prev=Btn(Icon("M15 5L8 12L15 19",Ink,16),()=>Move(-1),White,Ink,32,8,true);
            prev.IsEnabled=from>new DateTime(1970,1,1);prev.ToolTip="上一时段";row.Children.Add(prev);
            if(range==Period.Hour){
                var dayPick=new DatePicker{SelectedDate=from.Date,DisplayDateStart=new DateTime(1970,1,1),
                    DisplayDateEnd=from.Date>Clock.Date?from.Date:Clock.Date,Width=122,VerticalAlignment=V.Center,
                    Language=System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN")};
                var hourPick=new ComboBox{Width=132,Height=30,VerticalContentAlignment=V.Center};
                for(int h=0;h<24;h++)hourPick.Items.Add(h.ToString("00")+":00 – "+(h+1).ToString("00")+":00");
                hourPick.SelectedIndex=from.Hour;
                dayPick.SelectedDateChanged+=delegate{
                    if(!dayPick.SelectedDate.HasValue)return;
                    var nextTime=dayPick.SelectedDate.Value.Date.AddHours(from.Hour);
                    Jump(Period.Hour,nextTime>Clock?Clock:nextTime);
                };
                hourPick.SelectionChanged+=delegate{
                    if(hourPick.SelectedIndex>=0)Jump(Period.Hour,from.Date.AddHours(hourPick.SelectedIndex));
                };
                row.Children.Add(Margin(dayPick,8));row.Children.Add(Margin(hourPick,6,0,8));
            }else row.Children.Add(Margin(Txt(window.Label(),15,Ink,true),14,0,14));
            var next=Btn(Icon("M9 5L16 12L9 19",Ink,16),()=>Move(1),White,Ink,32,8,true);next.IsEnabled=to<=Clock;
            if(!next.IsEnabled)next.Opacity=.38;next.ToolTip="下一时段";row.Children.Add(next);
            row.Children.Add(Margin(Btn(currentNames[(int)range],()=>SelectPeriod(range),"Transparent",Orange,32,10),6));
            var refresh=Btn(Icon("M20 10A8 8 0 1 0 19 17 M20 4V10H14",Muted,17),()=>Refresh(),"Transparent",Muted,32,10);
            refresh.ToolTip="刷新当前统计";right.Children.Add(refresh);
        }
        right.Children.Add(exportButton);return Pair(row,right);
    }
    static TextBox Field(string value,int width,string help){
        return new TextBox{Text=value,Width=width,Height=32,ToolTip=help,
            FontSize=13,TextAlignment=TextAlignment.Center,VerticalContentAlignment=V.Center,
            BorderBrush=C(Line),BorderThickness=new Thickness(1),Background=C(White)};
    }
    FrameworkElement DayEditor(TextBox field){
        var panel=Stack(true);
        panel.Children.Add(field);
        var pop=new System.Windows.Controls.Primitives.Popup{PlacementTarget=field,StaysOpen=false,
            Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        var button=Btn(Icon("M4 5H20V21H4Z M4 10H20 M8 3V7 M16 3V7",Muted,16),()=>{
            DateTime date;
            if(!TimeWindow.TryDate(field.Text,out date))date=Clock.Date;
            var cal=new System.Windows.Controls.Calendar{
                DisplayDateStart=new DateTime(1970,1,1),DisplayDateEnd=new DateTime(2199,12,31),
                FirstDayOfWeek=DayOfWeek.Monday,SelectedDate=date,DisplayDate=date,
                Language=System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN")};
            cal.SelectedDatesChanged+=delegate{
                if(!BlockMigrationInput() && cal.SelectedDate.HasValue){
                    field.Text=Date(cal.SelectedDate.Value,"yyyy-MM-dd");pop.IsOpen=false;
                }
            };
            cal.PreviewKeyDown+=(o,e)=>{if(e.Key==Key.Escape)pop.IsOpen=false;};
            calendarPopup=pop;
            pop.Child=cal;pop.IsOpen=true;
        },White,Ink,32,6,true);
        pop.Closed+=delegate{if(calendarPopup==pop)calendarPopup=null;};
        button.ToolTip="选择日期";panel.Children.Add(button);panel.Children.Add(pop);return panel;
    }
    TextBox[] editFields;
    TextBlock customHint;
    Button applyRange;
    FrameworkElement CustomEditor(){
        var group=Stack();
        var row=Stack(true);
        var a=Field(Date(from,"yyyy-MM-dd"),94,"开始日期  yyyy-MM-dd");
        var x=Field(Date(from,"HH:mm:ss"),72,"开始时间  HH:mm 或 HH:mm:ss");
        var b=Field(Date(to,"yyyy-MM-dd"),94,"结束日期  yyyy-MM-dd");
        var y=Field(Date(to,"HH:mm:ss"),72,"结束时间，可用 24:00 表示当天结束");
        editFields=new[]{a,x,b,y};
        row.Children.Add(DayEditor(a));row.Children.Add(Margin(x,4));row.Children.Add(Margin(Txt("至",13,Muted),7,0,7));
        row.Children.Add(DayEditor(b));row.Children.Add(Margin(y,4));
        customHint=Txt("含开始时刻，不含结束时刻。查询整天可填同日 00:00 至 24:00。",12,Muted);
        applyRange=Btn("应用",()=>{
            TimeWindow t;string msg;
            if(!TimeWindow.TryCustom(a.Text,x.Text,b.Text,y.Text,out t,out msg)){
                customHint.Text=msg+"  下方统计尚未更新。";customHint.Foreground=C("#BE4215");return;
            }
            custom=t;limit=80;Refresh();
        },Pale,"#C54D1D",32,12);
        row.Children.Add(Margin(applyRange,9));
        foreach(var field in editFields){
            field.TextChanged+=delegate{
                customDirty=true;exportButton.IsEnabled=false;exportButton.Opacity=.45;
                results.Opacity=.48;results.IsHitTestVisible=false;
                customHint.Text="尚未应用。下方仍是 "+window.Label()+" 的统计。";customHint.Foreground=C(Orange);
            };
            field.KeyDown+=(o,e)=>{if(e.Key==Key.Enter){applyRange.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));e.Handled=true;}};
        }
        group.Children.Add(Pair(row,exportButton));
        group.Children.Add(Margin(customHint,0,7));return group;
    }

}
}

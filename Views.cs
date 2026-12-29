using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;
using FilePath=System.IO.Path;

namespace ScreenTime {
public partial class Desk {
    static string Short(string k){
        switch(k){case "code":return "VS Code";case "msedge":return "Edge";case "chrome":return "Chrome";
        case "screentime":return "拾时";case "daylog":return "拾光";case "explorer":return "资源管理器";case "windowsterminal":return "终端";default:return Name(k);}
    }
    class Stat {
        public string Key;public double Seconds;public int Count;
    }
    List<Stat> Rank(){
        return rows.GroupBy(s=>s.Key).Select(g=>new Stat{Key=g.Key,Seconds=g.Sum(s=>s.Seconds),Count=g.Count()})
            .OrderByDescending(x=>x.Seconds).ThenBy(x=>x.Key).ToList();
    }
    IEnumerable<Span> Filtered(){return filter==null?rows:rows.Where(s=>s.Key==filter);}
    void Detail(string key){filter=key;page=2;limit=80;Refresh();}
    FrameworkElement Metric(string label,string value,bool primary=false){
        var stack=Stack();stack.Children.Add(Txt(label,13,Muted));
        var fitted=new Viewbox{Height=primary?40:34,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=H.Left,Child=Txt(value,primary?29:23,primary?Orange:Ink,true)};
        stack.Children.Add(Margin(fitted,0,6,12));
        return stack;
    }
    class Plot:FrameworkElement{
        public Action<DrawingContext,double,double> Draw;
        protected override void OnRender(DrawingContext dc){
            if(ActualWidth>0 && ActualHeight>0)Draw(dc,ActualWidth,ActualHeight);
        }
    }
    static void Label(DrawingContext dc,string text,double x,double y,bool center){
#pragma warning disable 618
        var ft=new FormattedText(text,zh,FlowDirection.LeftToRight,new Typeface("Segoe UI, Microsoft YaHei UI"),12,C(Muted));
#pragma warning restore 618
        dc.DrawText(ft,new Point(x-(center?ft.Width/2:0),y));
    }
    static void Arc(DrawingContext dc,double cx,double cy,double radius,double a,double b,string col){
        Func<double,Point> pos=t=>new Point(cx+radius*Math.Sin(t),cy-radius*Math.Cos(t));
        var geo=new StreamGeometry();
        using(var c=geo.Open()){
            c.BeginFigure(pos(a),false,false);
            c.ArcTo(pos(b),new Size(radius,radius),0,b-a>Math.PI,SweepDirection.Clockwise,true,false);
        }
        dc.DrawGeometry(null,new Pen(C(col),15),geo);
    }
    static double AxisLimit(double peak,Grain grain){
        if(peak<=0)return grain==Grain.Second?1:grain==Grain.Minute?60:grain==Grain.Hour?3600:8*3600;
        foreach(var top in new double[]{1,2,4,8,12,20,30,40,60,120,240,480,720,1200,1800,2400,3600,7200,14400,28800,43200,57600,72000,86400}){
            if(top>=peak-1e-7)return top;
        }
        return Math.Ceiling(peak/(4*3600*6))*(4*3600*6);
    }
    string TickLabel(DateTime start,Grain grain){
        if(range==Period.Live)return "-"+(int)(to-start).TotalSeconds+"秒";
        if(range==Period.Week)return Date(start,"M/d ddd");
        if(grain==Grain.Second)return Date(start,"HH:mm:ss");
        if(grain==Grain.Minute||grain==Grain.Hour)return Date(start,"HH:mm");
        if(grain==Grain.Day)return Date(start,"M/d");
        if(grain==Grain.Month)return Date(start,from.Year!=to.AddTicks(-1).Year?"yy/MM":"M月");
        return Date(start,"yyyy");
    }
    FrameworkElement Chart(List<Stat> stats){
        Grain grain;var edges=window.Edges(out grain);
        double[] sums=Journal.Buckets(rows,edges);int n=sums.Length;
        double top=AxisLimit(sums.Max(),grain);
        double divisor=top<=60?1:top<=3600?60:3600;
        string unit=divisor==1?"秒":divisor==60?"分":"时";
        int intervals=top<=2 || top/divisor==30?2:4;
        var plot=new Plot{Height=164};
        var parts=new List<double[]>();var rest=(double[])sums.Clone();
        foreach(var stat in stats.Take(5)){
            var slice=Journal.Buckets(rows.Where(r=>r.Key==stat.Key),edges);
            parts.Add(slice);for(int j=0;j<n;j++)rest[j]-=slice[j];
        }
        if(stats.Count>5)parts.Add(rest);
        double left=top>3600*999?64:48;
        plot.Draw=(dc,w,h)=>{
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,w,h));
            double width=(w-left-9)/n,height=h-34;
            if(width<=0)return;
            for(int j=0;j<=intervals;j++){
                double y=9+height*(1-(double)j/intervals);
                dc.DrawLine(new Pen(C("#EFEEEC"),1),new Point(left,y),new Point(w-3,y));
                Label(dc,j==0?"0":(top*j/intervals/divisor).ToString("0.##")+unit,0,y-9,false);
            }
            int gap=range==Period.Week?78:grain==Grain.Second&&range!=Period.Live?65:49;
            int stride=Math.Max(1,(int)Math.Ceiling(gap/width));
            if(n==60)stride=stride<=5?5:stride<=10?10:15;
            if(grain==Grain.Hour && n==24 && stride<=3)stride=3;
            for(int i=0;i<n;i++){
                double x=left+(i+.5)*width,bw=Math.Min(52,width*(n>=40?.72:.59)),y=9+height;
                if(i%stride==0)Label(dc,TickLabel(edges[i],grain),Math.Min(w-gap/2,x),y+8,true);
                if(sums[i]<=0)continue;
                double full=Math.Max(1,height*sums[i]/top);
                var radius=Math.Min(4,Math.Min(full/2,bw/2));
                dc.PushClip(new RectangleGeometry(new Rect(x-bw*.5,y-full,bw,full+4),radius,radius));
                for(int k=0;k<parts.Count;k++){
                    var size=full*parts[k][i]/sums[i];if(size<=0)continue;
                    dc.DrawRectangle(C(colors[k]),null,new Rect(x-bw*.5,y-size,bw,size+.15));y-=size;
                }
                dc.Pop();
            }
        };
        Func<double,int> index=x=>(int)Math.Floor((x-left)*n/Math.Max(1,plot.ActualWidth-left-9));
        var tip=new ToolTip();plot.ToolTip=tip;ToolTipService.SetInitialShowDelay(plot,80);
        int shown=-1;
        plot.MouseMove+=(o,e)=>{
            int i=Math.Min(n-1,Math.Max(index(e.GetPosition(plot).X),0));
            if(i==shown)return;
            shown=i;
            var details=Stack();
            details.Children.Add(Txt(TimeWindow.ClockSpan(edges[i],edges[i+1],true)+"   "+(sums[i]>=1?Dur(sums[i]):sums[i].ToString("0.###")+" 秒"),13,Ink,true));
            for(int k=0;k<parts.Count;k++)if(parts[k][i]>.000001){
                var row=Cols(24,0,-1);
                bool grouped=k==5 && stats.Count>6;
                if(!grouped)Put(row,Badge(stats[k].Key,17),0);
                Put(row,Margin(Txt(grouped?"其他":Name(stats[k].Key),13),0,0,16),1);
                Put(row,Txt(Dur(parts[k][i]),12,Muted),2);
                details.Children.Add(Margin(row,0,6));
            }
            tip.Content=details;
        };
        plot.Cursor=System.Windows.Input.Cursors.Hand;
        plot.MouseLeftButtonUp+=(o,e)=>{
            if(BlockMigrationInput())return;
            int i=index(e.GetPosition(plot).X);
            if(i>=0&&i<n)Drill(edges[i],edges[i+1]);
        };
        return plot;
    }
    void Summary(StackPanel body){
        var stats=Rank();double total=stats.Sum(a=>a.Seconds);
        var panel=Stack();var metrics=Cols(0,0,0);
        metrics.ColumnDefinitions[0].Width=new GridLength(1.45,GridUnitType.Star);
        metrics.ColumnDefinitions[1].Width=new GridLength(.8,GridUnitType.Star);
        metrics.ColumnDefinitions[2].Width=new GridLength(1.15,GridUnitType.Star);
        Put(metrics,Metric(range==Period.Live?"近 60 秒使用时间":"屏幕使用时间",range==Period.Live?total.ToString("0.#")+" 秒":Dur(total),true),0);
        Put(metrics,Metric("使用应用",stats.Count+" 个"),1);
        Put(metrics,Metric("最长连续使用",Dur(rows.Count==0?0:rows.Max(s=>s.Seconds))),2);
        panel.Children.Add(metrics);panel.Children.Add(Margin(Chart(stats),0,18));
        body.Children.Add(Box(panel,White,14,22));
        if(rows.Count==0){
            var empty=Stack();empty.HorizontalAlignment=H.Center;
            empty.Children.Add(Icon(icons[2],Orange,32));
            empty.Children.Add(Margin(Txt("所选时段还没有记录",17,Ink,true),0,12,0,6));
            empty.Children.Add(Txt("拾时从首次运行开始统计。关闭窗口后仍会在托盘记录。",13,Muted));
            var sample=Btn("预览示例数据",()=>{demo=true;range=Period.Day;follow=true;Refresh();},Pale,Orange,35);
            sample.HorizontalAlignment=H.Center;empty.Children.Add(Margin(sample,0,18));
            body.Children.Add(Margin(Box(empty,White,14,34),0,18));return;
        }
        var bottom=Cols(0,16,298);var list=Stack();
        list.Children.Add(Margin(Pair(Txt("应用排行",16,Ink,true),Btn("查看全部  ›",()=>Navigate(1),"Transparent",Orange,26,4)),0,0,0,10));
        for(int i=0;i<Math.Min(stats.Count,5);i++)list.Children.Add(AppRow(stats[i],i,total,stats[0].Seconds,false));
        Put(bottom,Box(list,White,14,19),0);
        Put(bottom,Box(TimeShare(stats,total),White,14,19),2);body.Children.Add(Margin(bottom,0,16));
    }
    static string SharePercent(double fraction){
        return fraction>0 && fraction<.001?"<0.1%":fraction.ToString("0.#%",zh);
    }
    FrameworkElement TimeShare(List<Stat> stats,double total){
        var share=Stack();
        var heading=Txt("时间占比",16,Ink,true);
        var title=new Grid{Height=26};title.Children.Add(heading);share.Children.Add(title);
        var donut=new Grid{Height=120,Margin=new Thickness(0,4,0,8)};
        donut.Children.Add(new Plot{Draw=(dc,w,h)=>{
            double a=0;
            for(int i=0;i<Math.Min(stats.Count,6);i++){
                double b=i==5?2*Math.PI:a+2*Math.PI*stats[i].Seconds/total;
                double gap=Math.Min(.014,(b-a)/5);Arc(dc,w/2,h/2,51,a+gap,b-gap,colors[i]);a=b;
            }
        }});
        var label=Stack();label.HorizontalAlignment=H.Center;label.VerticalAlignment=V.Center;
        var pct=Txt(SharePercent(stats[0].Seconds/total),20,Ink,true);pct.HorizontalAlignment=H.Center;
        label.Children.Add(pct);
        var leader=Stack(true);leader.HorizontalAlignment=H.Center;
        var main=Txt(Short(stats[0].Key),11.5,Muted);main.MaxWidth=52;
        leader.Children.Add(Margin(Badge(stats[0].Key,14),0,0,4));leader.Children.Add(main);
        label.Children.Add(Margin(leader,0,2));
        donut.ToolTip=Name(stats[0].Key)+"   "+Dur(stats[0].Seconds);
        donut.Children.Add(label);share.Children.Add(donut);

        var legend=Stack();legend.Name="ShareLegend";
        for(int i=0;i<Math.Min(6,stats.Count);i++){
            bool grouped=i==5 && stats.Count>6;
            string name=grouped?"其他":Name(stats[i].Key);
            double seconds=grouped?stats.Skip(i).Sum(s=>s.Seconds):stats[i].Seconds;
            var item=Cols(16,25,0,61);item.Height=24;
            var dot=new Ellipse{Fill=C(colors[i]),Width=8,Height=8,HorizontalAlignment=H.Left,VerticalAlignment=V.Center};
            Put(item,dot,0);
            var badge=grouped?Icon(icons[1],Muted,16):(FrameworkElement)Badge(stats[i].Key,17);
            badge.HorizontalAlignment=H.Left;badge.VerticalAlignment=V.Center;
            Put(item,badge,1);
            Put(item,Txt(name,13),2);
            var value=Txt(SharePercent(seconds/total),13,Secondary,true);
            value.HorizontalAlignment=H.Right;Put(item,value,3);
            item.ToolTip=name+"   "+Dur(seconds);
            legend.Children.Add(item);
        }
        share.Children.Add(legend);
        return share;
    }
    FrameworkElement AppRow(Stat s,int i,double total,double max,bool full){
        var grid=full?Cols(38,0,100,134,78):Cols(38,0,0,122);
        string color=colors[Math.Min(i,5)];
        Put(grid,Badge(s.Key),0);
        var stack=Stack();stack.Children.Add(Txt(Name(s.Key),13.5,Ink,true));
        var bar=new Grid{Height=5,Margin=new Thickness(0,7,0,0)};
        bar.Children.Add(Box(null,"#F1F0EF",3,0,false));
        var fill=Box(null,color,3,0,false);
        fill.RenderTransform=new ScaleTransform(s.Seconds/max,1);bar.Children.Add(fill);
        stack.Children.Add(bar);stack.VerticalAlignment=V.Center;
        Grid.SetColumnSpan(stack,full?1:2);Put(grid,stack,1);
        if(full)Put(grid,Margin(Txt(s.Count+" 段",13,Muted),30),2);
        string length=Dur(s.Seconds);
        if(length.Length>12)length=length.Replace(" ","").Replace("小时","时").Replace("分钟","分");
        var time=Txt(length,13,Ink,true);time.ToolTip=s.Seconds.ToString("0.###")+" 秒";time.HorizontalAlignment=H.Right;Put(grid,time,3);
        if(full){var pct=Txt((s.Seconds/total).ToString("0.#%"),13,Muted);pct.HorizontalAlignment=H.Right;Put(grid,pct,4);}

        var b=Btn(grid,()=>Detail(s.Key),"Transparent",Ink,full?62:53,3);b.HorizontalContentAlignment=H.Stretch;
        b.ToolTip=s.Key+".exe  ·  "+s.Count+" 段  ·  查看时间线";return b;
    }
    void Apps(StackPanel body){
        var stats=Rank();double total=stats.Sum(s=>s.Seconds);
        var list=Stack();list.Children.Add(Pair(Txt("全部应用  ·  "+stats.Count,16,Ink,true),Txt("共 "+Dur(total),14,Muted)));
        list.Children.Add(Margin(Rule(),0,16,0,4));
        for(int i=0;i<stats.Count;i++)list.Children.Add(AppRow(stats[i],i,total,stats[0].Seconds,true));
        if(stats.Count==0)list.Children.Add(Margin(Txt("所选时段没有记录",14,Muted),0,18));
        body.Children.Add(Box(list,White,14,22));
    }
    void Timeline(StackPanel body){
        var data=Filtered().Reverse().ToList();
        var list=Stack();
        var top=Stack(true);
        if(filter!=null)top.Children.Add(Margin(Badge(filter,22),0,0,8));
        top.Children.Add(Txt(filter==null?"全部活动":Name(filter),16,Ink,true));
        if(filter!=null)top.Children.Add(Margin(Btn("清除筛选  ×",()=>Navigate(2),Pale,Orange,28,9),14));
        list.Children.Add(Pair(top,Txt(data.Count+" 段  ·  "+Dur(data.Sum(s=>s.Seconds)),14,Muted)));
        if(data.Count==0)list.Children.Add(Margin(Txt("所选时段没有记录",14,Muted),0,20));
        DateTime last=DateTime.MinValue;
        foreach(var s in data.Take(limit)){
            if(last!=s.A.Date){list.Children.Add(Margin(Txt(Date(s.A,"yyyy 年 M 月 d 日  ddd"),13,Muted,true),0,20,0,8));last=s.A.Date;}
            var line=Cols(s.A.Date==s.B.Date?175:229,40,0,-1);line.Height=46;
            Put(line,Txt(Date(s.A,"HH:mm:ss")+"   –   "+Date(s.B,s.A.Date==s.B.Date?"HH:mm:ss":"yyyy.MM.dd HH:mm:ss"),13,Muted),0);
            Put(line,Badge(s.Key),1);
            Put(line,Txt(Name(s.Key),14,Ink,true),2);
            Put(line,Txt(s.Seconds<1?"不足 1 秒":Dur(s.Seconds),13),3);
            list.Children.Add(Rule());list.Children.Add(line);
        }
        if(data.Count>limit)list.Children.Add(Margin(Btn("再显示 80 段",()=>{limit+=80;Refresh(false);},Bg),0,10));
        body.Children.Add(Box(list,White,14,22));
    }
    FrameworkElement StartupSwitch(bool enabled){return SettingSwitch(enabled,"登录 Windows 后在后台运行",ToggleStartup);}
    FrameworkElement SettingSwitch(bool enabled,string label,Action action){
        var control=Stack(true);
        control.Children.Add(Margin(Txt(enabled?"已开启":"已关闭",13,enabled?Green:Muted,true),0,0,10));
        var knob=Box(null,White,9,0,false);
        knob.Width=knob.Height=18;knob.HorizontalAlignment=enabled?H.Right:H.Left;
        var track=Box(knob,enabled?Orange:"#ABADB1",12,3,false);track.Width=44;track.Height=24;
        var toggle=new System.Windows.Controls.Primitives.ToggleButton{
            IsChecked=enabled,Cursor=System.Windows.Input.Cursors.Hand,Content=track,
            Template=new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton)){
                VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}};
        System.Windows.Automation.AutomationProperties.SetName(toggle,label);
        toggle.Click+=delegate{action();};
        control.Children.Add(toggle);
        return control;
    }
}
}

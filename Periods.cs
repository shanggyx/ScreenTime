using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

namespace ScreenTime {
enum Period { Live, Hour, Day, Week, Month, Year, Custom }
enum Grain { Second, Minute, Hour, Day, Month, Year }

/// Local calendar boundaries. Every interval in the app is [Start, End).
sealed class TimeWindow {
    public readonly DateTime Start,End;
    public readonly Period Mode;
    public TimeWindow(Period mode,DateTime start,DateTime end){
        if(end<=start)throw new ArgumentOutOfRangeException("end");
        Mode=mode;Start=start;End=end;
    }
    public static DateTime FloorSecond(DateTime value){
        return value.AddTicks(-(value.Ticks%TimeSpan.TicksPerSecond));
    }
    public static TimeWindow At(Period mode,DateTime anchor){
        DateTime d=anchor.Date;
        switch(mode){
            case Period.Live:
                DateTime now=FloorSecond(anchor);
                return new TimeWindow(mode,now.AddSeconds(-60),now);
            case Period.Hour:
                d=d.AddHours(anchor.Hour);return new TimeWindow(mode,d,d.AddHours(1));
            case Period.Day:return new TimeWindow(mode,d,d.AddDays(1));
            case Period.Week:
                d=d.AddDays(-(((int)d.DayOfWeek+6)%7));return new TimeWindow(mode,d,d.AddDays(7));
            case Period.Month:
                d=new DateTime(d.Year,d.Month,1);return new TimeWindow(mode,d,d.AddMonths(1));
            case Period.Year:
                d=new DateTime(d.Year,1,1);return new TimeWindow(mode,d,d.AddYears(1));
            default:throw new ArgumentException("Custom needs two endpoints.");
        }
    }
    public TimeWindow Step(int direction){
        if(Mode==Period.Live || Mode==Period.Custom)throw new InvalidOperationException();
        return At(Mode,direction>0?End:Start.AddTicks(-1));
    }
    public static bool TryDate(string input,out DateTime d){
        string s=(input??"").Trim().Replace('/','-').Replace('.','-');
        return DateTime.TryParseExact(s,"yyyy-M-d",CultureInfo.InvariantCulture,DateTimeStyles.None,out d)
            && d.Year>=1970 && d.Year<=2199;
    }
    static bool ParseEndPoint(string date,string clock,bool end,out DateTime t,out string error){
        string label=end?"结束":"开始";
        if(end && (date??"").Trim()=="2200-01-01" && ((clock??"").Trim()=="00:00"||(clock??"").Trim()=="00:00:00")){
            t=new DateTime(2200,1,1);error="";return true;
        }
        if(!TryDate(date,out t)){error=label+"日期无效，请按年-月-日填写，例如 2027-01-03。";return false;}
        string s=(clock??"").Trim().Replace('：',':');
        if(end && (s=="24:00" || s=="24:00:00")){
            t=t.AddDays(1);error="";return true;
        }
        DateTime parsed;
        if(!DateTime.TryParseExact(s,new[]{"H:mm","H:mm:ss"},CultureInfo.InvariantCulture,DateTimeStyles.NoCurrentDateDefault,out parsed)){
            error=label+"时间无效，请用 24 小时制填写，例如 09:30 或 09:30:15。";return false;
        }
        t=t.Add(parsed.TimeOfDay);error="";return true;
    }
    public static bool TryCustom(string day1,string time1,string day2,string time2,out TimeWindow result,out string error){
        DateTime a,b;result=null;
        if(!ParseEndPoint(day1,time1,false,out a,out error)||!ParseEndPoint(day2,time2,true,out b,out error))return false;
        if(b<=a){error="结束时间必须晚于开始时间。跨夜时请将结束日期选到次日。";return false;}
        result=new TimeWindow(Period.Custom,a,b);return true;
    }
    public string Label(){
        switch(Mode){
            case Period.Live:return ClockSpan(Start,End,true);
            case Period.Hour:return Start.ToString("yyyy.MM.dd  HH:mm")+" – "+(End.Date!=Start.Date?"24:00":End.ToString("HH:mm"));
            case Period.Day:return Start.ToString("yyyy 年 M 月 d 日  ddd",CultureInfo.GetCultureInfo("zh-CN"));
            case Period.Week:return Start.ToString("yyyy.MM.dd")+" – "+End.AddDays(-1).ToString("yyyy.MM.dd");
            case Period.Month:return Start.ToString("yyyy 年 M 月");
            case Period.Year:return Start.ToString("yyyy 年");
            default:return ClockSpan(Start,End,true);
        }
    }
    public static string ClockSpan(DateTime a,DateTime b,bool seconds){
        string time=seconds?"HH:mm:ss":"HH:mm";
        return a.ToString("yyyy.MM.dd "+time)+" – "+b.ToString((a.Date!=b.Date?"yyyy.MM.dd ":"")+time);
    }
    public List<DateTime> Edges(out Grain grain){
        double secs=(End-Start).TotalSeconds;
        int step=1;
        if(secs<=300){grain=Grain.Second;step=secs<=60?1:5;}
        else if(secs<=900){grain=Grain.Second;step=15;}
        else if(secs<=21600){grain=Grain.Minute;step=secs<=3600?1:secs<=10800?3:6;}
        else if(secs<=86400)grain=Grain.Hour;
        else if(secs<=45*86400)grain=Grain.Day;
        else if(secs<=1461*86400)grain=Grain.Month;
        else {grain=Grain.Year;step=Math.Max(1,(int)Math.Ceiling((End.Year-Start.Year+1)/48.0));}
        var edges=new List<DateTime>{Start};
        DateTime p=Start;
        while(p<End){
            DateTime next;
            switch(grain){
                case Grain.Second:next=p.Date.AddSeconds((p.TimeOfDay.Ticks/TimeSpan.TicksPerSecond/step+1)*step);break;
                case Grain.Minute:next=p.Date.AddMinutes((p.TimeOfDay.Ticks/TimeSpan.TicksPerMinute/step+1)*step);break;
                case Grain.Hour:next=p.Date.AddHours(p.Hour+1);break;
                case Grain.Day:next=p.Date.AddDays(1);break;
                case Grain.Month:next=new DateTime(p.Year,p.Month,1).AddMonths(1);break;
                default:next=new DateTime(p.Year,1,1).AddYears(step);break;
            }
            if(next<=p)throw new InvalidOperationException("Invalid interval.");
            p=next>End?End:next;edges.Add(p);
        }
        return edges;
    }
}
}

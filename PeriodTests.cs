using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace ScreenTime {
public partial class Desk {
    static bool Near(double x,double y){return Math.Abs(x-y)<0.00001;}
    static double Overlap(Span s,DateTime a,DateTime b){
        return Math.Max(0L,Math.Min(b.Ticks,s.B.Ticks)-Math.Max(a.Ticks,s.A.Ticks))/(double)TimeSpan.TicksPerSecond;
    }
    void CheckConcurrentReader(){
        // The writer stands in for an already-running earlier recorder. Reader never calls Recover.
        var writer=new Journal(rec.Log.Dir);
        DateTime basePoint=new DateTime(2027,1,1,0,0,26);
        clockOverride=basePoint;
        var saved=new Span(basePoint.AddSeconds(-90),basePoint.AddSeconds(-12),"alpha");
        writer.Save(saved);
        var present=new Span(saved.B,basePoint,"beta");
        writer.Checkpoint(present);
        var files=Directory.GetFiles(rec.Log.Dir).Concat(Directory.GetFiles(rec.Log.Backup)).ToArray();
        var stamps=files.Select(f=>File.GetLastWriteTimeUtc(f)).ToArray();
        Snapshot("reader",1152,810);
        Assert(rows.Count==2&&Near(rows.Sum(s=>s.Seconds),60),"latest checkpoint not visible");
        Assert(files.Select(f=>File.GetLastWriteTimeUtc(f)).SequenceEqual(stamps),"reader mutated journal");
        for(int i=1;i<=75;i++){
            var end=basePoint.AddSeconds(i);
            var seg=new Span(present.A,end,present.Key);
            if(i%12==0){
                writer.Save(seg);present=new Span(end,end,"beta");
            }else writer.Checkpoint(seg);
            clockOverride=end;AutoRefresh(i);
            Assert(window.Start==end.AddSeconds(-60)&&window.End==end,"real-time UI lag");
            Assert(Near(rows.Sum(s=>s.Seconds),60),"lost or duplicated reader time at tick "+i);
            Assert(rollingClock.Text==window.Label(),"stale clock");
        }
        var weekStart=new DateTime(2026,12,28,0,0,0);
        clockOverride=new DateTime(2026,12,29,14,0,5);
        writer.Save(new Span(weekStart.AddDays(1).AddHours(10),weekStart.AddDays(1).AddHours(10).AddSeconds(405),"test"));
        range=Period.Week;
        Snapshot("reader-week",1152,810);
        Assert(rows.Sum(s=>s.Seconds)==570,"reader weekly total");
        SelectPeriod(Period.Hour);SelectPeriod(Period.Day);SelectPeriod(Period.Week);SelectPeriod(Period.Month);
        SelectPeriod(Period.Year);SelectPeriod(Period.Custom);
        simulatedStartup=true;Navigate(3);
        Assert(watch==null && tray==null && rec.Pending==null,"unexpected recorder");
        File.WriteAllText(Path.Combine(home,"reader-check.txt"),"75 simulated UI ticks passed, cross-year live reads with checkpoints and commits, no duplicate listeners or reader writes.");
    }
    void PeriodTests(){
        var audit=new List<string>();
        var monday=new DateTime(2026,12,28);
        var week=TimeWindow.At(Period.Week,new DateTime(2027,1,3,23,59,59));
        Assert(week.Start==monday && week.End==new DateTime(2027,1,4),"Monday through Sunday");
        Assert(week.Label()=="2026.12.28 – 2027.01.03","full week years "+week.Label());
        Assert(week.Step(1).Start==week.End && week.Step(-1).End==week.Start,"adjacent weeks");
        audit.Add("Week label = "+week.Label()+"; exclusive upper bound = 2027-01-04 00:00:00");
        int checkedDays=0;
        for(DateTime d=new DateTime(1999,1,1);d<new DateTime(2102,1,1);d=d.AddDays(1)){
            var w=TimeWindow.At(Period.Week,d);
            Assert(w.Start.DayOfWeek==DayOfWeek.Monday && w.End.DayOfWeek==DayOfWeek.Monday && (w.End-w.Start).Days==7 &&
                w.Start<=d && d<w.End,"calendar week");
            var m=TimeWindow.At(Period.Month,d);
            Assert(m.Start.Day==1 && m.Start.Month==d.Month && (m.End-m.Start).Days==DateTime.DaysInMonth(d.Year,d.Month),"month length");
            var y=TimeWindow.At(Period.Year,d);
            Assert((y.End-y.Start).Days==(DateTime.IsLeapYear(d.Year)?366:365),"leap year length");
            checkedDays++;
        }
        audit.Add("Daily calendar boundaries checked = "+checkedDays+" (1999 through 2101)");
        var t0=new DateTime(2027,1,1,0,0,20,680);
        var rt=TimeWindow.At(Period.Live,t0);Grain grain;
        Assert(rt.Start==new DateTime(2026,12,31,23,59,20) && rt.End==new DateTime(2027,1,1,0,0,20),"live across year");
        var ticks=rt.Edges(out grain);Assert(ticks.Count==61 && grain==Grain.Second,"60 second bins");
        var hour=TimeWindow.At(Period.Hour,t0);
        Assert(hour.Start==new DateTime(2027,1,1) && hour.Step(-1).Start==new DateTime(2026,12,31,23,0,0) &&
           hour.Edges(out grain).Count==61 && grain==Grain.Minute,"natural hour");
        Assert(TimeWindow.At(Period.Day,t0).Edges(out grain).Count==25 && grain==Grain.Hour,"day");
        Assert(week.Edges(out grain).Count==8 && grain==Grain.Day,"week");
        Assert(TimeWindow.At(Period.Month,new DateTime(2024,2,15)).Edges(out grain).Count==30,"month");
        Assert(TimeWindow.At(Period.Year,t0).Edges(out grain).Count==13 && grain==Grain.Month,"year");
        TimeWindow customValue;string error;
        Assert(TimeWindow.TryCustom("2026-12-31","23:59:58","2027-01-01","0:00:03",out customValue,out error) &&
            (customValue.End-customValue.Start).TotalSeconds==5,"cross-year custom "+error);
        Assert(TimeWindow.TryCustom("2024/2/29","00:00","2024.02.29","24:00",out customValue,out error) &&
            customValue.End==new DateTime(2024,3,1),"leap day 24:00 "+error);
        Assert(TimeWindow.TryCustom("2023-12-31","01:00","2025-01-02","02:00",out customValue,out error) &&
            (customValue.End-customValue.Start).TotalHours==368*24+1,"multi-year support");
        string[][] bad={
            new[]{"2026-02-29","00:00","2026-03-01","01:00"},
            new[]{"2100-02-29","00:00","2100-03-01","01:00"},
            new[]{"2027-01-01","00:00","2026-12-31","23:59:59"},
            new[]{"2027-01-01","00:00","2027-01-01","00:00"},
            new[]{"2027-01-01","24:00","2027-01-02","02:00"},
            new[]{"2027-01-01","23:61","2027-01-02","02:00"},
            new[]{"2027-01-01","23:00","2027-01-02","24:00:01"},
            new[]{"2027-01-01","23:50","2027-01-02","12:34:60"},
            new[]{"2027-01-01","23:50","","12:34"},
            new[]{"2027-13-01","23:50","2028-01-02","12:34"},
            new[]{"2027-01-01","16:50","2027-01-01","17:00xxx"}};
        foreach(var pair in bad)Assert(!TimeWindow.TryCustom(pair[0],pair[1],pair[2],pair[3],out customValue,out error) &&
            !String.IsNullOrEmpty(error),"invalid input: "+String.Join(" ",pair));
        audit.Add("All seven periods, valid 24:00 and multi-year input, "+bad.Length+" invalid inputs passed");
        var log=new Journal(Path.Combine(home,"boundaries-"+Guid.NewGuid().ToString("N")));
        var observations=new List<Span>{
            new Span(monday.AddSeconds(-1),monday,"before"),
            new Span(monday,monday.AddSeconds(5),"first"),
            new Span(hour.Start.AddSeconds(-5),hour.Start.AddSeconds(2),"cross"),
            new Span(hour.Start.AddSeconds(2),hour.Start.AddSeconds(65),"adjacent"),
            new Span(week.End.AddSeconds(-1),week.End,"last"),
            new Span(week.End,week.End.AddSeconds(3),"after")};
        foreach(var s in observations)log.Save(s);
        var actual=log.Read(week.Start,week.End,null);
        Assert(actual.Count==4 && actual.Sum(s=>s.Seconds)==76,"weekly total");
        Assert(Journal.Buckets(actual,week.Edges(out grain)).SequenceEqual(new[]{5d,0d,0d,5d,65d,0d,1d}),"cross-year bars");
        var slice=log.Read(hour.Start.AddSeconds(-2),hour.Start.AddSeconds(3),null);
        Assert(slice.Count==2&&slice[0].Seconds==4&&slice[1].Seconds==1,"custom clipped both ends");
        Assert(log.Read(hour.Start,hour.Start.AddSeconds(2),null).Single().Key=="cross","exclusive upper bound");
        Assert(log.Read(hour.Start.AddSeconds(2),hour.Start.AddSeconds(3),null).Single().Key=="adjacent","inclusive lower bound");
        var liveRows=log.Read(rt.Start,rt.End,null);
        Assert(liveRows.Sum(s=>s.Seconds)==25 && Journal.Buckets(liveRows,ticks).Sum()==25,"live clipped");
        log.Checkpoint(observations.Last());
        Assert(log.Read(monday.AddDays(-1),week.End.AddDays(1),log.Peek()).Sum(s=>s.Seconds)==80,"dedupe checkpoint and daily mirrors");
        var extra=new Span(week.End.AddSeconds(3),week.End.AddSeconds(4.125),"extra");
        log.Save(extra);observations.Add(extra);
        Assert(log.Read(week.End,week.End.AddSeconds(5),null).Sum(s=>s.Seconds)==4.125,"incremental cache");
        audit.Add("7-day fixture 5+0+0+5+65+0+1 = 76 s, custom cut 4+1 = 5 s, live cut = 25 s");
        var rnd=new Random(20261228);
        var choices=new int[]{1,3,59,60,61,180,300,301,899,900,901,3599,3600,3601,10800,21600,21601,86399,86400,86401,604800,31*86400,46*86400,365*86400,366*86400,748*86400,1600*86400};
        int cases=0,binCount=0;
        for(int i=0;i<2700;i++){
            var pivot=observations[i%observations.Count].A;
            int len=choices[i%choices.Length];
            var a=pivot.AddSeconds(-rnd.Next(0,len+1));
            var b=a.AddSeconds(len);var p=new TimeWindow(Period.Custom,a,b);
            var boundaries=p.Edges(out grain);var selected=log.Read(a,b,null);
            var sums=Journal.Buckets(selected,boundaries);
            Assert(boundaries.First()==a && boundaries.Last()==b,"edge extent");
            double expected=observations.Sum(s=>Overlap(s,a,b));
            Assert(Near(expected,sums.Sum())&&Near(expected,selected.Sum(s=>s.Seconds)),"total conservation "+i);
            for(int j=0;j<sums.Length;j++){
                DateTime l=boundaries[j],r=boundaries[j+1];
                Assert(l<r && Near(sums[j],observations.Sum(s=>Overlap(s,l,r))),"bucket overlap "+i+" "+j);
                binCount++;
            }
            cases++;
        }
        audit.Add("Independent tick intersection checks = "+cases+" intervals / "+binCount+" buckets");
        clockOverride=new DateTime(2026,12,29,19,38,35);
        rec.Paused=false;rec.Current="test";demo=true;page=0;follow=true;
        SelectPeriod(Period.Week);
        Assert(window.Label()==week.Label(),"week UI");
        Move(-1);Assert(to==monday,"previous week");Move(1);Assert(follow&&from==monday,"current week");
        Drill(monday,monday.AddDays(1));Assert(range==Period.Day && from==monday,"week to day");
        Drill(monday.AddHours(23),monday.AddDays(1));Assert(range==Period.Hour && from.Hour==23,"day to hour");
        Move(1);Assert(from==monday.AddDays(1),"hour across midnight");
        Move(-1);Assert(from==monday.AddHours(23),"previous hour");
        Drill(from.AddMinutes(17),from.AddMinutes(18));Assert(range==Period.Custom && page==2&&(to-from).TotalMinutes==1,"minute to timeline");
        var old=custom;
        editFields[0].Text="2026-02-29";
        applyRange.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(custom==old && customDirty && customHint.Text.Contains("无效")&&!exportButton.IsEnabled,"invalid editor retained");
        editFields[0].Text="2026-12-31";editFields[1].Text="23:59:58";
        editFields[2].Text="2027-01-01";editFields[3].Text="00:00:03";
        applyRange.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(!customDirty && from==new DateTime(2026,12,31,23,59,58) && (to-from).TotalSeconds==5,"custom apply");
        Navigate(1);Assert((to-from).TotalSeconds==5,"custom shared across pages");
        page=0;SelectPeriod(Period.Live);
        Assert(to==Clock && (to-from).TotalSeconds==60,"live page");
        var previous=to;clockOverride=Clock.AddSeconds(1);AutoRefresh(1);Assert(to==previous.AddSeconds(1),"rolling second");
        SelectPeriod(Period.Hour);clockOverride=Clock.AddHours(1);AutoRefresh(10);
        Assert(from.Hour==20 && from.Minute==0 && to.Hour==21,"hour rollover");
        simulatedStartup=true;Navigate(3);
        Assert(Startup(),"simulated startup");ToggleStartup();Assert(!Startup(),"startup off");ToggleStartup();Assert(Startup(),"startup on");
        audit.Add("Drill-down, previous/next, invalid draft, applied range, shared navigation, rolling time and startup states passed");
        File.WriteAllLines(Path.Combine(home,"period-tests.txt"),audit);
        page=0;follow=true;clockOverride=null;custom=new TimeWindow(Period.Custom,DateTime.Today.AddDays(-6),DateTime.Today.AddDays(1));
    }
}
}

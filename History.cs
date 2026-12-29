using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using H=System.Windows.HorizontalAlignment;

namespace ScreenTime {
public partial class Desk {
    sealed class Visit {
        public int Page,Count;
        public Period Range;
        public bool Follow,Demo;
        public DateTime Anchor;
        public TimeWindow Custom;
        public string Filter;
        public bool Same(Visit a){
            return Page==a.Page && Range==a.Range && Follow==a.Follow && Demo==a.Demo && Filter==a.Filter &&
                (Follow || Anchor==a.Anchor) && (Range!=Period.Custom || (Custom.Start==a.Custom.Start && Custom.End==a.Custom.End));
        }
    }
    Visit currentVisit;
    readonly List<Visit> backTrail=new List<Visit>(),nextTrail=new List<Visit>();
    static void SaveVisit(List<Visit> trail,Visit entry){
        if(trail.Count>=80)trail.RemoveAt(0);
        trail.Add(entry);
    }
    void RememberView(){
        var next=new Visit{Page=page,Range=range,Anchor=anchor,Follow=follow,Custom=custom,Filter=filter,Demo=demo,Count=limit};
        if(currentVisit!=null){
            if(currentVisit.Demo!=demo){backTrail.Clear();nextTrail.Clear();HidePanel();}
            else if(!currentVisit.Same(next)){SaveVisit(backTrail,currentVisit);nextTrail.Clear();}
        }
        currentVisit=next;
    }
    void Travel(bool forward){
        if(BlockMigrationInput())return;
        var source=forward?nextTrail:backTrail;
        if(source.Count==0)return;
        HidePanel();
        currentVisit.Count=limit;
        SaveVisit(forward?backTrail:nextTrail,currentVisit);
        var dest=source[source.Count-1];source.RemoveAt(source.Count-1);
        currentVisit=dest;
        page=dest.Page;range=dest.Range;anchor=dest.Anchor;follow=dest.Follow;
        custom=dest.Custom;filter=dest.Filter;limit=dest.Count;
        Refresh();
    }

    sealed class DayResult {
        public string Key,Title,DateText,SearchText;
        public DateTime Day;
        public double Seconds;
    }
    static IEnumerable<DayResult> DayResults(DateTime day,IEnumerable<Span> spans){
        string stamp=day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        return spans.GroupBy(s=>s.Key).Select(g=>new DayResult{
            Key=g.Key,Title=Name(g.Key),Day=day,DateText=stamp,Seconds=g.Sum(s=>s.Seconds),
            SearchText=Name(g.Key)+" "+Short(g.Key)+" "+g.Key+".exe "+stamp
        }).OrderByDescending(x=>x.Seconds).ThenBy(x=>x.Key);
    }
    // Search a read-only snapshot, without running recovery or touching the listener's cache.
    static List<DayResult> SearchIndex(string data,DateTime until,CancellationToken cancel,string backup=null){
        var log=new Journal(data,backup,null);
        var pending=log.Peek();
        var dates=log.Dates(new DateTime(1970,1,1),until).Concat(new[]{until.Date});
        if(pending!=null)dates=dates.Concat(new[]{pending.A.Date});
        var found=new List<DayResult>();
        foreach(var day in dates.Distinct().OrderByDescending(d=>d)){
            cancel.ThrowIfCancellationRequested();
            if(day>=until)continue;
            var rows=new Journal(data,backup,null).Read(day,Journal.Min(day.AddDays(1),until),pending);
            found.AddRange(DayResults(day,rows));
        }
        return found;
    }
    CancellationTokenSource query;
    List<DayResult> matches;
    readonly List<Button> choices=new List<Button>();
    int highlighted;
    string searchError="";
    void StopSearch(){
        if(query!=null)query.Cancel();
        query=null;matches=null;choices.Clear();
    }
    async void OpenSearch(){
        if(BlockMigrationInput())return;
        if(activePanel==PanelKind.Search){if(!qa&&!searchField.IsKeyboardFocused)searchField.Focus();return;}
        HidePanel();
        activePanel=PanelKind.Search;searchError="";
        searchHost.BorderBrush=C("#ED966B");
        PlacePanel();flyout.Visibility=Visibility.Visible;
        if(!qa && !searchField.IsKeyboardFocused)searchField.Focus();
        var token=new CancellationTokenSource();query=token;
        var stop=token.Token;
        var now=Clock;
        string directory=rec.Log.Dir,backup=rec.Log.Backup;
        RenderSearch();
        try{
            List<DayResult> items;
            if(demo){
                items=DayResults(now.Date,Example(now.Date,now.Date.AddDays(1))).ToList();
            }else if(offline){
                searchError="数据盘不可用，暂时无法搜索应用。";items=new List<DayResult>();
            }else if(qa && win==null){
                items=SearchIndex(directory,now,stop,backup);
            }else{
                items=await Task.Run(()=>SearchIndex(directory,now,stop,backup),stop);
            }
            if(query==token)matches=items;
        }catch(OperationCanceledException){}
        catch{if(query==token)searchError="读取记录失败，请检查数据目录。";}
        finally{
            if(query==token){query=null;if(activePanel==PanelKind.Search && !quitting)RenderSearch();}
            token.Dispose();
        }
    }
    static bool ContainsText(string value,string needle){
        return value.IndexOf(needle,StringComparison.OrdinalIgnoreCase)>=0;
    }
    void AddChoice(string title,string info,Action choose,string app=null){
        FrameworkElement label=Margin(Txt(title,14,Ink),0,0,12);
        if(app!=null){
            var entry=Cols(30,0);Put(entry,Badge(app,20),0);Put(entry,label,1);
            label=entry;
        }
        var row=Pair(label,Txt(info,12,Muted));
        var item=Btn(row,()=>{HidePanel();choose();},"Transparent",Ink,37,10);
        item.HorizontalContentAlignment=H.Stretch;
        System.Windows.Automation.AutomationProperties.SetName(item,title+" "+info);
        choices.Add(item);panelItems.Children.Add(item);
    }
    void ShowDay(DateTime day,string key){
        filter=key;page=2;
        Jump(Period.Day,day);
    }
    void RenderSearch(){
        choices.Clear();panelItems.Children.Clear();panelScroll.ScrollToTop();
        string q=searchField.Text.Trim();
        for(int i=0;i<pages.Length;i++){
            int selected=i;
            if(ContainsText(pages[i],q))AddChoice(pages[i],"页面",()=>Navigate(selected));
        }
        DateTime chosen;
        if(TimeWindow.TryDate(q,out chosen) && chosen<=Clock)AddChoice(Date(chosen,"yyyy-MM-dd"),"查看当天记录",()=>ShowDay(chosen,null));
        if(matches!=null){
            int count=0;
            string[] parts=q.Split(new[]{' ','\t','　'},StringSplitOptions.RemoveEmptyEntries);
            foreach(var match in matches){
                bool found=true;
                foreach(string part in parts)if(!ContainsText(match.SearchText,part)){found=false;break;}
                if(!found)continue;
                if(count==0)panelItems.Children.Add(Margin(Txt(demo?"示例记录":"应用记录",12,Muted),10,9,4,4));
                var hit=match;
                AddChoice(hit.Title,hit.DateText+"  ·  "+Dur(hit.Seconds),()=>ShowDay(hit.Day,hit.Key),hit.Key);
                if(++count>=50){
                    panelItems.Children.Add(Margin(Note("已显示最近 50 项，可按应用名称或日期缩小范围。"),10,6));break;
                }
            }
        }
        string hintText=searchError!=""?searchError:matches==null?"正在搜索本机记录…":
            choices.Count==0?"没有匹配记录，试试其他应用名称或日期。":"";
        if(hintText!="")panelItems.Children.Add(Margin(Note(hintText),10,8,8,8));
        highlighted=-1;HighlightResult(1);
    }
    void HighlightResult(int offset){
        if(choices.Count==0)return;
        if(highlighted>=0)choices[highlighted].Background=C("Transparent");
        highlighted=(highlighted+offset+choices.Count)%choices.Count;
        var choice=choices[highlighted];choice.Background=C(Tint);
        if(choice.IsLoaded)choice.BringIntoView();
    }
    void ChooseResult(){
        if(highlighted>=0 && highlighted<choices.Count)
            choices[highlighted].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
}

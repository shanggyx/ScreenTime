using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading;

namespace ScreenTime {
public partial class Desk {
    void CheckFrameLayout(){
        double width=frame.ActualWidth;
        bool compact=width<=1120;
        Func<FrameworkElement,Point> pos=v=>v.TranslatePoint(new Point(),frame);
        Assert(Math.Abs(captionBar.ActualHeight-61)<=1 && Math.Abs(headerBar.ActualHeight-44)<=1,"toolbar height");
        Assert(Math.Abs(pos(searchHost).X-(compact?311:329))<=2 && Math.Abs(searchHost.ActualWidth-(compact?200:262))<=1,"search position");
        Assert(Math.Abs(pos(controlGroup).X+controlGroup.ActualWidth+14-width)<=2,"window group padding");
        Assert(Math.Abs(controlGroup.ActualWidth-114)<=2 && Math.Abs(controlGroup.ActualHeight-34)<=2,"window group size");
        Assert(pos(searchHost).X+searchHost.ActualWidth<pos(bellButton).X,"search overlaps controls");
        Assert(new FrameworkElement[]{backButton,nextButton,searchHost,profileButton,bellButton,controlGroup}.All(
            element=>Math.Abs(pos(element).Y+element.ActualHeight/2-30)<2),"toolbar alignment");
        Assert(navItems.Length==5 && navItems.All(b=>b.ActualHeight>=39 && b.ActualWidth>=179),"navigation items clipped");
        Assert(pos(navItems[2]).Y+navItems[2].ActualHeight<pos(navItems[3]).Y,"sidebar groups overlap");
        Assert(pos(navItems.Last()).Y+navItems.Last().ActualHeight<pos(statusLabel).Y,"sidebar overlaps status");
    }
    void TestLiveToolbar(){
        if(!qa || !OnTestDesktop() || browsing)throw new Exception("non-test toolbar");
        int originalPage=page;
        OpenSearch();
        searchField.Text="test.exe 2026-01";
        WaitForState(()=>query==null,"search in background");
        Assert(choices.Count==1,"journal result count");
        ChooseResult();
        Assert(page==2 && filter=="test" && from==new DateTime(2026,1,1) && Filtered().Sum(s=>s.Seconds)==600,"open search result");
        backButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(page==originalPage && nextButton.IsEnabled,"return to update page");
        OpenSearch();HidePanel();
        Assert(query==null && choices.Count==0 && activePanel==PanelKind.None,"cancel search");
        File.WriteAllText(FilePathFor("toolbar-live.txt"),"Background search, process and date filter, result navigation, Back and cancellation passed.");
    }
    void TestToolbar(){
        if(!qa || win!=null)throw new Exception("isolated tests only");
        clockOverride=new DateTime(2026,12,29,14,38,55);
        range=Period.Day;follow=true;demo=false;Navigate(0);
        demo=true;Navigate(0);
        Assert(!backButton.IsEnabled && !nextButton.IsEnabled,"unexpected history");
        Jump(Period.Week,new DateTime(2025,12,30));
        var week=from;
        Navigate(1);Detail("code");Navigate(3);
        backButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(page==2 && filter=="code" && range==Period.Week && from==week,"lost app or time on Back");
        Travel(false);Assert(page==1 && filter==null,"lost prior page");
        nextButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(page==2 && filter=="code" && nextButton.IsEnabled,"lost Forward");
        Navigate(0);Assert(!nextButton.IsEnabled,"old history branch retained");
        SelectPeriod(Period.Day);
        OpenSearch();searchField.Text="VS Code";
        Assert(choices.Count==1 && activePanel==PanelKind.Search,"name alias search");
        Snapshot("toolbar-search",1152,810);
        ChooseResult();
        Assert(filter=="code" && page==2 && range==Period.Day && activePanel==PanelKind.None,"app result");
        OpenSearch();searchField.Text="2025-12-31";ChooseResult();
        Assert(page==2 && from==new DateTime(2025,12,31) && filter==null,"date result");
        OpenSearch();searchField.Text="设置";ChooseResult();Assert(page==3,"page result");
        OpenSearch();searchField.Text="no-such-application-00";
        Assert(choices.Count==0,"unexpected search hit");HidePanel();
        bellButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(activePanel==PanelKind.Messages && panelItems.Children.Count>=4,"notifications");
        profileButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(activePanel==PanelKind.User && panelItems.Children.Count>=4,"local user");
        HidePanel();
        var index=SearchIndex(rec.Log.Dir,Clock,CancellationToken.None);
        Assert(index.Any(x=>x.Key=="test" && x.Day==new DateTime(2026,1,1) && x.Seconds==600),"journal app index");
        demo=false;follow=true;range=Period.Day;clockOverride=null;Navigate(0);
        Assert(!backButton.IsEnabled && !nextButton.IsEnabled,"demo history leaked");
        File.WriteAllText(FilePathFor("toolbar-tests.txt"),"History, app filters, cross-year dates, search, privacy boundary, notifications and local profile passed.");
    }
}
}

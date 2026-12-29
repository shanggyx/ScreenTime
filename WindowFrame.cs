using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;

namespace ScreenTime {
public partial class Desk {
    const double SidebarWidth=218,TitleBarHeight=61,HeaderHeight=44,ResizeEdge=6;
    const string SidebarFill="#F5F5F3";
    const string MinGlyph="M1 6H12V7H1Z";
    const string MaxGlyph="M1.5 1.5H11.5V11.5H1.5Z";
    const string RestoreGlyph="M1.5 4.5H8.5V11.5H1.5Z M4.5 4.5V1.5H11.5V8.5H8.5";
    Grid frame;
    Grid captionBar,headerBar;
    Button minimizeButton,maximizeButton,closeButton;
    Button[] navItems;
    Path maximizeShape;

    static ControlTemplate WindowButtonTemplate(bool close){
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        var body=new FrameworkElementFactory(typeof(ContentPresenter));
        body.SetValue(FrameworkElement.VerticalAlignmentProperty,V.Center);
        body.SetValue(FrameworkElement.HorizontalAlignmentProperty,H.Center);
        border.AppendChild(body);
        var style=new ControlTemplate(typeof(Button)){VisualTree=border};
        foreach(bool down in new[]{false,true}){
            var state=new Trigger{Property=down?System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty:UIElement.IsMouseOverProperty,Value=true};
            state.Setters.Add(new Setter(Control.BackgroundProperty,C(close?(down?"#C42B1C":"#E45642"):(down?"#DDDEDF":"#E7E7E4"))));
            if(close)state.Setters.Add(new Setter(Control.ForegroundProperty,Brushes.White));
            style.Triggers.Add(state);
        }
        return style;
    }
    static void SetControlName(Button b,string label){
        b.ToolTip=label;
        AutomationProperties.SetName(b,label);
    }
    Button FrameButton(string label,string glyph,Action action,bool close=false){
        var symbol=new Path{Data=Geometry.Parse(glyph),Width=13,Height=13,StrokeThickness=1.08,
            Stretch=Stretch.None,SnapsToDevicePixels=true,IsHitTestVisible=false};
        var button=new Button{Width=34,Height=28,Background=Brushes.Transparent,Foreground=C("#565854"),
            Content=symbol,Template=WindowButtonTemplate(close),Focusable=false};
        symbol.SetBinding(Shape.StrokeProperty,new Binding("Foreground"){Source=button});
        if(glyph==MinGlyph){
            symbol.StrokeThickness=0;
            symbol.SetBinding(Shape.FillProperty,new Binding("Foreground"){Source=button});
        }
        SetControlName(button,label);
        button.Click+=delegate{if(win!=null)action();};
        WindowChrome.SetIsHitTestVisibleInChrome(button,true);
        return button;
    }
    void SetMaximized(bool maximized){
        maximizeShape.Data=Geometry.Parse(maximized?RestoreGlyph:MaxGlyph);
        SetControlName(maximizeButton,maximized?"还原":"最大化");
    }
    void BuildFrame(){
        frame=new Grid{UseLayoutRounding=true,Background=Brushes.White,SnapsToDevicePixels=true};
        TextElementStyle(frame);
        var shell=new DockPanel();frame.Children.Add(shell);
        captionBar=Cols(SidebarWidth,0);
        captionBar.Height=TitleBarHeight;
        Put(captionBar,Brand(),0);
        Put(captionBar,Toolbar(),1);
        DockPanel.SetDock(captionBar,Dock.Top);shell.Children.Add(captionBar);shell.Children.Add(root);
        InitFlyout();
        frame.SizeChanged+=delegate{FitToolbar();};
    }
    Border WindowControls(){
        var controls=Stack(true);
        minimizeButton=FrameButton("最小化",MinGlyph,()=>SystemCommands.MinimizeWindow(win));
        maximizeButton=FrameButton("最大化",MaxGlyph,()=>{
            if(win.WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(win);
            else SystemCommands.MaximizeWindow(win);
        });
        maximizeShape=(Path)maximizeButton.Content;
        closeButton=FrameButton(browsing?"关闭":"关闭到托盘","M1.5 1.5L11.5 11.5 M1.5 11.5L11.5 1.5",()=>SystemCommands.CloseWindow(win),true);
        controls.Children.Add(minimizeButton);controls.Children.Add(Margin(maximizeButton,3,0,3));controls.Children.Add(closeButton);
        var group=Box(controls,SidebarFill,11,2);group.BorderBrush=C("#EFEFEC");
        group.VerticalAlignment=V.Center;
        return group;
    }
    // A borderless maximized window otherwise extends past the monitor's work area.
    [StructLayout(LayoutKind.Sequential)]
    struct WindowLimits {
        public System.Drawing.Point reserved,maxSize,maxPosition,minTrackSize,maxTrackSize;
    }
    IntPtr ApplyWindowLimits(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled){
        const int WM_GETMINMAXINFO=0x24;
        if(message!=WM_GETMINMAXINFO || lParam==IntPtr.Zero)return IntPtr.Zero;
        var source=HwndSource.FromHwnd(hwnd);
        if(source==null || source.CompositionTarget==null || win==null)return IntPtr.Zero;
        var info=(WindowLimits)Marshal.PtrToStructure(lParam,typeof(WindowLimits));
        var screen=System.Windows.Forms.Screen.FromHandle(hwnd);
        var area=screen.WorkingArea;
        var dpi=source.CompositionTarget.TransformToDevice;
        info.maxPosition=new System.Drawing.Point(area.Left-screen.Bounds.Left,area.Top-screen.Bounds.Top);
        info.maxSize=new System.Drawing.Point(area.Width,area.Height);
        info.minTrackSize=new System.Drawing.Point(Math.Min(area.Width,(int)Math.Ceiling(win.MinWidth*dpi.M11)),
            Math.Min(area.Height,(int)Math.Ceiling(win.MinHeight*dpi.M22)));
        Marshal.StructureToPtr(info,lParam,false);
        handled=true;
        return IntPtr.Zero;
    }
    Window CreateWindow(){
        var window=new Window{Content=frame,Title=String.Empty,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.CanResize,
            Width=Math.Min(1170,SystemParameters.WorkArea.Width),Height=Math.Min(862,SystemParameters.WorkArea.Height),
            MinWidth=870,MinHeight=570,WindowStartupLocation=WindowStartupLocation.CenterScreen};
        AutomationProperties.SetName(window,browsing?"拾时统计窗口":"拾时");
        // WindowChrome lets Windows handle dragging, double-click and resizing.
        WindowChrome.SetWindowChrome(window,new WindowChrome{
            CaptionHeight=TitleBarHeight-ResizeEdge,ResizeBorderThickness=new Thickness(ResizeEdge),
            GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false
        });
        window.SourceInitialized+=delegate{
            var source=(HwndSource)PresentationSource.FromVisual(window);
            source.AddHook(ApplyWindowLimits);
        };
        window.StateChanged+=delegate{HidePanel();SetMaximized(window.WindowState==WindowState.Maximized);};
        window.PreviewKeyDown+=ToolbarKeys;
        window.PreviewMouseDown+=delegate{if(!flyout.IsMouseOver && !searchHost.IsMouseOver && !bellButton.IsMouseOver && !profileButton.IsMouseOver)HidePanel();};
        window.Deactivated+=delegate{HidePanel();};
        window.IsVisibleChanged+=delegate{if(!window.IsVisible)HidePanel();};
        return window;
    }
}
}

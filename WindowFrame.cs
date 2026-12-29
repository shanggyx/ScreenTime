using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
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
    // Use a common 24-unit drawing grid and round line caps at every scale.
    const string MinGlyph="M5 12H19";
    const string MaxGlyph="M5 3H19A2 2 0 0 1 21 5V19A2 2 0 0 1 19 21H5A2 2 0 0 1 3 19V5A2 2 0 0 1 5 3Z";
    const string RestoreGlyph="M4 8H14A2 2 0 0 1 16 10V20A2 2 0 0 1 14 22H4A2 2 0 0 1 2 20V10A2 2 0 0 1 4 8Z "+
        "M8 4A2 2 0 0 1 10 2H20A2 2 0 0 1 22 4V14A2 2 0 0 1 20 16";
    const string CloseGlyph="M6 6L18 18M6 18L18 6";
    Grid frame;
    Grid captionBar,headerBar;
    Button minimizeButton,maximizeButton,closeButton;
    Button[] navItems;
    Path maximizeShape;

    static Style WindowButtonStyle(bool close){
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        var body=new FrameworkElementFactory(typeof(ContentPresenter));
        body.SetValue(FrameworkElement.VerticalAlignmentProperty,V.Center);
        body.SetValue(FrameworkElement.HorizontalAlignmentProperty,H.Center);
        border.AppendChild(body);
        // Local button colors would take precedence over hover and press triggers.
        var style=new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty,new ControlTemplate(typeof(Button)){VisualTree=border}));
        style.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
        style.Setters.Add(new Setter(Control.ForegroundProperty,C(ToolInk)));
        style.Setters.Add(new Setter(FrameworkElement.CursorProperty,Cursors.Hand));
        style.Setters.Add(new Setter(FrameworkElement.ForceCursorProperty,true));
        foreach(bool down in new[]{false,true}){
            var state=new Trigger{Property=down?System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty:UIElement.IsMouseOverProperty,Value=true};
            state.Setters.Add(new Setter(Control.BackgroundProperty,C(close?(down?"#C42B1C":"#E45642"):(down?"#DDDEDF":"#E7E7E4"))));
            state.Setters.Add(new Setter(Control.ForegroundProperty,close?Brushes.White:C("#161713")));
            style.Triggers.Add(state);
        }
        var disabled=new Trigger{Property=UIElement.IsEnabledProperty,Value=false};
        disabled.Setters.Add(new Setter(FrameworkElement.CursorProperty,Cursors.Arrow));
        disabled.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.Transparent));
        style.Triggers.Add(disabled);
        return style;
    }
    static void SetControlName(Button b,string label){
        b.ToolTip=label;
        AutomationProperties.SetName(b,label);
    }
    Button FrameButton(string label,string glyph,Action action,bool close=false){
        double scale=(glyph==MaxGlyph?13.0:16.0)/24;
        var symbol=new Path{Data=Geometry.Parse(glyph),Width=24,Height=24,StrokeThickness=2,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
            Stretch=Stretch.None,LayoutTransform=new ScaleTransform(scale,scale),IsHitTestVisible=false};
        var button=new Button{Width=34,Height=28,Content=symbol,Style=WindowButtonStyle(close),Focusable=false};
        symbol.SetBinding(Shape.StrokeProperty,new Binding("Foreground"){Source=button});
        SetControlName(button,label);
        button.Click+=delegate{if(!BlockMigrationInput() && win!=null)action();};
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
        shell=new DockPanel();frame.Children.Add(shell);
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
        closeButton=FrameButton(browsing?"关闭":"关闭到托盘",CloseGlyph,()=>SystemCommands.CloseWindow(win),true);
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
        const int WM_GETMINMAXINFO=0x24,WM_SYSCOMMAND=0x112;
        if(message==WM_SYSCOMMAND && MigrationLocked && !quitting){
            long cmd=wParam.ToInt64()&0xfff0;
            // Cover the system menu and taskbar too. A minimized window may
            // still be restored to see progress. Never block session shutdown.
            if(cmd==0xf000 || cmd==0xf010 || cmd==0xf020 || cmd==0xf030 || cmd==0xf060 ||
                (cmd==0xf120 && win!=null && win.WindowState!=WindowState.Minimized)){
                handled=BlockMigrationInput();return IntPtr.Zero;
            }
        }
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
        ProtectWindow(window);
        window.PreviewKeyDown+=ToolbarKeys;
        window.PreviewMouseDown+=delegate{if(!flyout.IsMouseOver && !searchHost.IsMouseOver && !bellButton.IsMouseOver && !profileButton.IsMouseOver)HidePanel();};
        window.Deactivated+=delegate{HidePanel();};
        window.IsVisibleChanged+=delegate{if(!window.IsVisible)HidePanel();};
        return window;
    }
}
}

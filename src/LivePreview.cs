using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

// Windows composes the live client area directly into our window. No frame
// copies, capture sessions or FFmpeg processes are needed for the preview.
internal sealed class LivePreview {
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    // dwmapi.h uses byte packing, including the BOOL fields after opacity.
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Properties {
        public uint Flags;
        public Rect Destination,Source;
        public byte Opacity;
        public int Visible,ClientOnly;
    }
    const uint DestinationRect=1, Visible=8, ClientOnly=16;
    [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr src,out IntPtr thumbnail);
    [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail,ref Properties properties);
    [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32")] static extern bool ScreenToClient(IntPtr hwnd,ref System.Drawing.Point pt);
    [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);

    readonly Window host;
    readonly ComboBox windows;
    readonly Border frame;
    readonly Grid viewport;
    readonly StackPanel hint;
    readonly TextBlock message;
    readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
    IntPtr dest,thumbnail;
    Rect last;
    internal bool Active {get {return thumbnail!=IntPtr.Zero;}}

    internal LivePreview(Window window,ComboBox picker) {
        host=window; windows=picker;
        frame=(Border)host.FindName("PreviewFrame");
        viewport=(Grid)host.FindName("Viewport");
        hint=(StackPanel)host.FindName("PreviewHint");
        message=(TextBlock)host.FindName("PreviewMessage");
        var toggle=(Button)host.FindName("TogglePreview");
        AutomationProperties.SetName(toggle,"Hide preview");
        toggle.Click+=delegate {
            bool show=frame.Visibility!=Visibility.Visible;
            frame.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            string label=show?"Hide preview":"Show preview";
            ((TextBlock)host.FindName("PreviewToggleText")).Text=label;
            AutomationProperties.SetName(toggle,label);
            Refresh();
        };
        // Only check source geometry and availability. DWM updates the image.
        timer.Interval=TimeSpan.FromMilliseconds(500);
        timer.Tick+=delegate {Refresh();};
        host.SourceInitialized+=delegate {dest=new WindowInteropHelper(host).Handle;};
        host.Loaded+=delegate {Refresh();};
        host.StateChanged+=delegate {Refresh();};
        host.Closed+=delegate {timer.Stop();Release();dest=IntPtr.Zero;};
        viewport.SizeChanged+=delegate {Refresh();};
        windows.SelectionChanged+=delegate {Release();Refresh();};
        frame.Height=Math.Max(88,Math.Min(270,SystemParameters.WorkArea.Height-580));
    }
    void Release() {
        if(Active) DwmUnregisterThumbnail(thumbnail);
        thumbnail=IntPtr.Zero;
        last=new Rect();
    }
    void Placeholder(string text) {
        Release();
        message.Text=text;
        hint.Visibility=Visibility.Visible;
    }
    void Refresh() {
        var src=windows.SelectedItem as SourceWindow;
        if(dest==IntPtr.Zero || host.WindowState==WindowState.Minimized ||
           frame.Visibility!=Visibility.Visible || !host.IsLoaded || src==null) {
            timer.Stop();
            Placeholder("Choose a window to see a live preview");
            return;
        }
        uint pid;
        if(GetWindowThreadProcessId(src.Handle,out pid)==0 || pid!=src.Pid) {
            timer.Stop();
            Placeholder("Window closed. Choose another window.");
            if(windows.IsEnabled) windows.SelectedIndex=-1;
            return;
        }
        if(!timer.IsEnabled) timer.Start();
        Rect size;
        if(IsIconic(src.Handle)||!IsWindowVisible(src.Handle)||!GetClientRect(src.Handle,out size)||
           size.Right<1 || size.Bottom<1) {
            Placeholder("Restore the selected window to see the preview");
            return;
        }
        if(viewport.ActualWidth<1 || viewport.ActualHeight<1 || !viewport.IsVisible) {
            Release();return;
        }
        // PointToScreen converts WPF units to pixels, including display scaling.
        var a=viewport.PointToScreen(new Point(0,0));
        var b=viewport.PointToScreen(new Point(viewport.ActualWidth,viewport.ActualHeight));
        var origin=new System.Drawing.Point((int)Math.Round(a.X),(int)Math.Round(a.Y));
        if(!ScreenToClient(dest,ref origin)) {Placeholder("Preview unavailable");return;}
        double scale=Math.Min((b.X-a.X)/size.Right,(b.Y-a.Y)/size.Bottom);
        int width=Math.Max(1,(int)Math.Round(size.Right*scale));
        int height=Math.Max(1,(int)Math.Round(size.Bottom*scale));
        int x=origin.X+(int)Math.Round((b.X-a.X-width)/2);
        int y=origin.Y+(int)Math.Round((b.Y-a.Y-height)/2);
        var rect=new Rect {Left=x,Top=y,Right=x+width,Bottom=y+height};
        if(Active && last.Equals(rect)) return;
        if(!Active && DwmRegisterThumbnail(dest,src.Handle,out thumbnail)<0) {
            Placeholder("Preview unavailable. You can still try recording.");
            return;
        }
        var props=new Properties {Flags=DestinationRect|Visible|ClientOnly,
            Destination=rect,Visible=1,ClientOnly=1};
        if(DwmUpdateThumbnailProperties(thumbnail,ref props)<0) {
            Placeholder("Preview unavailable. You can still try recording.");
            return;
        }
        last=rect;
        hint.Visibility=Visibility.Collapsed;
    }
}

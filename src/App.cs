using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Shapes;
using Path=System.IO.Path;

internal class SourceWindow {
    public string Title {get;set;}
    public ImageSource Icon {get;set;}
    public IntPtr Handle;
    public uint Pid;
    delegate bool EnumProc(IntPtr hwnd,IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc cb,IntPtr data);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern int GetWindowLongW(IntPtr hwnd,int index);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder s,int n);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int name,out int value,int size);
    static readonly Dictionary<string,ImageSource> icons=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
    static ImageSource GetIcon(uint pid) {
        try {
            string file;
            using(var p=Process.GetProcessById((int)pid)) file=p.MainModule.FileName;
            ImageSource value;
            if(icons.TryGetValue(file,out value)) return value;
            using(var ico=System.Drawing.Icon.ExtractAssociatedIcon(file)) {
                if(ico!=null) {
                    value=Imaging.CreateBitmapSourceFromHIcon(ico.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    value.Freeze(); icons[file]=value; return value;
                }
            }
        } catch {}
        return Imaging.CreateBitmapSourceFromHIcon(System.Drawing.SystemIcons.Application.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
    }
    public static List<SourceWindow> List() {
        var list=new List<SourceWindow>();
        int self=Process.GetCurrentProcess().Id;
        EnumWindows(delegate(IntPtr h,IntPtr data) {
            uint pid; GetWindowThreadProcessId(h,out pid);
            if(pid==self||pid==0||!IsWindowVisible(h)||(GetWindowLongW(h,-20)&0x80)!=0) return true;
            int hidden;
            if(DwmGetWindowAttribute(h,14,out hidden,4)==0 && hidden!=0) return true;
            var caption=new StringBuilder(1024);
            if(GetWindowText(h,caption,caption.Capacity)<1) return true;
            string title=caption.ToString().Trim();
            if(title.Length!=0 && title!="Program Manager")
                list.Add(new SourceWindow{Handle=h,Pid=pid,Title=title});
            return true;
        },IntPtr.Zero);
        foreach(var entry in list) entry.Icon=GetIcon(entry.Pid);
        list.Sort((a,b)=>StringComparer.CurrentCultureIgnoreCase.Compare(a.Title,b.Title));
        return list;
    }
}

internal class App {
    [DllImport("FlowCapture.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.I1)]
    static extern bool PickFolder(IntPtr parent,string initial,StringBuilder path,int length);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32")] static extern bool GetClientRect(IntPtr hwnd,out Bounds bounds);
    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left,Top,Right,Bottom; }
    readonly string config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CatchMyFlow","folder.txt");
    string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"CatchMyFlow");
    internal Window window;
    ComboBox windows;
    Button action,saved;
    TextBlock caption,time,format;
    string last;
    ManualResetEvent stopping,paused;
    bool closeAfter,shortcut;
    IntPtr hwnd;
    string details;
    const int PauseId=77;
    readonly SolidColorBrush accent=Brush("#FF625C"),dim=Brush("#3A404C"),green=Brush("#68D5AA");
    static SolidColorBrush Brush(string hex){return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);}
    T Find<T>(string name) where T:class {return (T)window.FindName(name);}
    Button Btn(string name){return Find<Button>(name);}
    internal App() {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
            window=(Window)XamlReader.Load(stream);
        WindowChrome.SetWindowChrome(window,new WindowChrome {CaptionHeight=0,ResizeBorderThickness=new Thickness(0),
            GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(0),UseAeroCaptionButtons=false});
        windows=Find<ComboBox>("Windows"); action=Btn("Action"); saved=Btn("Saved");
        caption=Find<TextBlock>("Caption"); time=Find<TextBlock>("Time"); format=Find<TextBlock>("Format");
        var assembly=Assembly.GetExecutingAssembly();
        string version=assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
        string copyright=assembly.GetCustomAttribute<AssemblyCopyrightAttribute>().Copyright;
        Find<TextBlock>("Credits").Text="v"+version+"   ·   "+copyright;
        Btn("License").Click+=delegate {
            using(var reader=new StreamReader(assembly.GetManifestResourceStream("LICENSE")))
                MessageBox.Show(window,reader.ReadToEnd(),"CatchMyFlow™ v"+version,MessageBoxButton.OK);
        };
        Find<Grid>("Header").MouseLeftButtonDown+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e) {
            if(e.LeftButton==System.Windows.Input.MouseButtonState.Pressed) window.DragMove();
        };
        Btn("Minimize").Click+=delegate {window.WindowState=WindowState.Minimized;};
        Btn("Exit").Click+=delegate {window.Close();};
        window.SourceInitialized+=delegate {
            int rounded=2;
            hwnd=new WindowInteropHelper(window).Handle;
            DwmSetWindowAttribute(hwnd,33,ref rounded,4);
            HwndSource.FromHwnd(hwnd).AddHook(OnMessage);
        };
        for(int i=0;i<16;++i) Find<StackPanel>("Level").Children.Add(new Rectangle {
            Fill=dim,RadiusX=1,RadiusY=1,Width=4,Height=11,Margin=new Thickness(2,0,0,0)});
        try { if(File.Exists(config)) {string f=File.ReadAllText(config);if(Path.IsPathRooted(f)) folder=f;} } catch {}
        SetFolder();
        Btn("Refresh").Click+=delegate {Reload();windows.IsDropDownOpen=true;};
        window.Activated+=delegate {if(stopping==null && !windows.IsDropDownOpen) Reload();};
        Btn("Browse").Click+=delegate {
            try {
                var path=new StringBuilder(32768);
                if(PickFolder(new WindowInteropHelper(window).Handle,folder,path,path.Capacity)) {
                    folder=path.ToString(); SetFolder();saved.Visibility=Visibility.Collapsed;
                    Directory.CreateDirectory(Path.GetDirectoryName(config));File.WriteAllText(config,folder);
                }
            } catch(Exception e){Error(e.Message);}
        };
        Btn("Folder").Click+=delegate {
            try { Directory.CreateDirectory(folder); Process.Start("explorer.exe","\""+folder+"\""); }
            catch(Exception e){Error(e.Message);}
        };
        saved.Click+=delegate { if(File.Exists(last)) Process.Start("explorer.exe","/select,\""+last+"\"");else Error("This file has been moved or deleted."); };
        windows.SelectionChanged+=delegate { if(stopping==null) {action.IsEnabled=windows.SelectedIndex>=0;Preview();} };
        Btn("Pause").Click+=delegate { TogglePause(); };
        action.Click+=delegate { if(stopping==null) Start(); else Stop(); };
        window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
            if(stopping!=null){e.Cancel=true; closeAfter=true; Stop();}
        };
    }
    void Reload() {
        var old=windows.SelectedItem as SourceWindow;
        var entries=SourceWindow.List();
        windows.ItemsSource=entries;
        windows.SelectedItem=old==null?null:entries.Find(x=>x.Handle==old.Handle&&x.Pid==old.Pid);
        action.IsEnabled=windows.SelectedIndex>=0;
        windows.ToolTip=entries.Count==0?"Open an app, then refresh the list.":null;
    }
    void SetFolder() {
        string show=folder;
        if(show.Length>42) show=show.Substring(0,12)+"…"+show.Substring(show.Length-28);
        Find<TextBlock>("Directory").Text=show;
        Btn("Folder").ToolTip="Open "+folder;
    }
    void Error(string msg) {MessageBox.Show(window,msg,"CatchMyFlow",MessageBoxButton.OK,MessageBoxImage.Warning);}
    void Level(int peak) {
        int lit=peak<=1?0:Math.Max(1,16+(int)(5*Math.Log10(peak/32768.0)));
        int i=0;
        foreach(Rectangle r in Find<StackPanel>("Level").Children) {r.Fill=i<lit?(i>13?accent:green):dim;++i;}
    }
    IntPtr OnMessage(IntPtr handle,int msg,IntPtr key,IntPtr param,ref bool handled) {
        if(msg==0x312 && key.ToInt32()==PauseId && shortcut) {handled=true;TogglePause();}
        return IntPtr.Zero;
    }
    int Rate() {
        foreach(int n in new[]{30,60,120}) if(Find<RadioButton>("Rate"+n).IsChecked==true) return n;
        return 0;
    }
    void Preview() {
        var src=windows.SelectedItem as SourceWindow;
        Bounds b;
        format.Text=src!=null && GetClientRect(src.Handle,out b) && b.Right>0 && b.Bottom>0
            ?b.Right+" × "+b.Bottom+"   ·   MKV":"Native resolution   ·   MKV";
    }
    void RenderPause(bool waiting) {
        var button=Btn("Pause");
        var tint=waiting?Brush("#FFD27B"):Brush("#F6F7F9");
        var text=Find<TextBlock>("PauseText");
        text.Text=waiting?"RESUME":"PAUSE";
        text.Foreground=tint;
        AutomationProperties.SetName(button,text.Text);
        var symbol=Find<System.Windows.Shapes.Path>("PauseIcon");
        symbol.Data=Geometry.Parse(waiting?"M0,0 L14,8 0,16 Z":"M0,0 H5 V15 H0 Z M9,0 H14 V15 H9 Z");
        symbol.Fill=tint;
        Find<Ellipse>("Light").Fill=waiting?tint:accent;
        format.Foreground=waiting?tint:Brush("#B2B8C6");
        format.Text=waiting?"Paused":details;
        window.Title=waiting?"Paused  ·  CatchMyFlow":"CatchMyFlow";
        if(waiting) Level(0);
    }
    void TogglePause() {
        if(stopping==null || stopping.WaitOne(0) || !Btn("Pause").IsEnabled) return;
        bool waiting=!paused.WaitOne(0);
        if(waiting) paused.Set(); else paused.Reset();
        RenderPause(waiting);
    }
    void Mode(bool running) {
        Find<Panel>("Rates").IsEnabled=!running;
        Btn("Pause").Visibility=running?Visibility.Visible:Visibility.Collapsed;
        Btn("Pause").IsEnabled=false;
        if(!running && shortcut) {UnregisterHotKey(hwnd,PauseId);shortcut=false;}
        Find<TextBlock>("Shortcut").Visibility=Visibility.Collapsed;
        details=Rate()==0?"Measuring frame rate…":"Starting…";
        RenderPause(false);
        windows.IsEnabled=Btn("Refresh").IsEnabled=Btn("Browse").IsEnabled=!running;
        action.IsEnabled=true;
        caption.Text=running?"STOP":"RECORD";
        AutomationProperties.SetName(action,caption.Text);
        Find<Border>("Symbol").CornerRadius=new CornerRadius(running?3:9);
        Find<Ellipse>("Light").Fill=running?accent:Brush("#828A9C");
        Find<TextBlock>("Sound").Text="App audio";
        if(!running) Preview();
        if(running) {saved.Visibility=Visibility.Collapsed;time.Text="00:00:00";}
        else Level(0);
    }
    void Stop() {
        stopping.Set(); action.IsEnabled=Btn("Pause").IsEnabled=false; caption.Text="Saving…";
    }
    async void Start() {
        var source=windows.SelectedItem as SourceWindow;
        if(source==null) return;
        var cancel=stopping=new ManualResetEvent(false);
        var pause=paused=new ManualResetEvent(false);
        int rate=Rate();
        Mode(true);
        var output=Path.Combine(folder,"Capture "+DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff")+".mkv");
        try {
            Directory.CreateDirectory(folder);
            int code=await Task.Run(delegate {
                return Recorder.Run(source.Handle,source.Pid,output,cancel,pause,rate,delegate(int w,int h,int frames,int peak,int fps,int changes) {
                    window.Dispatcher.BeginInvoke(new Action(delegate {
                        if(stopping!=cancel || cancel.WaitOne(0) || pause.WaitOne(0)) return;
                        if(frames==0) {
                            Btn("Pause").IsEnabled=true;
                            shortcut=RegisterHotKey(hwnd,PauseId,0x4003,0x50);
                            if(shortcut) Find<TextBlock>("Shortcut").Visibility=Visibility.Visible;
                        }
                        time.Text=TimeSpan.FromSeconds(frames/fps).ToString(@"hh\:mm\:ss");
                        details=w+" × "+h+"   ·   "+(changes<0?"":changes+" distinct   ·   ")+"MKV "+fps+" fps";
                        format.ToolTip="Distinct frames in the last second and the recording frame rate. A static scene can show zero distinct frames.";
                        format.Text=details;
                        Level(peak);
                    }));
                });
            });
            if(code!=1) {
                last=output;
                saved.Content=(code==2?"Window closed":code==3?"Window minimised":"Recording saved")+"   ·   Show file  ↗";
                saved.ToolTip=output;
                saved.Visibility=Visibility.Visible;
            }
        } catch(Exception ex) {Error(ex.Message);}
        finally {
            stopping=null;paused=null;cancel.Dispose();pause.Dispose();Mode(false);
            if(closeAfter) window.Close();
        }
    }
    [STAThread] public static void Main() {
        try {
            var application=new Application(); var app=new App(); application.Run(app.window);
        } catch(Exception ex) {MessageBox.Show(ex.GetBaseException().Message,"CatchMyFlow");}
    }
}

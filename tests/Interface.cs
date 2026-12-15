using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
class InterfaceTest {
    [DllImport("user32")] static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,int flags);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr handle);
    // Print the test app's client area, including its DWM layer. GDI does
    // not guarantee valid alpha, so use RGB for the composed screenshots.
    static int ComposedSnapshot(string file) {
        var source=(SourceWindow)((ComboBox)win.FindName("Windows")).SelectedItem;
        if(source==null || source.Pid!=player.Id) throw new Exception("Test source changed");
        var handle=new System.Windows.Interop.WindowInteropHelper(win).Handle;
        var top=win.PointToScreen(new Point(0,0));
        var end=win.PointToScreen(new Point(win.ActualWidth,win.ActualHeight));
        int x=(int)top.X,y=(int)top.Y,w=(int)(end.X-top.X),h=(int)(end.Y-top.Y);
        using(var image=new System.Drawing.Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format24bppRgb)) {
            using(var g=System.Drawing.Graphics.FromImage(image)) {
                var dc=g.GetHdc();
                try {if(!PrintWindow(handle,dc,3)) throw new Exception("PrintWindow failed");}
                finally {g.ReleaseHdc(dc);}
            }
            var area=(Grid)win.FindName("Viewport");
            var p=area.PointToScreen(new Point(0,0));
            var q=area.PointToScreen(new Point(area.ActualWidth,area.ActualHeight));
            int hash=0,colours=0;
            for(int i=(int)p.X-x+6;i<(int)q.X-x-6;i+=5)
                for(int j=(int)p.Y-y+6;j<(int)q.Y-y-6;j+=5) {
                    var c=image.GetPixel(i,j);
                    if(c.GetSaturation()>.5) colours++;
                    hash=unchecked(hash*31+c.ToArgb());
                }
            Console.WriteLine("Preview sample {0} colours={1}, hash={2}",file,colours,hash);
            if(colours<200) throw new Exception("No test pattern in live preview");
            // WPF and DWM are separate layers. Render the WPF window and its
            // actual thumbnail at the same device scale for the documentation.
            int pw=(int)q.X-(int)p.X,ph=(int)q.Y-(int)p.Y;
            int width=Math.Min(pw,(int)Math.Round(ph*16.0/9));
            int height=Math.Min(ph,(int)Math.Round(pw*9.0/16));
            int left=(int)p.X-x+(pw-width)/2,topY=(int)p.Y-y+(ph-height)/2;
            var scale=PresentationSource.FromVisual(win).CompositionTarget.TransformToDevice;
            var bitmap=new RenderTargetBitmap(w,h,96*scale.M11,96*scale.M22,PixelFormats.Pbgra32);
            bitmap.Render(win);
            var layer=new DrawingVisual();
            var native=image.GetHbitmap();
            try {
                var frame=Imaging.CreateBitmapSourceFromHBitmap(native,IntPtr.Zero,
                    new Int32Rect(left,topY,width,height),BitmapSizeOptions.FromEmptyOptions());
                using(var dc=layer.RenderOpen()) dc.DrawImage(frame,new Rect(left/scale.M11,topY/scale.M22,width/scale.M11,height/scale.M22));
                bitmap.Render(layer);
            } finally {DeleteObject(native);}
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            using(var output=File.Create("build\\composed-"+file+".png")) png.Save(output);
            return hash;
        }
    }
    static Window win;
    static Process player;
    static int exit=1;
    static void Snap(string file) {
        win.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)win.ActualWidth,(int)win.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(win);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create("build\\"+file+".png")) png.Save(stream);
    }
    static void Click(string name) {
        var b=(Button)win.FindName(name);
        if(!b.IsEnabled) throw new Exception("Button disabled "+name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static async Task MeasurePreview(App app) {
        using(var process=Process.GetCurrentProcess()) {
            foreach(bool visible in new[]{true,false,false,true}) {
                if(app.preview.Active!=visible) Click("TogglePreview");
                await Task.Delay(500);
                if(app.preview.Active!=visible) throw new Exception("Preview toggle failed");
                var elapsed=Stopwatch.StartNew();
                var cpu=process.TotalProcessorTime;
                await Task.Delay(2500);
                var used=process.TotalProcessorTime-cpu;
                Console.WriteLine("Preview {0}, app CPU {1:F1} ms/s, {2}",visible?"on":"off",
                    used.TotalMilliseconds/elapsed.Elapsed.TotalSeconds,((TextBlock)win.FindName("Format")).Text);
            }
        }
    }
    static async void Test() {
        try {
            await Task.Delay(1500);
            bool composed=Environment.GetEnvironmentVariable("CMF_TEST_PREVIEW")=="1";
            var preferences=Path.GetFullPath("build\\preferences");
            Directory.CreateDirectory(preferences);
            File.WriteAllText(Path.Combine(preferences,"theme.txt"),"Dark");
            var app=new App(preferences);
            var folder=Path.GetFullPath("build\\Video output");
            typeof(App).GetField("folder",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(app,folder);
            typeof(App).GetMethod("SetFolder",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(app,null);
            win=app.window;win.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            // Keep the local account name out of shared screenshots.
            ((TextBlock)win.FindName("Directory")).Text=@"C:\Videos\CatchMyFlow";
            if(((TextBlock)win.FindName("Credits")).Text!="v1.1.0   ·   © 2026 kreksaw")
                throw new Exception("Unexpected version or copyright");
            using(var reader=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE")))
                if(reader.ReadToEnd()!=File.ReadAllText("LICENSE")) throw new Exception("Embedded licence differs from LICENSE");
            win.Show();
            ComboBox combo=(ComboBox)win.FindName("Windows");
            Click("Refresh");
            await Task.Delay(200);
            if(!combo.IsDropDownOpen) throw new Exception("Dropdown closed");
            Console.WriteLine("Window count {0}",combo.Items.Count);
            foreach(SourceWindow s in combo.Items) if(s.Pid==player.Id&&s.Title=="FlowSynthetic") {combo.SelectedItem=s;break;}
            if(combo.SelectedItem==null) throw new Exception("Missing source");
            combo.IsDropDownOpen=false;
            await Task.Delay(300);Snap("ready");
            if(!app.preview.Active) throw new Exception("Preview did not start");
            if(composed) {
                int first=ComposedSnapshot("ready");
                await Task.Delay(600);
                if(first==ComposedSnapshot("animated")) throw new Exception("Preview is frozen");
            }
            Click("TogglePreview");
            if(app.preview.Active) throw new Exception("Thumbnail was not released");
            await Task.Delay(300);
            Click("Theme");
            if(File.ReadAllText(Path.Combine(preferences,"theme.txt"))!="Light") throw new Exception("Theme not saved");
            Click("TogglePreview");
            await Task.Delay(500);Snap("light");
            if(!app.preview.Active) throw new Exception("Thumbnail did not return");
            if(composed) ComposedSnapshot("light");
            win.WindowState=WindowState.Minimized;
            await Task.Delay(350);
            if(app.preview.Active) throw new Exception("Preview still running while minimised");
            win.WindowState=WindowState.Normal;
            await Task.Delay(700);
            if(!app.preview.Active || combo.SelectedItem==null) throw new Exception("Preview did not resume");
            Click("Action");
            for(int i=0;i<80 && !((Button)win.FindName("Pause")).IsEnabled;i++) await Task.Delay(100);
            Console.WriteLine("Capture "+((TextBlock)win.FindName("Format")).Text);
            await Task.Delay(800);Click("Theme");
            await Task.Delay(900);Snap("recording");
            if(composed) ComposedSnapshot("recording");
            if(Environment.GetEnvironmentVariable("CMF_MEASURE_PREVIEW")=="1") await MeasurePreview(app);
            Click("Pause");Snap("paused");
            Click("Theme");Snap("paused-light");
            if(((TextBlock)win.FindName("PauseText")).Text!="RESUME" || ((TextBlock)win.FindName("Format")).Text!="Paused")
                throw new Exception("Unexpected pause labels");
            var frozen=((TextBlock)win.FindName("Time")).Text;
            await Task.Delay(2400);
            if(frozen!=((TextBlock)win.FindName("Time")).Text) throw new Exception("Timer advanced while paused");
            Click("Pause");
            await Task.Delay(1500);
            Click("Pause");
            await Task.Delay(650);
            Click("Pause");
            await Task.Delay(1200);
            Click("Pause");
            await Task.Delay(500);
            Click("Action");
            for(int i=0;i<60&&!((Button)win.FindName("Action")).IsEnabled;i++) await Task.Delay(125);
            Snap("saved");
            if(((Button)win.FindName("Saved")).Visibility!=Visibility.Visible) throw new Exception("No file");
            if(!((Button)win.FindName("Saved")).Content.ToString().Contains("Show file"))
                throw new Exception("Missing file link");
            Console.WriteLine("Recorded: "+((Button)win.FindName("Saved")).Content);
            var reopened=new App(preferences);
            if(((TextBlock)reopened.window.FindName("ThemeText")).Text!="Dark" ||
               reopened.window.Background.ToString()!=win.Background.ToString())
                throw new Exception("Saved light theme was not restored");
            reopened.window.Close();
            exit=0;
        } catch(Exception e) {Console.WriteLine(e);}
        finally { if(!player.HasExited) player.Kill(); Application.Current.Shutdown(); }
    }
    [STAThread] static int Main() {
        var application=new Application();
        string ff=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"ffmpeg","bin","ffplay.exe");
        var psi=new ProcessStartInfo(ff,"-hide_banner -loglevel error -window_title FlowSynthetic -left 30 -top 40 -f lavfi \"testsrc2=size=1280x720:rate=60[out0];sine=frequency=523:sample_rate=48000,volume=0.025[out1]\"") {UseShellExecute=false,CreateNoWindow=true};
        using(player=Process.Start(psi)) {
            application.Startup+=delegate{Test();};
            application.Run();
        }
        return exit;
    }
}

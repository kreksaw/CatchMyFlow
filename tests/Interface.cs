using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class InterfaceTest {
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
    static async void Test() {
        try {
            await Task.Delay(1500);
            var app=new App();
            var folder=Path.GetFullPath("build\\Video output");
            typeof(App).GetField("folder",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(app,folder);
            typeof(App).GetMethod("SetFolder",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(app,null);
            win=app.window;win.WindowStartupLocation=WindowStartupLocation.Manual; win.Top=115;win.Left=140;
            // Keep the local account name out of shared screenshots.
            ((TextBlock)win.FindName("Directory")).Text=@"C:\Videos\CatchMyFlow";
            if(((TextBlock)win.FindName("Credits")).Text!="v1.0.0   ·   © 2026 kreksaw")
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
            Click("Action");
            for(int i=0;i<80 && !((Button)win.FindName("Pause")).IsEnabled;i++) await Task.Delay(100);
            Console.WriteLine("Capture "+((TextBlock)win.FindName("Format")).Text);
            await Task.Delay(1700);Snap("recording");
            Click("Pause");Snap("paused");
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

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using System.Text;

class Smoke {
    delegate bool EnumProc(IntPtr hwnd,IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc cb,IntPtr data);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd,StringBuilder s,int n);
    [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    static int Main(string[] args) {
        string player=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"ffmpeg","bin","ffplay.exe");
        bool silent=args.Length>3 && args[3]=="silent";
        int rate=args.Length>4?int.Parse(args[4]):60;
        int sourceRate=args.Length>5?int.Parse(args[5]):60;
        string source="testsrc2=size="+(args.Length>1?args[1]:"640x360")+":rate="+sourceRate+(silent?"":"[out0];sine=frequency=523:sample_rate=48000,volume=0.025[out1]");
        var psi=new ProcessStartInfo(player,"-hide_banner -loglevel error -window_title FlowSynthetic -left 30 -top 40 -f lavfi \""+source+"\"") {UseShellExecute=false,CreateNoWindow=true};
        using(var p=Process.Start(psi))
        using(var paused=new ManualResetEvent(false))
        using(var stop=new ManualResetEvent(false)) {
            try {
                for(int i=0;i<60 && p.MainWindowHandle==IntPtr.Zero && !p.HasExited;i++){Thread.Sleep(100);p.Refresh();}
                if(p.HasExited||p.MainWindowHandle==IntPtr.Zero) throw new Exception("Missing source");
                Thread.Sleep(1200); p.Refresh(); int max=0;
                IntPtr handle=IntPtr.Zero;
                EnumWindows(delegate(IntPtr h,IntPtr data){
                    uint pid;GetWindowThreadProcessId(h,out pid);
                    if(pid==p.Id) {
                        var title=new StringBuilder(512);GetWindowText(h,title,512);
                        Console.WriteLine("Test window {0} {1}",h,title);
                        if(title.ToString()=="FlowSynthetic") handle=h;
                    }
                    return true;
                },IntPtr.Zero);
                if(handle==IntPtr.Zero) throw new Exception("Test window missing");
                int code=Recorder.Run(handle,(uint)p.Id,Path.GetFullPath(args[0]),stop,paused,rate,delegate(int w,int h,int f,int peak,int fps,int changes){
                    max=Math.Max(max,peak);
                    if(f%fps==0) Console.WriteLine("{0}x{1} frame {2}, peak {3}, fps {4}, different {5}",w,h,f,peak,fps,changes);
                    if(silent && f==2*fps) ShowWindowAsync(handle,6);
                    if(f>=(args.Length>2?int.Parse(args[2]):4)*fps) stop.Set();
                });
                Console.WriteLine("Result {0}, max level {1}",code,max);
                // PCM conversion can dither digital silence by one quantisation step.
                return (silent ? code==3 && max<=1 : code==0 && max>1)?0:1;
            } catch(Exception e) {Console.WriteLine(e); return 1;}
            finally {if(!p.HasExited) p.Kill();}
        }
    }
}


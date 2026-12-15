using System;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;

// A clock-driven test pattern. Red is shown exclusively during pauses.
class Cadence : Form {
    readonly Stopwatch clock=Stopwatch.StartNew();
    int rate;
    bool marker;
    public Cadence(int hz) {
        rate=hz;
        ClientSize=new Size(640,360);
        Text="CatchMyFlow • Test "+rate;
        DoubleBuffered=true;
        var timer=new System.Windows.Forms.Timer { Interval=1 };
        timer.Tick+=delegate { Invalidate(); };
        timer.Start();
    }
    void Draw(Graphics g) {
        int frame=(int)(clock.Elapsed.TotalSeconds*rate);
        g.Clear(marker?Color.Red:Color.FromArgb(0,125+(frame*37)%120,100+(frame*53)%144));
    }
    protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics); }
    protected override void WndProc(ref Message m) {
        if(m.Msg==0x8001) {marker=m.WParam!=IntPtr.Zero;Invalidate();return;}
        if(m.Msg==0x317 || m.Msg==0x318) {
            using(var g=Graphics.FromHdc(m.WParam)) Draw(g);
            return;
        }
        base.WndProc(ref m);
    }
    [DllImport("user32")] static extern IntPtr FindWindowW(IntPtr cls,[MarshalAs(UnmanagedType.LPWStr)]string title);
    [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr h,int id,IntPtr w,IntPtr l);
    [MTAThread] static int Main(string[] args) {
        int hz=int.Parse(args[0]);
        if(args.Length==1) {Application.Run(new Cadence(hz));return 0;}
        using(var p=Process.Start(Application.ExecutablePath,hz.ToString()))
        using(var pause=new ManualResetEvent(false))
        using(var stop=new ManualResetEvent(false)) {
            try {
                var h=IntPtr.Zero;
                for(int i=0;i<60 && h==IntPtr.Zero;i++) {
                    Thread.Sleep(100);
                    h=FindWindowW(IntPtr.Zero,"CatchMyFlow • Test "+hz);
                }
                if(h==IntPtr.Zero) throw new Exception("Test window missing");
                int selected=0, distinct=0;
                int result=Recorder.Run(h,(uint)p.Id,Path.GetFullPath(args[1]),stop,pause,0,
                    delegate(int w,int height,int f,int peak,int fps,int changes) {
                    selected=fps;
                    if(f%fps!=0) return;
                    Console.WriteLine("{0}x{1} auto={2} frames={3} distinct={4}",w,height,fps,f,changes);
                    distinct=Math.Max(changes,distinct);
                    if(f==fps) {
                        pause.Set();
                        new Thread(delegate() {
                            Thread.Sleep(120);
                            SendMessageW(h,0x8001,new IntPtr(1),IntPtr.Zero);
                            Thread.Sleep(1200);
                            SendMessageW(h,0x8001,IntPtr.Zero,IntPtr.Zero);
                            Thread.Sleep(120);
                            pause.Reset();
                        }).Start();
                    }
                    if(f>=fps*3) stop.Set();
                });
                Console.WriteLine("Result {0}, selected {1}, expected {2}, peak distinct {3}",result,selected,hz,distinct);
                return result==0 && selected==hz && distinct>0?0:1;
            } finally { if(!p.HasExited) p.Kill(); }
        }
    }
}


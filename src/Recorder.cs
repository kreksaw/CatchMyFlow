using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

internal static class Recorder {
    internal delegate void Progress(int width, int height, int frames, int peak, int fps, int changes);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr window,out Rect bounds);
    [DllImport("FlowCapture.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int Record(IntPtr window, uint pid, IntPtr pipe, IntPtr stop, IntPtr paused, int rate, Progress cb, StringBuilder error, int size);

    static string Locate() {
        string baseDir=AppDomain.CurrentDomain.BaseDirectory;
        string[] paths={baseDir,Path.Combine(baseDir,"ffmpeg","bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"ffmpeg","bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"ffmpeg","bin")};
        foreach(string dir in paths) if(File.Exists(Path.Combine(dir,"ffmpeg.exe"))) return Path.Combine(dir,"ffmpeg.exe");
        foreach(string dir in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')) {
            string p=dir.Trim(' ','"');
            if(p.Length>2 && Path.IsPathRooted(p) && File.Exists(Path.Combine(p,"ffmpeg.exe"))) return Path.Combine(p,"ffmpeg.exe");
        }
        throw new FileNotFoundException("Place ffmpeg.exe next to CatchMyFlow.exe or add its folder to PATH.");
    }
    static ProcessStartInfo Command(string ff,string args) {
        return new ProcessStartInfo(ff,"-hide_banner -loglevel error -nostdin "+args) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8
        };
    }
    static bool? nvenc;
    static bool HasGpu(string ff) {
        if(nvenc.HasValue) return nvenc.Value;
        using(var test=Process.Start(Command(ff,"-f lavfi -i color=size=320x240 -frames:v 1 -c:v h264_nvenc -preset p4 -tune hq -f null -"))) {
            test.BeginErrorReadLine();
            if(!test.WaitForExit(5000)) { test.Kill(); return false; }
            nvenc=test.ExitCode==0; return nvenc.Value;
        }
    }
    internal static int Run(IntPtr window,uint pid,string output,ManualResetEvent stop,ManualResetEvent pause,int rate,Progress cb) {
        string ff=Locate();
        Rect bounds;
        bool gpu=GetWindowRect(window,out bounds) && bounds.Right-bounds.Left>=160 && bounds.Bottom-bounds.Top>=96 &&
            bounds.Right-bounds.Left<=4096 && bounds.Bottom-bounds.Top<=4096 && HasGpu(ff);
        if(stop.WaitOne(0)) return 1;
        string codec=gpu?"h264_nvenc -preset p4 -tune hq -rc vbr -cq 19 -b:v 0":"libx264 -preset veryfast -crf 20";
        string args="-n -f avi -probesize 32 -analyzeduration 0 -i pipe:0 -map 0:v:0 -map 0:a:0 -pix_fmt yuv420p -c:v "+codec+
            " -g "+(rate==0?120:2*rate)+" -c:a aac -b:a 192k -cluster_time_limit 1000 -f matroska \""+output+"\"";
        var log=new StringBuilder(); var message=new StringBuilder(1024);
        int result;
        using(var p=new Process {StartInfo=Command(ff,args)}) {
            p.ErrorDataReceived+=delegate(object sender,DataReceivedEventArgs e) {
                if(e.Data!=null && log.Length<2048) log.AppendLine(e.Data);
            };
            p.Start(); p.BeginErrorReadLine();
            try {
                using(var input=p.StandardInput.BaseStream) {
                    var pipe=(FileStream)input;
                    // Bound the wait on a stalled encoder when the user requests STOP.
                    var registration=ThreadPool.RegisterWaitForSingleObject(stop,delegate {
                        try { if(!p.WaitForExit(20000)) p.Kill(); } catch(InvalidOperationException) {}
                    },null,-1,true);
                    try {
                        result=Record(window,pid,pipe.SafeFileHandle.DangerousGetHandle(),stop.SafeWaitHandle.DangerousGetHandle(),
                            pause.SafeWaitHandle.DangerousGetHandle(),rate,cb,message,message.Capacity);
                        GC.KeepAlive(stop); GC.KeepAlive(pause); GC.KeepAlive(pipe);
                    } finally { registration.Unregister(null); }
                }
                if(!p.WaitForExit(20000)) throw new Exception("FFmpeg stopped responding.");
                p.WaitForExit();
                if(result==1) return 1;
                if(result<0 && !message.ToString().Contains("FFmpeg")) throw new Exception(message.ToString());
                if(p.ExitCode!=0 || result<0 || !File.Exists(output) || new FileInfo(output).Length==0) {
                    if(gpu) nvenc=false;
                    throw new Exception("FFmpeg could not finish saving the recording.\n"+log.ToString().Trim());
                }
                return result;
            } finally { if(!p.HasExited) p.Kill(); }
        }
    }
}

using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class BuildIcon {
    [STAThread] static void Main() {
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()) {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(255,98,92)),null,new Rect(0,0,64,64),18,18);
            var pen=new Pen(new SolidColorBrush(Color.FromRgb(26,19,22)),5) {
                StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round, LineJoin=PenLineJoin.Round};
            dc.DrawGeometry(null,pen,Geometry.Parse("M 13,32 L 21,32 27,18 35,46 41,32 51,32"));
        }
        var bitmap=new RenderTargetBitmap(64,64,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var data=new MemoryStream())
        using(var file=new BinaryWriter(File.Create(@"build\Flow.ico"))) {
            png.Save(data);
            file.Write(new byte[]{0,0,1,0,1,0,64,64,0,0,1,0,32,0});
            file.Write((int)data.Length);file.Write(22);file.Write(data.ToArray());
        }
    }
}

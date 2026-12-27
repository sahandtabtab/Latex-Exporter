using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The same lambda and crop corners as the window header, at Windows icon sizes.
internal static class Icon
{
    private static byte[] Render(int size)
    {
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 64.0, size / 64.0));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(18, 36, 53)), null, new Rect(0,0,64,64), 13, 13);
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(128,216,245)), size < 32 ? 4 : 3);
            pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
            dc.DrawGeometry(null, pen, Geometry.Parse("M10,21 V10 H21 M43,10 H54 V21 M10,43 V54 H21 M43,54 H54 V43"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(250,249,244)), null, Geometry.Parse(
                "M21,19 Q21,14 26,14 Q30,14 32,20 L41,42 Q42,46 46,43 L47,44 Q45,50 41,50 Q38,50 36,45 L32,33 " +
                "L24,48 Q23,50 20,50 Q16,50 19,45 L30,28 28,22 Q26,16 22,20 Z"));
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = new MemoryStream()) { png.Save(stream); return stream.ToArray(); }
    }

    [STAThread]
    public static void Main()
    {
        int[] sizes = {16, 24, 32, 48, 64, 128, 256};
        byte[][] data = sizes.Select(Render).ToArray();
        using (var writer = new BinaryWriter(File.Create(@"build\app.ico")))
        {
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)sizes.Length);
            int offset = 6 + sizes.Length * 16;
            for (int i=0; i<sizes.Length; i++)
            {
                writer.Write((byte)sizes[i]);
                writer.Write((byte)sizes[i]);
                writer.Write((short)0);
                writer.Write((short)1);
                writer.Write((short)32);
                writer.Write(data[i].Length);
                writer.Write(offset);
                offset += data[i].Length;
            }
            foreach (var image in data) writer.Write(image);
        }
    }
}

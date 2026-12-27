using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LatexExporter
{
    // Rasterize the same tight vector bounds that are used for SVG. WPF
    // drawing units are 1/96 inch regardless of monitor scale or preview zoom.
    internal sealed class PngImage
    {
        internal readonly int Width, Height, Dpi;
        private readonly BitmapSource bitmap;
        internal readonly byte[] Bytes;

        internal static Size Dimensions(Figure figure, LabelSpec spec, int dpi)
        {
            if (dpi < 1 || dpi > 9600) throw new ArgumentException("Use a DPI from 1 to 9600.");
            double factor = spec.Pixels * dpi / 96;
            double w = Math.Max(1, Math.Ceiling(figure.Bounds.Width * factor));
            double h = Math.Max(1, Math.Ceiling(figure.Bounds.Height * factor));
            if (w > 16384 || h > 16384 || w*h > 16000000)
                throw new ArgumentException("This PNG is too large. Reduce the DPI or font size.");
            return new Size(w, h);
        }

        internal PngImage(Figure figure, LabelSpec spec, int dpi)
        {
            var size = Dimensions(figure, spec, dpi);
            Width = (int)size.Width;
            Height = (int)size.Height;
            Dpi = dpi;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var bounds = new Rect(0, 0, figure.Bounds.Width * spec.Pixels, figure.Bounds.Height * spec.Pixels);
                dc.DrawImage(figure.Preview(spec.Color), bounds);
            }
            var rendered = new RenderTargetBitmap(Width, Height, dpi, dpi, PixelFormats.Pbgra32);
            rendered.Render(visual);
            rendered.Freeze();
            bitmap = new FormatConvertedBitmap(rendered, PixelFormats.Bgra32, null, 0);
            bitmap.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = new MemoryStream())
            {
                encoder.Save(stream);
                Bytes = stream.ToArray();
            }
        }

        // Graphics programs can take PNG directly. Also offer Windows'
        // 32-bit, top-down BITMAPV5HEADER with straight BGRA and physical size.
        internal byte[] DibV5()
        {
            const int header = 124;
            int length = Width * Height * 4;
            var data = new byte[header + length];
            using (var writer = new BinaryWriter(new MemoryStream(data)))
            {
                writer.Write(header);
                writer.Write(Width);
                writer.Write(-Height);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(3); // BI_BITFIELDS
                writer.Write(length);
                int ppm = (int)Math.Round(Dpi / .0254);
                writer.Write(ppm);
                writer.Write(ppm);
                writer.Write(0L); // no palette
                writer.Write(0x00ff0000);
                writer.Write(0x0000ff00);
                writer.Write(0x000000ff);
                writer.Write(0xff000000u);
                writer.Write(0x73524742); // LCS_sRGB
                writer.BaseStream.Position = 108;
                writer.Write(4); // LCS_GM_IMAGES
            }
            bitmap.CopyPixels(data, Width * 4, header);
            return data;
        }
    }
}

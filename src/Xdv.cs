using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace LatexExporter
{
    // The TeX document always uses a 10pt em. XeTeX reports signed scaled
    // points (65536 sp/pt). Geometry remains in ems until the last step.
    internal sealed class Figure
    {
        internal const double Em = 10 * 65536;
        internal const double OutlineSize = 4096;
        internal sealed class Shape
        {
            internal Geometry Path;
            internal double Scale, X, Y;
            internal string Color;
        }
        internal readonly List<Shape> Shapes = new List<Shape>();
        internal Rect Bounds = Rect.Empty;

        internal void Add(Geometry path, double x, double y, double scale, string color)
        {
            var r = path.Bounds;
            if (r.IsEmpty) return;
            if (!path.IsFrozen) path.Freeze();
            Shapes.Add(new Shape { Path = path, X = x, Y = y, Scale = scale, Color = color });
            Bounds.Union(new Rect(x + scale * r.X, y + scale * r.Y, scale * r.Width, scale * r.Height));
        }

        internal DrawingImage Preview(string color)
        {
            var group = new DrawingGroup();
            var brushes = new Dictionary<string, Brush>();
            using (var dc = group.Open())
            {
                foreach (Shape shape in Shapes)
                {
                    string key = shape.Color ?? color;
                    if (!brushes.ContainsKey(key)) brushes[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(key));
                    dc.PushTransform(new MatrixTransform(shape.Scale, 0, 0, shape.Scale, shape.X, shape.Y));
                    dc.DrawGeometry(brushes[key], null, shape.Path);
                    dc.Pop();
                }
            }
            group.Freeze();
            return new DrawingImage(group);
        }

        internal string Svg(LabelSpec spec)
        {
            XNamespace ns = "http://www.w3.org/2000/svg";
            string w = Units.Number(Bounds.Width * spec.Pixels), h = Units.Number(Bounds.Height * spec.Pixels);
            var group = new XElement(ns + "g", new XAttribute("data-latex-exporter", spec.Metadata()),
                new XAttribute("fill", spec.Color));
            foreach (Shape shape in Shapes)
            {
                string d = shape.Path.ToString(CultureInfo.InvariantCulture);
                if (d.StartsWith("F1") || d.StartsWith("F0")) d = d.Substring(2).TrimStart();
                double x = (shape.X - Bounds.X) * spec.Pixels;
                double y = (shape.Y - Bounds.Y) * spec.Pixels;
                string transform = "translate(" + Units.Number(x) + " " + Units.Number(y) +
                    ") scale(" + (spec.Pixels * shape.Scale).ToString("G15", CultureInfo.InvariantCulture) + ")";
                group.Add(new XElement(ns + "path", new XAttribute("transform", transform),
                    shape.Color == null ? null : new XAttribute("fill", shape.Color), new XAttribute("d", d)));
            }
            return new XElement(ns + "svg", new XAttribute("width", w + "px"),
                new XAttribute("height", h + "px"), new XAttribute("viewBox", "0 0 " + w + " " + h),
                group).ToString(SaveOptions.DisableFormatting);
        }
    }

    // XDV version 7, limited to the single-page native-font output we generate.
    // Unknown drawing commands fail closed instead of losing parts of a label.
    internal sealed class Xdv
    {
        private readonly BinaryReader reader;
        private readonly Func<string, int, GlyphTypeface> resolve;
        private readonly Figure figure = new Figure();
        private readonly Dictionary<int, NativeFont> fonts = new Dictionary<int, NativeFont>();
        private Dictionary<int, Geometry> outlines;
        private readonly Stack<Position> positions = new Stack<Position>();
        private readonly Stack<string> colors = new Stack<string>();
        private int fontId, pages;
        private Position p;
        private struct Position { internal int H, V, W, X, Y, Z; }
        private sealed class NativeFont { internal double Size; internal GlyphTypeface Face; }

        private Xdv(Stream stream, Func<string, int, GlyphTypeface> resolve)
        {
            reader = new BinaryReader(stream);
            this.resolve = resolve;
        }
        internal static Figure Decode(byte[] layout, Func<string, int, GlyphTypeface> resolve)
        {
            using (var data = new MemoryStream(layout)) return new Xdv(data, resolve).ReadPage();
        }

        // XeTeX writes one preamble and defines each font only on first use.
        // Retain those records and the byte offset, not the previous pages.
        // Every extracted layout can then be restored without a running engine.
        internal sealed class Pages
        {
            private long offset;
            private readonly MemoryStream header = new MemoryStream();
            private readonly Dictionary<int, Geometry> outlines = new Dictionary<int, Geometry>();

            internal Figure Next(string file, Func<string, int, GlyphTypeface> resolve, out byte[] layout)
            {
                using (var data = new MemoryStream())
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (stream.Length <= offset || stream.Length - offset > 16000000)
                        throw new InvalidDataException("Incomplete or oversized label output.");
                    header.WriteTo(data);
                    long previous = header.Length;
                    stream.Position = offset;
                    stream.CopyTo(data);
                    data.Position = 0;
                    var decoder = new Xdv(data, resolve) { outlines = outlines };
                    Figure result = decoder.ReadPage(header);
                    offset += data.Position - previous;
                    data.SetLength(decoder.pageStart);
                    data.Position = data.Length;
                    data.WriteByte(248);
                    layout = data.ToArray();
                    return result;
                }
            }
        }

        private int Byte() { return reader.ReadByte(); }
        private int Num(int n, bool signed = false)
        {
            int value = Byte();
            if (signed && value >= 128) value -= 256;
            while (--n > 0) value = (value << 8) | Byte();
            return value;
        }
        private void Skip(int count) { reader.BaseStream.Seek(count, SeekOrigin.Current); }
        private string Text(int length) { return Encoding.UTF8.GetString(reader.ReadBytes(length)); }
        private void DefineFont()
        {
            int id = Num(4), size = Num(4), flags = Num(2);
            string name = Text(Byte());
            int index = Num(4);
            if (flags != 0)
                throw new InvalidDataException("This label uses unsupported vertical, colored or synthetic font styles.");
            fonts[id] = new NativeFont { Size = size / Figure.Em, Face = resolve(name, index) };
        }
        private void Glyphs()
        {
            int width = Num(4), n = Num(2);
            NativeFont font = fonts[fontId];
            var dx = new int[n];
            var dy = new int[n];
            for (int i = 0; i < n; i++) { dx[i] = Num(4); dy[i] = Num(4); }
            for (int i = 0; i < n; i++)
            {
                ushort id = (ushort)Num(2);
                if (id == 0) throw new InvalidDataException("Missing glyph in the selected font. Try a different font.");
                Geometry outline;
                int key = (fontId << 16) | id;
                if (outlines == null || !outlines.TryGetValue(key, out outline))
                {
                    outline = font.Face.GetGlyphOutline(id, Figure.OutlineSize, Figure.OutlineSize);
                    if (outlines != null && outlines.Count < 4096) outlines.Add(key, outline);
                }
                figure.Add(outline, (p.H + dx[i]) / Figure.Em, (p.V + dy[i]) / Figure.Em,
                    font.Size / Figure.OutlineSize, colors.Peek());
            }
            p.H += width;
        }
        private void Rule(bool advance)
        {
            int height = Num(4), width = Num(4);
            if (width > 0 && height > 0)
            {
                Geometry g = new RectangleGeometry(new Rect(0, 0, width / Figure.Em, height / Figure.Em));
                figure.Add(PathGeometry.CreateFromGeometry(g), p.H / Figure.Em, (p.V - height) / Figure.Em, 1, colors.Peek());
            }
            if (advance) p.H += width;
        }
        private static int Channel(double d) { return (int)Math.Round(255 * Math.Max(0, Math.Min(1, d))); }
        private void Special(string s)
        {
            if (s == "color pop") { if (colors.Count > 1) colors.Pop(); return; }
            if (!s.StartsWith("color push "))
            {
                if (s.StartsWith("pdf:pagesize") || s.StartsWith("pdfcolorstackinit") ||
                    s.StartsWith("papersize=")) return;
                throw new InvalidDataException("Unsupported LaTeX graphic or transformation.");
            }
            var args = s.Substring(11).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var c = args.Skip(1).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            double r, g, b;
            switch (args[0])
            {
                case "gray": r = g = b = c[0]; break;
                case "rgb": r = c[0]; g = c[1]; b = c[2]; break;
                case "cmyk": r = 1 - c[0] - c[3]; g = 1 - c[1] - c[3]; b = 1 - c[2] - c[3]; break;
                default: throw new InvalidDataException("Unsupported color model.");
            }
            // xcolor wraps each page in a default black color.
            colors.Push(colors.Count == 1 && s == "color push gray 0" ? null :
                String.Format("#{0:X2}{1:X2}{2:X2}", Channel(r), Channel(g), Channel(b)));
        }
        private long pageStart;
        private Figure ReadPage(MemoryStream header = null)
        {
            if (Byte() != 247 || Byte() != 7) throw new InvalidDataException("Expected XeTeX XDV version 7.");
            Skip(12);
            Skip(Byte());
            var data = (MemoryStream)reader.BaseStream;
            long known = header == null ? 0 : header.Length;
            if (header != null && known == 0)
                header.Write(data.GetBuffer(), 0, (int)data.Position);
            colors.Push(null);
            while (true)
            {
                int op = Byte();
                if (op >= 171 && op <= 234) { fontId = op - 171; continue; }
                if (op >= 235 && op <= 238) { fontId = Num(op - 234); continue; }
                if (op >= 239 && op <= 242)
                {
                    int length = Num(op - 238);
                    // The marker fills XeTeX's output buffer. Its tail and
                    // end-of-page byte may still be buffered until next time.
                    const string marker = "LabelFlush:";
                    if (header != null && length == marker.Length + 16384 && Text(marker.Length) == marker)
                    {
                        Skip(16384 + 1);
                        return figure;
                    }
                    Special(Text(length));
                    continue;
                }
                if (op >= 143 && op <= 146) { p.H += Num(op - 142, true); continue; }
                if (op >= 147 && op <= 151) { if (op > 147) p.W = Num(op - 147, true); p.H += p.W; continue; }
                if (op >= 152 && op <= 156) { if (op > 152) p.X = Num(op - 152, true); p.H += p.X; continue; }
                if (op >= 157 && op <= 160) { p.V += Num(op - 156, true); continue; }
                if (op >= 161 && op <= 165) { if (op > 161) p.Y = Num(op - 161, true); p.V += p.Y; continue; }
                if (op >= 166 && op <= 170) { if (op > 166) p.Z = Num(op - 166, true); p.V += p.Z; continue; }
                switch (op)
                {
                    case 132: case 137: Rule(op == 132); break;
                    case 138: case 140: break;
                    case 139:
                        pageStart = data.Position - 1;
                        if (++pages > (header == null ? 1 : 2))
                            throw new InvalidDataException("Please keep your label to a single page.");
                        Skip(44); break;
                    case 141: positions.Push(p); break;
                    case 142: p = positions.Pop(); break;
                    case 248:
                        if (header != null) throw new InvalidDataException("The renderer stopped unexpectedly.");
                        if (figure.Bounds.IsEmpty) throw new InvalidDataException("The label has no visible output.");
                        return figure;
                    case 252:
                        int start = (int)data.Position - 1;
                        DefineFont();
                        if (header != null && start >= known)
                            header.Write(data.GetBuffer(), start, (int)data.Position - start);
                        break;
                    case 254: Skip(Num(2) * 2); Glyphs(); break;
                    case 253: Glyphs(); break;
                    default: throw new InvalidDataException("Unsupported TeX output (" + op + "). Use OpenType fonts.");
                }
            }
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LatexExporter
{
    internal static class Tests
    {
        internal static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
        private static void Capture(Editor editor, string name, int width = 692, int height = 600)
        {
            var w = editor.Window;
            var root = (FrameworkElement)w.Content;
            root.Measure(new Size(width,height));
            root.Arrange(new Rect(0,0,width,height));
            root.UpdateLayout();
            var bmp = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using (var file = File.Create("build/" + name + ".png")) encoder.Save(file);
        }
        private static void Click(Window window, string name)
        {
            ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        private static void WindowTest(Typesetter engine)
        {
            var editor = new Editor(engine, null);
            var window = editor.Window;
            var label = new LabelSpec();
            var paper = (Border)window.FindName("Sheet");
            var formats = Fonts.Menu(new[] { "Verdana", "Myriad Pro", "Arial", "Arial", "Calibri" });
            Check(formats.Take(3).SequenceEqual(new[] { "CMU Serif", "Arial", "Myriad Pro" }), "Priority fonts");
            Check(formats.Distinct().Count() == formats.Count && Fonts.Menu(new[] { "Arial" })[2] == "Myriad (not installed)", "Missing fonts");
            Capture(editor, "loading");
            editor.ShowFigure(engine.Render(label));
            Capture(editor, "light");
            Click(window, "Theme");
            Check(paper.Background.ToString() == "#FF20262D", "Theme also changes paper");
            Capture(editor, "dark");
            Click(window, "Paper");
            Check(paper.Background.ToString() == "#FFFFFFFF", "Independent preview override");
            Click(window, "Theme");
            Check(paper.Background.ToString() == "#FFFFFFFF", "Theme resynchronizes paper");
            var source = (TextBox)window.FindName("Source");
            var size = (TextBox)window.FindName("SizeBox");
            var unit = (ComboBox)window.FindName("UnitsList");
            Check((string)unit.SelectedItem == "pt" && size.Text == "11.338583", "New labels display the original size in points");
            unit.SelectedItem = "mm";
            Check(size.Text == "4", "Default physical size stays 4 mm");
            size.Text = "3.00";
            Check(editor.HandleEnter(size) && size.Text == "3", "Enter accepts size");
            var ink = (TextBox)window.FindName("ColorBox");
            ink.Text = "005ba3";
            Check(editor.HandleEnter(ink) && ink.Text == "#005BA3", "Enter normalizes color");
            ink.Text = "#000000";
            label.Source = source.Text = @"Voltage $V_\eta = 2x^3 + \cos x$ between leads";
            var text = engine.Render(label);
            Check(text.Shapes.Count > 25, "Mixed text and math");
            editor.ShowFigure(text);
            Check(source.AcceptsReturn && !editor.HandleEnter(source) && !editor.HandleEnter(source, ModifierKeys.Shift),
                "Enter and Shift+Enter in the label stay with the multiline editor");
            Check(editor.HandleEnter(source, ModifierKeys.Control) && source.Text == label.Source &&
                ((TextBlock)window.FindName("Status")).Text == "Ready", "Ctrl+Enter applies source without copying");
            Capture(editor, "inline-math");
            var resolution = (TextBox)window.FindName("DpiBox");
            var dimensions = (TextBlock)window.FindName("PngSize");
            Click(window, "PngMode");
            resolution.Text = "600";
            Check(editor.HandleEnter(resolution), "Enter accepts DPI");
            var pixels = PngImage.Dimensions(text, new LabelSpec { Pixels = 3 * Units.Factor("mm") }, 600);
            Check(dimensions.Text == pixels.Width + " × " + pixels.Height + " px", "Correct pixel size in PNG controls");
            Click(window, "ZoomIn");
            Check(dimensions.Text == pixels.Width + " × " + pixels.Height + " px", "Zoom cannot change PNG resolution");
            Click(window, "Fit");
            Capture(editor, "png-controls");
            resolution.Text = "0";
            Check(dimensions.Text == "" && ((TextBlock)window.FindName("Status")).Text.Contains("DPI"), "Invalid DPI rejected");
            Click(window, "SvgMode");
            Check(((TextBlock)window.FindName("SaveTitle")).Text == "Save SVG", "Restore SVG controls");
            label.Source = source.Text = label.Source + @"

\begin{align}
  3 &= x\\
  \cos(x) &= 3
\end{align}";
            var aligned = engine.Render(label);
            Check(aligned.Bounds.Width < 20 && aligned.Bounds.Height > 3, "Alignment tags must fit next to the math");
            editor.ShowFigure(aligned);
            Click(window, "Fit");
            Capture(editor, "align");
            Check(((Image)window.FindName("Preview")).ActualWidth > 200, "Legible Fit");
            label.Source = source.Text = @"Voltage $V_\eta = 2x^3 + \cos x$ between leads
$$x^2 = \int dx$$

\begin{align}
x^3 &= 1\\
1 &= x
\end{align}";
            var mixed = engine.Render(label);
            Check(Math.Abs(mixed.Bounds.Width - text.Bounds.Width) < .05 && mixed.Bounds.Height > aligned.Bounds.Height,
                "Double-dollar display fits under the text with numbered align");
            // XML readers normalize line endings to LF. A Windows checkout
            // can compile this multiline literal with CRLF instead.
            foreach (string newline in new[] { "\n", "\r\n" })
            {
                var input = label.Clone();
                input.Source = label.Source.Replace("\r\n", "\n").Replace("\n", newline);
                var restored = LabelSpec.FromSvg(mixed.Svg(input));
                Check(restored.Source == input.Source.Replace("\r\n", "\n"), "Keep original display delimiters in SVG");
            }
            editor.ShowFigure(mixed);
            Click(window, "Fit");
            Capture(editor, "mixed-display", 688, 780);
            var preview = (Image)window.FindName("Preview");
            var viewport = (ScrollViewer)window.FindName("Viewport");
            Check(preview.ActualHeight > 200 && preview.ActualWidth > 420 &&
                viewport.ScrollableWidth == 0 && viewport.ScrollableHeight == 0, "Mixed label fills the preview without scrolling");
            File.WriteAllText("build/mixed-display.svg", mixed.Svg(label), new UTF8Encoding(false));
            Check(Typesetter.DisplayMath(@"$a$$b$ \$\$ % $$
$$c
+d$$") == @"$a$$b$ \$\$ % $$
\[c
+d\]", "Respect adjacent inline math, escapes, comments and multiline displays");
            size.Text = "4";
            Click(window, "Advanced");
            Capture(editor, "advanced");
            Check(editor.HandleEnter((TextBox)window.FindName("Preamble")), "Enter applies advanced settings");
            Click(window, "Library");
            ((TextBox)window.FindName("PresetName")).Text = "Paper";
            Check(editor.HandleEnter((TextBox)window.FindName("PresetName")) &&
                ((StackPanel)window.FindName("Presets")).Children.Count == 1, "Enter saves a preset");
            Capture(editor, "history");
            Click(window, "Dismiss");
            foreach (string name in Units.Names.Reverse()) unit.SelectedItem = name;
            Check(((TextBox)window.FindName("SizeBox")).Text == "4", "Physical size drift after changing units");
            window.Close();
        }
        private static void RepeatedEdits(Typesetter engine)
        {
            var spec = new LabelSpec();
            var times = new long[32];
            int workers = engine.WorkerStarts;
            for (int i = 0; i < times.Length; i++)
            {
                spec.Source = @"Voltage $V_\eta = 2x^3 + \cos x$ between leads
$$x^2 = \int dx$$

\begin{align}
x^3 &= " + i + @"\\
1 &= x
\end{align}";
                var t = Stopwatch.StartNew();
                var figure = engine.Render(spec);
                times[i] = t.ElapsedMilliseconds;
                Check(figure.Bounds.Width < 20 && figure.Shapes.Count > 45, "Fresh mixed display " + i);
                var snapshot = engine.Layout;
                Check(snapshot != null, "Small label retains a portable page");
                var restored = Xdv.Decode(Convert.FromBase64String(snapshot.Substring(44)), engine.Resolve);
                Check(figure.Bounds == restored.Bounds && figure.Shapes.Count == restored.Shapes.Count, "Standalone XDV snapshot");
            }
            Check(engine.WorkerStarts == workers, "All 32 edits reused the initialized XeTeX process");
            var unicode = engine.Render(new LabelSpec { Source = "é % comment\n" + @"$\eta$" });
            Check(unicode.Shapes.Count == 2, "UTF-8 source and line comments survive the worker protocol");
            Array.Sort(times);
            Console.WriteLine("32 distinct mixed labels    median {0} ms    slowest {1} ms", times[16], times.Last());
            var baseline = engine.Render(new LabelSpec { Source = @"\begin{align}x &= 1\\y &= 2\end{align}" });
            var again = engine.Render(new LabelSpec { Source = @"\begin{align}x &= 1\\y &= 2\end{align}%new" });
            Check(baseline.Svg(spec) == again.Svg(spec), "Equation numbers reset on every edit");
            foreach (string bad in new[] { @"$x_1", @"$\UndefinedTemporaryCommand$", @"\begin{align}x&=1", @"$\frac{1}{", "$$x^2" })
            {
                bool failed = false;
                try { engine.Render(new LabelSpec { Source = bad }); }
                catch (InvalidDataException) { failed = true; }
                Check(failed, "Rejected incomplete input " + bad);
                Check(engine.Render(new LabelSpec { Source = "$x^2$%" + bad }).Shapes.Count == 2, "Corrected label after " + bad);
            }
            Check(engine.WorkerStarts == workers, "Correcting partial input should not require reloading the fonts");
        }

        private static void SettingsTest()
        {
            const string file = "build/settings-test.xml";
            var p = new Preferences { Dark = true, Pinned = true, Minimize = true, Dpi = 600 };
            p.Current.Unit = "mm";
            p.Current.Preamble = @"\newcommand{\energy}{E_0}";
            p.Remember(p.Current);
            p.Remember(p.Current);
            p.Presets["Paper"] = p.Current.Clone();
            p.Save(file);
            var restored = Preferences.Load(file);
            Check(restored.Current.Unit == "mm" && restored.Current.Size == "4", "Saved units override the default");
            Check(restored.Dark && restored.Pinned && restored.Minimize && restored.Dpi == 600, "Settings");
            Check(restored.Recent.Count == 1 && restored.Presets["Paper"].Preamble == p.Current.Preamble, "History and presets");
            Check(Math.Abs(Units.Factor("mm") * 25.4 - 96) < 1e-9 && Units.Factor("in") == Units.Factor("pt") * 72 &&
                Units.Factor("pc") * 6 == Units.Factor("cm") * 2.54 && Units.Factor("px") == 1, "CSS unit conversions");
        }
        private static void PngTest(Figure label)
        {
            var spec = new LabelSpec { Color = "#005BA3" };
            foreach (int dpi in new[] { 96, 300, 600, 1200 })
            {
                var image = new PngImage(label, spec, dpi);
                File.WriteAllBytes("build/label-" + dpi + ".png", image.Bytes);
                var decoded = BitmapFrame.Create(new MemoryStream(image.Bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                Check(Math.Abs(decoded.DpiX - dpi) < .1 && Math.Abs(decoded.DpiY - dpi) < .1, "PNG resolution " + dpi + " decoded " + decoded.DpiX);
                Check(decoded.PixelWidth == Math.Ceiling(label.Bounds.Width * 4 * dpi / 25.4) &&
                      decoded.PixelHeight == Math.Ceiling(label.Bounds.Height * 4 * dpi / 25.4), "PNG physical size");
                var dib = image.DibV5();
                Check(BitConverter.ToInt32(dib, 0) == 124 && BitConverter.ToInt32(dib, 4) == image.Width &&
                    BitConverter.ToInt32(dib, 8) == -image.Height && BitConverter.ToInt32(dib, 24) == Math.Round(dpi / .0254),
                    "Windows bitmap header");
                var pixels = new byte[image.Width * image.Height * 4];
                new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, image.Width*4, 0);
                Check(pixels.SequenceEqual(dib.Skip(124)), "PNG and clipboard bitmap agree");
                bool ink = false, transparent = false, edge = false;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    if (pixels[i+3] == 0) transparent = true;
                    else if (pixels[i+3] == 255) ink |= pixels[i] == 163 && pixels[i+1] == 91 && pixels[i+2] == 0;
                    else edge = true;
                }
                Check(ink && transparent && edge, "Transparent anti-aliased PNG with selected ink");
                Console.WriteLine("PNG {0} DPI   {1} × {2} px", dpi, image.Width, image.Height);
            }
            bool blocked = false;
            try { PngImage.Dimensions(label, new LabelSpec { Pixels = 10000 }, 9600); }
            catch (ArgumentException) { blocked = true; }
            Check(blocked, "Guard large raster allocations");
        }
        private static void TableTest(Typesetter engine)
        {
            var table = new LabelSpec { Source = @"\begin{tabular}{@{}lcc@{}}
\toprule
State & Energy & Probability \\
\midrule
$\ket{0}$ & $-\hbar\omega/2$ & $|\alpha|^2$ \\
$\ket{1}$ & $+\hbar\omega/2$ & $|\beta|^2$ \\
\bottomrule
\end{tabular}" };
            Check(table.Preamble == "", "No user preamble required for booktabs");
            Sample(engine, table, "booktabs-default");
            var figure = engine.Render(table);
            var rules = figure.Shapes.Where(s => s.Path.Bounds.Width * s.Scale > figure.Bounds.Width * .95)
                .Select(s => s.Path.Bounds.Height * s.Scale).ToArray();
            Check(rules.Length == 3 && rules[0] > rules[1] && rules[1] > 0 && rules[0] == rules[2],
                "Visible top, middle and bottom rules with booktabs weights");
            var explicitPackage = table.Clone();
            explicitPackage.Preamble = @"\usepackage{booktabs}";
            Check(engine.Render(explicitPackage).Svg(table) == figure.Svg(table),
                "Existing booktabs preambles produce the same outlines");
        }

        private static void Sample(Typesetter engine, LabelSpec spec, string name)
        {
            var t = Stopwatch.StartNew();
            Figure figure = engine.Render(spec);
            string svg = figure.Svg(spec);
            Console.WriteLine("{0}   {1} ms   {2} paths   {3:F4} x {4:F4} px", name, t.ElapsedMilliseconds,
                figure.Shapes.Count, figure.Bounds.Width * spec.Pixels, figure.Bounds.Height * spec.Pixels);
            File.WriteAllText("build/" + name + ".svg", svg, new UTF8Encoding(false));
            XNamespace ns = "http://www.w3.org/2000/svg";
            var doc = XElement.Parse(svg);
            Check(doc.Descendants(ns+"path").All(x => ((string)x.Attribute("d")).Trim().StartsWith("M")), "Path geometry");
            Check(doc.Descendants(ns+"path").Count() == figure.Shapes.Count, "All shapes included");
            Check(LabelSpec.FromSvg(svg).Metadata() == spec.Metadata(), "Roundtrip metadata");
            Check(figure.Preview(spec.Color).Width > 0, "Preview");
        }
        [STAThread]
        public static int Main()
        {
            try
            {
                SettingsTest();
                using (var engine = new Typesetter())
                {
                    var label = new LabelSpec();
                    WindowTest(engine);
                    RepeatedEdits(engine);
                    Sample(engine, label, "voltage");
                    Check(engine.Render(label).Shapes.Count == 21, "Voltage glyph count");
                    var initial = engine.Render(label);
                    PngTest(initial);
                    label.Pixels *= 2;
                    label.Color = "#2758AD";
                    Check(object.ReferenceEquals(initial, engine.Render(label)), "Scale and recolor reuse paths");
                    label.Pixels /= 2;
                    label.Source = @"\textcolor{red}{Test} $\ket{0} \bra{\eta} \braket{\phi|\psi} \mathbb{R} \mathscr{L} \mathcal{H} \boldsymbol{\sigma} \frac{2}{\sqrt{x}}$";
                    Sample(engine, label, "symbols");
                    Check(File.ReadAllText("build/symbols.svg").Contains("#FF0000"), "Inline color");
                    Check(object.ReferenceEquals(initial, engine.Render(new LabelSpec())), "Undo reuses the earlier typeset label");
                    bool cancelled = false;
                    try { engine.Render(new LabelSpec { Source = "cancel" }, new System.Threading.CancellationToken(true)); }
                    catch (OperationCanceledException) { cancelled = true; }
                    Check(cancelled, "Skip obsolete input");
                    label.Preamble = @"\newcommand{\ham}{\mathcal{H}}";
                    label.Source = @"$\begin{aligned}x &= \ham \\ y &= \begin{pmatrix}a&b\\c&d\end{pmatrix}\end{aligned}$";
                    Sample(engine, label, "matrix");
                    foreach (string font in new[] { "CMU Sans Serif", "TeX Gyre Heros", "TeX Gyre Termes", "Arial" })
                        Sample(engine, new LabelSpec { Font = font }, font.Replace(" ", "-"));
                    Sample(engine, new LabelSpec { Font = "Arial", Source = @"Plain \textbf{bold} \textit{italic} $\cos x$" }, "Arial-edit");
                    bool rejected = false;
                    try { engine.Render(new LabelSpec { Source = @"$\ThisIsNotDefined$" }); }
                    catch (InvalidDataException e) { Console.WriteLine("Expected error: " + e.Message); rejected = true; }
                    Check(rejected, "An invalid label must never reuse a stale preview.");
                    Sample(engine, new LabelSpec { Source = @"$\ket{\psi} = \alpha\ket{0}+\beta\ket{1}$" }, "recovered");
                    var numbers = new LabelSpec { Source = @"\begin{align} 3 &= x \\ \cos(x) &= 3 \end{align}" };
                    var numbered = engine.Render(numbers);
                    numbers.Source = numbers.Source.Replace("align", "align*");
                    var unnumbered = engine.Render(numbers);
                    Check(numbered.Shapes.Count == unnumbered.Shapes.Count + 6, "Both equation numbers preserved");
                    Check(numbered.Bounds.Width < 12 && numbered.Bounds.Width > unnumbered.Bounds.Width + 1, "Compact tags");
                    var tags = new LabelSpec { Source = @"\begin{align} a&=x & b&=y\tag{gain}\\c&=z & d&=t\notag \end{align}
\begin{gather} a\\b\end{gather}
\begin{equation}a=b\end{equation}" };
                    Check(engine.Render(tags).Bounds.Width < 20, "Compact multi-column displays, gathers and equations");
                    TableTest(engine);
                }
                Console.WriteLine("PASS");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}

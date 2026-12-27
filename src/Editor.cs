using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("LaTeX Exporter")]
[assembly: AssemblyProduct("LaTeX Exporter")]
[assembly: AssemblyDescription("Typeset vector labels for Inkscape")]
[assembly: AssemblyVersion("0.3.2.0")]

namespace LatexExporter
{
    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            var app = new Application();
            try
            {
                using (var engine = new Typesetter())
                {
                    Task.Run((Action)engine.WarmUp);
                    var editor = new Editor(engine, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LatexExporter.settings.xml"));
                    app.Run(editor.Window);
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message, "LaTeX Exporter", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    internal sealed partial class Editor
    {
        internal readonly Window Window;
        private readonly Preferences settings;
        private readonly string settingsFile;
        private readonly Typesetter engine;
        private DispatcherOperation scheduled;
        private readonly DispatcherTimer dimPreview = new DispatcherTimer();
        private LabelSpec label { get { return settings.Current; } }
        private readonly TextBox source, size, color, dpi;
        private bool pngMode;
        private readonly ComboBox font, units, math;
        private readonly Image preview;
        private readonly TextBlock placeholder;
        private bool updating, rendering, request, finished, isOptions, skipSave;
        private int revision;
        private CancellationTokenSource active;
        private Figure current;
        private double zoom = 1;
        private enum Output { None, Clipboard, File }
        private Output pending;
        private string file;
        private T Get<T>(string name) where T : class { return (T)Window.FindName(name); }
        private Button Btn(string name) { return Get<Button>(name); }
        private void Click(string name, Action task)
        {
            Btn(name).Click += delegate { try { task(); } catch (Exception e) { Report(e.GetBaseException().Message); } };
        }
        private IntPtr Handle { get { return new WindowInteropHelper(Window).Handle; } }
        private static Brush Paint(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }

        internal Editor(Typesetter engine, string settingsFile)
        {
            this.engine = engine;
            this.settingsFile = settingsFile;
            try { settings = Preferences.Load(settingsFile); }
            catch { settings = new Preferences(); skipSave = true; }
            engine.Layout = settings.Layout;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);

            source = Get<TextBox>("Source");
            size = Get<TextBox>("SizeBox");
            color = Get<TextBox>("ColorBox");
            dpi = Get<TextBox>("DpiBox");
            dpi.Text = settings.Dpi.ToString(CultureInfo.InvariantCulture);
            font = Get<ComboBox>("FontList");
            units = Get<ComboBox>("UnitsList");
            math = Get<ComboBox>("MathList");
            preview = Get<Image>("Preview");
            placeholder = Get<TextBlock>("Placeholder");
            SetTheme();
            MainControls();
            PanelControls();
            BindLabel();
            Window.Loaded += delegate {
                source.Focus();
                if (label.Source == LabelSpec.Example) source.SelectAll();
                else source.CaretIndex = source.Text.Length;
                if (skipSave) MessageBox.Show(Window, "Could not read your settings. This session will leave the original file untouched.", Window.Title);
            };
            Window.Closed += delegate {
                finished = true;
                CancelScheduled();
                SaveSettings();
            };
        }

        private void SaveSettings()
        {
            if (skipSave || settingsFile == null) return;
            settings.Layout = engine.Layout;
            try { settings.Save(settingsFile); }
            catch (Exception e) { Report("Could not save preferences. " + e.Message); }
        }

        private void MainControls()
        {
            // Incomplete tokens are normal during typing. Report the error
            // immediately but only fade the last preview after a pause.
            dimPreview.Interval = TimeSpan.FromMilliseconds(200);
            dimPreview.Tick += delegate {
                dimPreview.Stop();
                if (current == null) preview.Opacity = .45;
            };
            var systemFonts = System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source)
                .Where(s => Regex.IsMatch(s, @"^[\p{L}\p{M}\p{N} .'-]{1,120}$"));
            font.ItemsSource = Fonts.Menu(systemFonts);
            math.ItemsSource = new[] { LabelSpec.Auto }.Concat(Fonts.MathFiles.Keys).ToList();
            units.ItemsSource = Units.Names;
            Window.PreviewKeyDown += KeyDown;
            Get<Border>("Header").MouseLeftButtonDown += (s,e) => {
                if (e.ClickCount == 2)
                    Window.WindowState = Window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                else if (e.ButtonState == MouseButtonState.Pressed) Window.DragMove();
            };
            Click("Close", Window.Close);
            Click("Minimize", delegate { Window.WindowState = WindowState.Minimized; });
            Click("Pin", delegate { settings.Pinned = !settings.Pinned; SetPin(); });
            Click("Theme", delegate { settings.Dark = !settings.Dark; settings.DarkPaper = settings.Dark; SetTheme(); });
            Click("Paper", delegate { settings.DarkPaper = !settings.DarkPaper; SetPaper(); });
            Click("ColorPicker", PickColor);
            Click("PngMode", delegate { SelectOutput(true); });
            Click("SvgMode", delegate { SelectOutput(false); });
            SelectOutput(false);
            dpi.TextChanged += delegate {
                pending = Output.None;
                if (current != null) Ready();
                else UpdateDimensions();
            };
            Click("Copy", delegate { OutputTo(Output.Clipboard); });
            Click("Save", delegate { OutputTo(Output.File); });
            Click("Fit", delegate { zoom = 1; Zoom(); });
            Click("ZoomIn", delegate { AdjustZoom(1.25); });
            Click("ZoomOut", delegate { AdjustZoom(.8); });
            Get<Border>("Sheet").SizeChanged += delegate { Zoom(); };
            Get<Border>("Sheet").PreviewMouseWheel += (s,e) => {
                if (Keyboard.Modifiers == ModifierKeys.Control) { AdjustZoom(e.Delta > 0 ? 1.25 : .8); e.Handled = true; }
            };
            size.PreviewMouseWheel += (s,e) => {
                if (!ReadStyle()) return;
                double step = (label.Unit == "in" || label.Unit == "cm") ? .01 : .1;
                double value = label.Pixels / Units.Factor(label.Unit) + Math.Sign(e.Delta) * step;
                size.Text = Units.Number(Math.Max(step, value));
                e.Handled = true;
            };
            units.SelectionChanged += delegate {
                if (updating || units.SelectedItem == null) return;
                updating = true;
                label.Unit = (string)units.SelectedItem;
                size.Text = label.Size;
                updating = false;
                if (current != null && ReadStyle()) Ready();
            };
            font.SelectionChanged += delegate {
                if (updating || font.SelectedItem == null) return;
                label.Font = (string)font.SelectedItem;
                Schedule();
            };
            source.TextChanged += delegate { if (!updating) { label.Source = source.Text; Schedule(); } };
            size.TextChanged += delegate { if (!updating) StyleChanged(); };
            color.TextChanged += delegate { if (!updating) StyleChanged(); };
            color.LostKeyboardFocus += delegate {
                if (ReadStyle()) { updating = true; color.Text = label.Color; updating = false; }
            };
        }

        private void KeyDown(object sender, KeyEventArgs args)
        {
            try
            {
                if (args.Key == Key.Enter)
                {
                    args.Handled = HandleEnter(Keyboard.FocusedElement, Keyboard.Modifiers);
                    return;
                }
                bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
                if (Get<Grid>("Overlay").Visibility == Visibility.Visible)
                {
                    if (args.Key == Key.Escape) ClosePanel();
                    else return;
                }
                else if (ctrl && args.Key == Key.S) OutputTo(Output.File);
                else if (ctrl && args.Key == Key.H) OpenPanel(false);
                else if (ctrl && args.Key == Key.OemComma) OpenPanel(true);
                else return;
                args.Handled = true;
            }
            catch (Exception e) { Report(e.Message); }
        }

        internal bool HandleEnter(IInputElement field, ModifierKeys modifiers = ModifierKeys.None)
        {
            bool ctrl = modifiers == ModifierKeys.Control;
            if (Get<Grid>("Overlay").Visibility == Visibility.Visible)
            {
                if (ctrl) ApplyPanel();
                else if (modifiers != ModifierKeys.None) return false;
                else if (field == Preamble) ApplyPanel();
                else if (field == Get<TextBox>("PresetName"))
                    Btn("SavePreset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else return false;
                return true;
            }
            if ((ctrl && field != source) || modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                OutputTo(Output.Clipboard);
                return true;
            }
            if (field == source)
            {
                if (!ctrl) return false; // Let WPF insert the newline.
            }
            else if (modifiers != ModifierKeys.None || (field != size && field != color && field != dpi)) return false;
            if (!ReadStyle() || !UpdateDimensions()) return true;
            updating = true;
            size.Text = label.Size;
            color.Text = label.Color;
            if (pngMode) dpi.Text = settings.Dpi.ToString(CultureInfo.InvariantCulture);
            updating = false;
            source.Focus();
            if (current != null) Ready();
            else { CancelScheduled(); RequestRender(); }
            return true;
        }

        private void SetPin()
        {
            Window.Topmost = settings.Pinned;
            Btn("Pin").SetResourceReference(Control.ForegroundProperty, settings.Pinned ? "Accent" : "Ink");
            Btn("Pin").Background = settings.Pinned ? (Brush)Window.Resources["Hover"] : Brushes.Transparent;
        }

        private void SetPaper()
        {
            Get<Border>("Sheet").Background = Paint(settings.DarkPaper ? "#20262D" : "#FFFFFF");
            placeholder.Foreground = Paint(settings.DarkPaper ? "#B2B8BF" : "#6C7C88");
            Btn("Paper").ToolTip = settings.DarkPaper ? "Use white preview paper" : "Use dark preview paper";
            if (current != null) DrawPreview();
        }

        internal void SetTheme()
        {
            string[] names = { "BackgroundBrush", "Panel", "Ink", "Muted", "Line", "Accent", "OnAccent", "Hover", "Good", "Error" };
            string[] palette = settings.Dark ?
                new[] { "101214","1A1E21","F6F4E9","B2B8BF","384149","80D8F5","04131A","293339","87DFBD","FF8996" } :
                new[] { "FAF9F4","FFFEFA","172535","465965","CBD2D7","005BA3","FFFDF8","E8EFF3","157355","AB3042" };
            for (int i=0; i<names.Length; i++) Window.Resources[names[i]] = Paint("#" + palette[i]);
            Get<System.Windows.Shapes.Path>("ThemeIcon").Data = Geometry.Parse(settings.Dark ?
                "M6,10 A4,4 0 1 1 14,10 4,4 0 1 1 6,10 M10,1 V3 M10,17 V19 M1,10 H3 M17,10 H19 M3.6,3.6 L5,5 M15,15 L16.4,16.4 M3.6,16.4 L5,15 M15,5 L16.4,3.6" :
                "M17,12 A7.6,7.6 0 1 1 8,3 A7,7 0 0 0 17,12 Z");
            SetPin();
            SetPaper();
        }

        private void BindLabel()
        {
            updating = true;
            source.Text = label.Source;
            color.Text = label.Color;
            units.SelectedItem = label.Unit;
            font.SelectedItem = label.Font;
            size.Text = label.Size;
            Get<Border>("Swatch").Background = Paint(label.Color);
            updating = false;
            Schedule();
        }

        private void PickColor()
        {
            using (var dialog = new System.Windows.Forms.ColorDialog {
                FullOpen = true, Color = System.Drawing.ColorTranslator.FromHtml(label.Color) })
            {
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    color.Text = String.Format("#{0:X2}{1:X2}{2:X2}", dialog.Color.R, dialog.Color.G, dialog.Color.B);
            }
        }

        private bool ReadStyle()
        {
            double value;
            if (!double.TryParse(size.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) ||
                !(value * Units.Factor(label.Unit) >= .01 && value * Units.Factor(label.Unit) <= 10000))
            {
                Report("Enter a positive font size between 0.01 and 10,000 px.");
                return false;
            }
            // Unit changes update the display only, preserving full precision.
            if (size.Text != label.Size) label.Pixels = value * Units.Factor(label.Unit);
            if (!Regex.IsMatch(color.Text, "^#?[a-fA-F0-9]{6}$"))
            {
                Report("Use a six-digit hex color, such as #005BA3.");
                return false;
            }
            label.Color = "#" + color.Text.TrimStart('#').ToUpperInvariant();
            Get<Border>("Swatch").Background = Paint(label.Color);
            return true;
        }

        private void StyleChanged()
        {
            pending = Output.None;
            if (ReadStyle() && current != null) ShowFigure(current);
        }

        private void CancelScheduled()
        {
            if (scheduled != null) scheduled.Abort();
            scheduled = null;
            dimPreview.Stop();
        }

        private void Schedule()
        {
            revision++;
            if (active != null) active.Cancel();
            request = false;
            pending = Output.None;
            CancelScheduled();
            current = null;
            Get<TextBlock>("PngSize").Text = "";
            // Keep the last drawing steady until its replacement is ready.
            // Clearing current above makes it ineligible for copy or export.
            placeholder.Visibility = preview.Source == null ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("AdvancedTitle").Text = label.Math != LabelSpec.Auto || label.Preamble.Length > 0 ? "Advanced •" : "Advanced";
            font.ToolTip = Fonts.Description(label);
            if (String.IsNullOrWhiteSpace(label.Source))
            {
                preview.Source = null;
                placeholder.Visibility = Visibility.Visible;
                placeholder.Text = "Enter a label above";
                Status("Waiting for input", "Muted");
            }
            else if (font.SelectedItem == null)
            {
                preview.Source = null;
                placeholder.Visibility = Visibility.Visible;
                placeholder.Text = "Choose another font";
                Report(label.Font + " isn't installed on this computer.");
            }
            else
            {
                placeholder.Text = "Typesetting…";
                Status("Typesetting…", "Accent");
                // Batch input already in the UI queue, without adding a
                // fixed delay before starting a new preview.
                scheduled = Window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                    scheduled = null;
                    RequestRender();
                }));
            }
        }

        // One background renderer, latest request wins. Never publish the SVG
        // of an older edit even if it finished after the user pressed Copy.
        private async void RequestRender()
        {
            if (finished || font.SelectedItem == null || String.IsNullOrWhiteSpace(label.Source)) return;
            if (rendering) { request = true; return; }
            rendering = true;
            do
            {
                request = false;
                int version = revision;
                var spec = label.Clone();
                active = new CancellationTokenSource();
                var cancel = active.Token;
                try
                {
                    var result = await Task.Run(() => engine.Render(spec, cancel));
                    if (finished || version != revision) continue;
                    request = false;
                    current = result;
                    if (!ReadStyle()) { pending = Output.None; continue; }
                    ShowFigure(result);
                    var output = pending;
                    pending = Output.None;
                    if (output != Output.None) Publish(output);
                }
                catch (Exception e)
                {
                    if (finished || version != revision) continue;
                    request = false;
                    pending = Output.None;
                    if (preview.Source == null)
                    {
                        placeholder.Visibility = Visibility.Visible;
                        placeholder.Text = "Check the LaTeX above";
                    }
                    else if (current == null) dimPreview.Start();
                    Report(e.GetBaseException().Message);
                }
                finally
                {
                    active.Dispose();
                    active = null;
                }
            } while (request && !finished);
            rendering = false;
        }

        internal void ShowFigure(Figure figure)
        {
            current = figure;
            DrawPreview();
            preview.Opacity = 1;
            placeholder.Visibility = Visibility.Collapsed;
            Zoom();
            Ready();
        }
        private void DrawPreview()
        {
            // Make default black legible on dark paper without recoloring the SVG.
            bool contrast = settings.DarkPaper && label.Color == "#000000";
            preview.Source = current.Preview(contrast ? "#F6F4E9" : label.Color);
            preview.ToolTip = contrast ? "Black ink shown in ivory on dark paper. SVG color stays black." : null;
        }
        private void AdjustZoom(double factor)
        {
            zoom = Math.Max(.25, Math.Min(12, zoom * factor));
            Zoom();
        }
        private void Zoom()
        {
            if (current == null) return;
            var sheet = Get<Border>("Sheet");
            double w = current.Bounds.Width, h = current.Bounds.Height;
            double scale = Math.Min(52, Math.Min((sheet.ActualWidth - 40) / w, (sheet.ActualHeight - 26) / h));
            if (scale <= 0) return;
            preview.Width = w * scale * zoom;
            preview.Height = h * scale * zoom;
            Btn("Fit").Content = Math.Abs(zoom - 1) < .001 ? "Fit" : Math.Round(zoom * 100) + "%";
        }

        private void OutputTo(Output output)
        {
            if (!ReadStyle() || !UpdateDimensions() || font.SelectedItem == null || String.IsNullOrWhiteSpace(label.Source)) return;
            if (output == Output.File)
            {
                var dialog = new SaveFileDialog {
                    Filter = pngMode ? "PNG image|*.png" : "SVG vector image|*.svg",
                    FileName = pngMode ? "label.png" : "label.svg"
                };
                if (dialog.ShowDialog(Window) != true) return;
                file = dialog.FileName;
            }
            if (current != null) { Publish(output); return; }
            CancelScheduled();
            pending = output;
            Status(output == Output.File ? "Saving after render…" : "Copying after render…", "Accent");
            RequestRender();
        }
        private void Publish(Output output)
        {
            if (!UpdateDimensions()) return;
            if (pngMode)
            {
                var image = new PngImage(current, label, settings.Dpi);
                if (output == Output.File) File.WriteAllBytes(file, image.Bytes);
                else LabelClipboard.WritePng(Handle, image.Bytes, image.DibV5());
            }
            else
            {
                string svg = current.Svg(label);
                if (output == Output.File) File.WriteAllText(file, svg, new UTF8Encoding(false));
                else LabelClipboard.Write(Handle, svg);
            }
            settings.Remember(label);
            Status((pngMode ? "PNG" : "SVG") + (output == Output.File ? " saved" : " copied"), "Good");
            SaveSettings();
            if (output == Output.Clipboard && settings.Minimize) Window.WindowState = WindowState.Minimized;
        }

        private void SelectOutput(bool png)
        {
            pngMode = png;
            pending = Output.None;
            var selected = Btn(png ? "PngMode" : "SvgMode");
            var other = Btn(png ? "SvgMode" : "PngMode");
            selected.SetResourceReference(Control.BackgroundProperty, "Hover");
            selected.SetResourceReference(Control.ForegroundProperty, "Accent");
            other.Background = Brushes.Transparent;
            other.SetResourceReference(Control.ForegroundProperty, "Muted");
            Get<StackPanel>("PngControls").Visibility = png ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("SaveTitle").Text = png ? "Save PNG" : "Save SVG";
            Get<TextBlock>("CopyTitle").Text = png ? "Copy PNG" : "Copy to SVG";
            Btn("Save").ToolTip = png ? "Save PNG   (Ctrl+S)" : "Save SVG   (Ctrl+S)";
            Btn("Copy").ToolTip = (png ? "Copy a transparent PNG at the selected DPI" : "Copy as vector paths for Inkscape")
                + "   (Ctrl+Shift+Enter)";
            if (current != null && ReadStyle()) Ready();
        }

        private bool UpdateDimensions()
        {
            if (!pngMode) return true;
            var output = Get<TextBlock>("PngSize");
            output.Text = "";
            int value;
            if (!int.TryParse(dpi.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value < 1 || value > 9600)
            {
                Report("Use a DPI from 1 to 9600.");
                return false;
            }
            settings.Dpi = value;
            if (current == null) return true;
            try
            {
                var dimensions = PngImage.Dimensions(current, label, value);
                output.Text = dimensions.Width + " × " + dimensions.Height + " px";
                return true;
            }
            catch (ArgumentException e) { Report(e.Message); return false; }
        }

        private void Ready()
        {
            if (!UpdateDimensions()) return;
            Status("Ready", "Good");
            Get<TextBlock>("Status").ToolTip = Fonts.Description(label);
        }
        private void Status(string text, string role)
        {
            var status = Get<TextBlock>("Status");
            status.Text = text;
            status.ToolTip = text;
            status.SetResourceReference(TextBlock.ForegroundProperty, role == "Error" ? role : "Muted");
            Get<System.Windows.Shapes.Ellipse>("Dot").SetResourceReference(System.Windows.Shapes.Shape.FillProperty, role);
        }
        private void Report(string message)
        {
            if (Get<Grid>("Overlay").IsVisible) Get<TextBlock>("PanelNote").Text = message;
            else Status(message, "Error");
        }
    }
}

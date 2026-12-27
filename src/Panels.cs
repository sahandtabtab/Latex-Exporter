using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LatexExporter
{
    internal sealed partial class Editor
    {
        private TextBox Preamble { get { return Get<TextBox>("Preamble"); } }

        private void PanelControls()
        {
            Click("Advanced", delegate { OpenPanel(true); });
            Click("Library", delegate { OpenPanel(false); });
            Click("Dismiss", ClosePanel);
            Click("Apply", ApplyPanel);
            Click("Import", delegate {
                var dialog = new OpenFileDialog { Filter = "Preamble files|*.txt;*.tex|All files|*.*" };
                if (dialog.ShowDialog(Window) == true)
                {
                    string content = File.ReadAllText(dialog.FileName);
                    if (content.Length > Preamble.MaxLength) throw new InvalidDataException("Please use a preamble up to 32,000 characters.");
                    Preamble.Text = content;
                }
            });
            Click("Export", delegate {
                var dialog = new SaveFileDialog { Filter = "Plain text|*.txt|TeX|*.tex", FileName = "preamble", DefaultExt = ".txt" };
                if (dialog.ShowDialog(Window) == true) File.WriteAllText(dialog.FileName, Preamble.Text, new UTF8Encoding(false));
            });
            Click("Clear", Preamble.Clear);
            Click("Credits", delegate {
                using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("NOTICE.md")))
                {
                    new Window {
                        Title = "About LaTeX Exporter", Width = 570, Height = 460,
                        Owner = Window, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                        Content = new TextBox { Text = reader.ReadToEnd(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                            Background = Window.Background, Foreground = Window.Foreground, Padding = new Thickness(18),
                            FontSize = 14, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
                    }.ShowDialog();
                }
            });
            math.SelectionChanged += delegate {
                if (math.SelectedItem == null) return;
                var choice = label.Clone();
                choice.Math = (string)math.SelectedItem;
                Get<TextBlock>("Pair").Text = Fonts.Description(choice);
            };
            Click("ReadSvg", delegate {
                var dialog = new OpenFileDialog { Filter = "SVG vector image|*.svg" };
                if (dialog.ShowDialog(Window) == true) Restore(LabelSpec.FromSvg(File.ReadAllText(dialog.FileName)));
            });
            Click("ReadClip", delegate { Restore(LabelClipboard.Read(Handle)); });
            Click("SavePreset", delegate {
                string name = Get<TextBox>("PresetName").Text.Trim();
                if (name.Length == 0) { Report("Name your preset first."); return; }
                if (settings.Presets.ContainsKey(name) &&
                    MessageBox.Show(Window, "Replace the existing preset?", "Save style", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                if (!ReadStyle()) return;
                var preset = new LabelSpec { Source = "" };
                preset.ApplyStyle(label);
                settings.Presets[name] = preset;
                Get<TextBox>("PresetName").Clear();
                RefreshLists();
                SaveSettings();
            });
        }

        private void Restore(LabelSpec spec)
        {
            if (MessageBox.Show(Window, "Replace the current label and render its embedded LaTeX and preamble? Only open trusted labels.",
                "Restore source", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            settings.Current = spec;
            BindLabel();
            ClosePanel();
        }
        private void OpenPanel(bool options)
        {
            isOptions = options;
            Get<TextBlock>("PanelTitle").Text = options ? "Advanced" : "History & presets";
            Get<TextBlock>("PanelNote").Text = options ? "Applies to the current label and subsequent edits." : "Select a style or reopen a recent label.";
            Btn("Apply").Content = options ? "Apply" : "Done";
            Get<StackPanel>("Options").Visibility = options ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("HistoryPanel").Visibility = options ? Visibility.Collapsed : Visibility.Visible;
            Get<Grid>("Overlay").Visibility = Visibility.Visible;
            Get<ScrollViewer>("PanelScroll").ScrollToTop();
            if (options)
            {
                math.SelectedItem = label.Math;
                Preamble.Text = label.Preamble;
                Get<TextBlock>("Pair").Text = Fonts.Description(label);
                Get<CheckBox>("Keep").IsChecked = settings.Pinned;
                Get<CheckBox>("AfterCopy").IsChecked = settings.Minimize;
                Preamble.Focus();
            }
            else
            {
                RefreshLists();
                Get<TextBox>("PresetName").Focus();
            }
        }

        private void ApplyPanel()
        {
            if (isOptions)
            {
                settings.Pinned = Get<CheckBox>("Keep").IsChecked == true;
                settings.Minimize = Get<CheckBox>("AfterCopy").IsChecked == true;
                SetPin();
                if (Preamble.Text != label.Preamble || (string)math.SelectedItem != label.Math)
                {
                    label.Preamble = Preamble.Text;
                    label.Math = (string)math.SelectedItem ?? LabelSpec.Auto;
                    Schedule();
                }
                SaveSettings();
            }
            ClosePanel();
        }
        private void ClosePanel()
        {
            Get<Grid>("Overlay").Visibility = Visibility.Collapsed;
            source.Focus();
        }
        private void RefreshLists()
        {
            StackPanel presets = Get<StackPanel>("Presets"), history = Get<StackPanel>("Recents");
            presets.Children.Clear();
            history.Children.Clear();
            foreach (var entry in settings.Presets)
            {
                var pair = entry;
                AddListItem(presets, pair.Key, pair.Value, delegate {
                    label.ApplyStyle(pair.Value);
                    BindLabel();
                    ClosePanel();
                }, delegate { settings.Presets.Remove(pair.Key); });
            }
            foreach (var recent in settings.Recent)
            {
                var item = recent;
                AddListItem(history, item.Source, item, delegate {
                    settings.Current = item.Clone();
                    BindLabel();
                    ClosePanel();
                }, delegate { settings.Recent.Remove(item); });
            }
            if (settings.Recent.Count == 0)
                history.Children.Add(new TextBlock { Text = "Copied and saved labels will appear here.", Margin = new Thickness(0,4,0,4), Opacity = .7 });
        }

        private void AddListItem(Panel target, string title, LabelSpec item, Action load, Action remove)
        {
            var row = new DockPanel();
            var delete = new Button { Content = "×", ToolTip = "Remove", FontSize = 19, Width = 34 };
            delete.Click += delegate { remove(); RefreshLists(); SaveSettings(); };
            DockPanel.SetDock(delete, Dock.Right);
            row.Children.Add(delete);
            var info = new StackPanel();
            info.Children.Add(new TextBlock { Text = title.Replace("\r", "").Replace("\n", " "), FontSize = 14,
                FontFamily = new FontFamily("Consolas"), TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = item.Font + "   ·   " + item.Size + " " + item.Unit + "   ·   " + item.Color,
                Opacity = .72, FontSize = 12 });
            var button = new Button { Content = info, HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = title };
            button.Click += delegate { load(); };
            row.Children.Add(button);
            target.Children.Add(row);
        }
    }
}

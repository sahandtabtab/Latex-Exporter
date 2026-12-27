using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace LatexExporter
{
    internal static class Fonts
    {
        // Order is normal, italic, bold, bold italic.
        internal static readonly Dictionary<string, string[]> BuiltIn = new Dictionary<string, string[]> {
            { "CMU Serif", new[] { "cmunrm", "cmunit", "cmunbx", "cmunbi" } },
            { "CMU Sans Serif", new[] { "cmunss", "cmunsi", "cmunsx", "cmunso" } },
            { "TeX Gyre Heros", Family("texgyreheros") },
            { "TeX Gyre Termes", Family("texgyretermes") }
        };
        internal const string Classic = "Latin Modern Math", Sans = "Fira Math", Times = "TeX Gyre Termes Math";
        internal static readonly Dictionary<string, string> MathFiles = new Dictionary<string, string> {
            { Classic, "latinmodern-math.otf" }, { Sans, "FiraMath-Regular.otf" }, { Times, "texgyretermes-math.otf" }
        };
        internal static readonly string[] SystemDirs = {
            Environment.GetFolderPath(Environment.SpecialFolder.Fonts),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts")
        };
        private static string[] Family(string name)
        {
            return new[] { "-regular", "-italic", "-bold", "-bolditalic" }.Select(style => name + style).ToArray();
        }
        internal static string Pair(LabelSpec spec)
        {
            if (spec.Math != LabelSpec.Auto) return spec.Math;
            if (Regex.IsMatch(spec.Font, "Times|Termes|Georgia|Cambria|Garamond", RegexOptions.IgnoreCase)) return Times;
            return Regex.IsMatch(spec.Font, "Sans|Arial|Helvetica|Myriad|Heros|Calibri|Segoe|Verdana|Tahoma|Aptos|Roboto|Lato|Inter",
                RegexOptions.IgnoreCase) ? Sans : Classic;
        }
        internal static string Description(LabelSpec spec)
        {
            return Pair(spec) + "   ·   math letters and symbols";
        }

        internal static List<string> Menu(IEnumerable<string> installed)
        {
            var names = BuiltIn.Keys.Concat(installed).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
            var first = new List<string> { "CMU Serif" };
            first.Add(names.FirstOrDefault(n => n.Equals("Arial", StringComparison.OrdinalIgnoreCase)) ?? "Arial (not installed)");
            var myriad = names.Where(n => Regex.IsMatch(n, @"^Myriad\b", RegexOptions.IgnoreCase))
                .OrderBy(n => n == "Myriad" ? 0 : n == "Myriad Pro" ? 1 : 2);
            first.AddRange(myriad.DefaultIfEmpty("Myriad (not installed)"));
            first.AddRange(names.Except(first, StringComparer.OrdinalIgnoreCase).ToList());
            return first;
        }

        // If Windows can identify all four individual files, use them in
        // place. That avoids walking every installed font for a single label.
        // Collections, aliases and simulated faces still use fontconfig.
        private static string DirectFaces(string name)
        {
            var family = new FontFamily(name);
            var files = new string[4];
            string directory = null;
            for (int i = 0; i < files.Length; i++)
            {
                var type = new Typeface(family, (i & 1) == 0 ? FontStyles.Normal : FontStyles.Italic,
                    i < 2 ? FontWeights.Normal : FontWeights.Bold, FontStretches.Normal);
                GlyphTypeface glyph;
                if (!type.TryGetGlyphTypeface(out glyph) || type.IsBoldSimulated || type.IsObliqueSimulated ||
                    !glyph.FamilyNames.Values.Contains(name, StringComparer.OrdinalIgnoreCase) || !glyph.FontUri.IsFile)
                    return null;
                string path = glyph.FontUri.LocalPath;
                if (directory == null) directory = Path.GetDirectoryName(path);
                if (!Fonts.SystemDirs.Contains(directory, StringComparer.OrdinalIgnoreCase) ||
                    !String.Equals(Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase) ||
                    !Regex.IsMatch(path, @"^[\p{L}\p{M}\p{N} :\\._'()-]+\.(otf|ttf)$", RegexOptions.IgnoreCase))
                    return null;
                files[i] = Path.GetFileName(path);
            }
            if (files.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 4) return null;
            return @"\setmainfont{" + files[0] + "}[Path={" + directory.Replace('\\', '/') +
                "/},ItalicFont=" + files[1] + ",BoldFont=" + files[2] + ",BoldItalicFont=" + files[3] + "]";
        }

        internal static string Commands(LabelSpec spec, out bool scanFonts)
        {
            scanFonts = false;
            string[] faces;
            var cmd = new StringBuilder();
            if (BuiltIn.TryGetValue(spec.Font, out faces))
            {
                cmd.AppendLine(@"\setmainfont{" + faces[0] + ".otf}[ItalicFont=" + faces[1] +
                    ".otf,BoldFont=" + faces[2] + ".otf,BoldItalicFont=" + faces[3] + ".otf]");
            }
            else
            {
                if (!Regex.IsMatch(spec.Font, @"^[\p{L}\p{M}\p{N} .'-]{1,120}$"))
                    throw new InvalidDataException("Choose a supported installed font.");
                string direct = DirectFaces(spec.Font);
                scanFonts = direct == null;
                cmd.AppendLine(direct ?? (@"\setmainfont{" + spec.Font + "}"));
            }
            string mathFile;
            if (!MathFiles.TryGetValue(Pair(spec), out mathFile))
                throw new InvalidDataException("Select a supported math font under Advanced.");
            cmd.AppendLine(@"\setmathfont{" + mathFile + "}");
            return cmd.ToString();
        }
    }

    internal sealed class Typesetter : IDisposable
    {
        private readonly object gate = new object();
        private readonly object runtimeGate = new object();
        private readonly string session = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            ".latex-session-" + Guid.NewGuid().ToString("N"));
        private readonly Dictionary<string, GlyphTypeface> faces = new Dictionary<string, GlyphTypeface>(StringComparer.OrdinalIgnoreCase);
        private bool fontsReady, runtimeReady;
        private volatile bool closed;
        private TexWorker worker;
        internal int WorkerStarts { get; private set; }
        private sealed class RenderedLabel
        {
            internal string Document, Layout;
            internal Figure Figure;
        }
        // Reusing an edit, undo, or a recent label doesn't need another process.
        private readonly LinkedList<RenderedLabel> recent = new LinkedList<RenderedLabel>();
        private int shapeCount;
        private Figure Remember(string document, Figure result)
        {
            recent.AddFirst(new RenderedLabel { Document = document, Layout = Layout, Figure = result });
            shapeCount += result.Shapes.Count;
            while (recent.Count > 1 && (recent.Count > 20 || shapeCount > 4096))
            {
                shapeCount -= recent.Last.Value.Figure.Shapes.Count;
                recent.RemoveLast();
            }
            return result;
        }
        internal volatile string Layout;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly string Spacing = Resource("LabelSpacing.tex"), Loop = Resource("Worker.tex");
        private static string Resource(string name)
        {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))
                return reader.ReadToEnd();
        }
        private string FileName(string name) { return Path.Combine(session, name); }

        internal void WarmUp()
        {
            // Restoring an XDV uses only the fonts, so it can happen while
            // the engine is still unpacking. A real render retries on error.
            try { PrepareRuntime(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // A settings file can travel to another PC. Only reuse layouts made
        // with our exact build, exact document and bundled fonts. Keep raw
        // glyph positions private to settings, never inside the shared SVG.
        private static string LayoutKey(string document, string encoded)
        {
            string identity = typeof(Typesetter).Module.ModuleVersionId + "\n" + document + "\n" + encoded;
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Utf8.GetBytes(identity)));
        }

        private Figure RestoreLayout(string document, string layout)
        {
            if (layout == null || layout.Length <= 44 || layout.Length > 256000) return null;
            string encoded = layout.Substring(44);
            if (layout.Substring(0,44) != LayoutKey(document, encoded)) return null;
            try
            {
                return Xdv.Decode(Convert.FromBase64String(encoded), Resolve);
            }
            catch (Exception) { return null; }
        }

        private static ZipArchive Payload()
        {
            return new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload"), ZipArchiveMode.Read);
        }

        private void PrepareRuntime()
        {
            lock (runtimeGate)
            {
                if (runtimeReady || closed) return;
                Directory.CreateDirectory(session);
                Directory.CreateDirectory(FileName("cache"));
                Extract(false);
                runtimeReady = true;
            }
        }

        private void Extract(bool fonts)
        {
            using (var zip = Payload())
                foreach (var entry in zip.Entries.Where(x => x.Name.EndsWith(".otf") == fonts))
                    entry.ExtractToFile(FileName(entry.Name), true);
        }

        private void PrepareFonts()
        {
            if (fontsReady) return;
            Directory.CreateDirectory(session);
            Extract(true);
            fontsReady = true;
        }

        internal GlyphTypeface Resolve(string name, int index)
        {
            string path = Path.IsPathRooted(name) ? Path.GetFullPath(name) : FileName(Path.GetFileName(name));
            var parent = Path.GetDirectoryName(path);
            if ((!parent.Equals(session, StringComparison.OrdinalIgnoreCase) &&
                 !Fonts.SystemDirs.Contains(parent, StringComparer.OrdinalIgnoreCase)) ||
                !Regex.IsMatch(path, @"\.(otf|ttf|ttc)$", RegexOptions.IgnoreCase))
                throw new InvalidDataException("This typeface is outside the supported font folders.");
            if (index != 0) throw new InvalidDataException("This font collection uses an unsupported face. Choose an individual font.");
            GlyphTypeface result;
            if (!faces.TryGetValue(path, out result))
            {
                result = new GlyphTypeface(new Uri(path));
                faces.Add(path, result);
            }
            return result;
        }

        // Primitive TeX centers $$ displays on the full, intentionally wide
        // page. Route them through amsmath's flush-left display instead. Keep
        // adjacent inline runs ($a$$b$), quoted dollars and comments intact.
        internal static string DisplayMath(string source)
        {
            if (!source.Contains("$$")) return source;
            var result = new StringBuilder(source.Length);
            bool inline = false, display = false;
            for (int i = 0; i < source.Length; i++)
            {
                char c = source[i];
                if (c == '\\' && i + 1 < source.Length)
                    result.Append(c).Append(source[++i]);
                else if (c == '%')
                {
                    int end = source.IndexOfAny(new[] { '\r', '\n' }, i);
                    if (end == -1) end = source.Length;
                    result.Append(source, i, end - i);
                    i = end - 1;
                }
                else if (c == '$' && !inline && i + 1 < source.Length && source[i+1] == '$')
                {
                    result.Append(display ? @"\]" : @"\[");
                    display = !display;
                    i++;
                }
                else
                {
                    if (c == '$' && !display) inline = !inline;
                    result.Append(c);
                }
            }
            return result.ToString();
        }

        // Don't let an unfinished group swallow the worker's own closing
        // commands while the user is still typing. For fragments that define
        // grouping macros or use verbatim text, defer to TeX itself.
        private static void CheckGroups(string source, string preamble)
        {
            if (source.Contains(@"\verb") || source.Contains(@"\def") || source.Contains(@"\newcommand") ||
                preamble.Contains(@"\begin") || preamble.Contains(@"\end")) return;
            int braces = 0, environments = 0, displays = 0;
            foreach (Match match in Regex.Matches(source, @"%[^\n]*|\\(?:begin|end)\b|\\.|[{}]"))
            {
                switch (match.Value)
                {
                    case "{": braces++; break;
                    case "}": braces--; break;
                    case @"\begin": environments++; break;
                    case @"\end": environments--; break;
                    case @"\[": displays++; break;
                    case @"\]": displays--; break;
                }
            }
            if (braces != 0) throw new InvalidDataException("Check the matching braces in your label.");
            if (environments != 0) throw new InvalidDataException(@"Check the matching \begin and \end commands.");
            if (displays != 0) throw new InvalidDataException("Close the display math in your label.");
        }

        private static string Setup(LabelSpec spec, out bool scanFonts)
        {
            // Only accept trusted label fragments. File access is restricted in
            // texmf.cnf and shell escape is disabled when starting the worker.
            if (Regex.IsMatch(spec.Source + "\n" + spec.Preamble,
                @"\\(input|include|includeonly|includegraphics|openin|openout|read|write|immediate|catcode|csname|special|documentclass|directlua|usepackagewithoptions|filecontents|readline|shipout|typeout|endinput|errorstopmode|nonstopmode|scrollmode|batchmode)\b|\\(?:begin|end)\s*\{document\}|\^\^"))
                throw new InvalidDataException("Use a label fragment without file access or document commands.");
            // booktabs measures em and ex at load time. Load it once per
            // worker with the chosen font, before the user's preamble.
            return Fonts.Commands(spec, out scanFonts) + @"\usepackage{booktabs}
\let\boldsymbol\symbfit
\let\bm\symbfit
\pagestyle{empty}
\setlength{\parindent}{0pt}
\setlength{\mathindent}{0pt}
\setlength{\textwidth}{4000pt}
\setlength{\textheight}{4000pt}
" + Spacing + "\n" + spec.Preamble + @"
\nofiles
\begin{document}
\raggedright\fontsize{10pt}{12pt}\selectfont
\setlength{\abovedisplayskip}{4pt}
\setlength{\belowdisplayskip}{4pt}
\setlength{\abovedisplayshortskip}{4pt}
\setlength{\belowdisplayshortskip}{4pt}
" + Loop;
        }

        private void StartWorker(string setup, bool scanFonts)
        {
            if (worker != null) worker.Dispose();
            worker = null;
            worker = new TexWorker(session, setup, scanFonts, () => closed);
            WorkerStarts++;
        }

        private void WarmRestoredLabel(string setup)
        {
            // A restored layout can be drawn before the engine has finished
            // unpacking. Load its fonts while the user looks at that preview.
            try
            {
                PrepareRuntime();
                lock (gate)
                    if (!closed && worker == null) StartWorker(setup, false);
            }
            catch (Exception) { /* Retry on the first real edit and report errors there. */ }
        }

        internal Figure Render(LabelSpec spec, CancellationToken cancel = default(CancellationToken))
        {
            if (String.IsNullOrWhiteSpace(spec.Source)) throw new InvalidDataException("Enter a label to preview.");
            // XML settings normalize CRLF to LF on load. Treat both forms as
            // the same TeX so a saved multiline label hits its layout cache.
            bool scanFonts;
            string setup = Setup(spec, out scanFonts).Replace("\r\n", "\n").Replace('\r', '\n');
            string source = DisplayMath(spec.Source).Replace("\r\n", "\n").Replace('\r', '\n');
            CheckGroups(source, spec.Preamble);
            string document = setup + "\n" + source;
            lock (gate)
            {
                if (closed) throw new ObjectDisposedException("Typesetter");
                cancel.ThrowIfCancellationRequested();
                var cached = recent.FirstOrDefault(r => r.Document == document);
                if (cached != null)
                {
                    recent.Remove(cached);
                    recent.AddFirst(cached);
                    Layout = cached.Layout;
                    return cached.Figure;
                }
                PrepareFonts();
                cancel.ThrowIfCancellationRequested();
                bool portable = Fonts.BuiltIn.ContainsKey(spec.Font);
                var restored = portable ? RestoreLayout(document, Layout) : null;
                if (restored != null)
                {
                    Task.Run(() => WarmRestoredLabel(setup));
                    return Remember(document, restored);
                }
                PrepareRuntime();
                cancel.ThrowIfCancellationRequested();
                if (closed) throw new ObjectDisposedException("Typesetter");
                Layout = null;
                if (worker == null || !worker.Reusable || worker.Setup != setup)
                    StartWorker(setup, scanFonts);
                cancel.ThrowIfCancellationRequested();
                byte[] page;
                Figure figure;
                try { figure = worker.Render(source, Resolve, cancel, out page); }
                finally
                {
                    if (!worker.Reusable)
                    {
                        worker.Dispose();
                        worker = null;
                    }
                }
                if (portable && page.Length < 190000)
                {
                    string encoded = Convert.ToBase64String(page);
                    Layout = LayoutKey(document, encoded) + encoded;
                }
                return Remember(document, figure);
            }
        }

        public void Dispose()
        {
            closed = true;
            lock (gate)
            lock (runtimeGate)
            {
                if (worker != null) worker.Dispose();
                recent.Clear();
                faces.Clear();
                if (!Directory.Exists(session)) return;
                // WPF can retain font handles until its finalizers run.
                GC.Collect();
                GC.WaitForPendingFinalizers();
                for (int i = 0; i < 6; i++)
                {
                    try { Directory.Delete(session, true); return; }
                    catch (IOException) { Thread.Sleep(70); }
                    catch (UnauthorizedAccessException) { Thread.Sleep(70); }
                }
            }
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Xml.Linq;

namespace LatexExporter
{
    // Own one interactive XeTeX process for a particular font pair and
    // preamble. All calls are serialized by Typesetter's render lock.
    internal sealed class TexWorker : IDisposable
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private readonly Process engine;
        private readonly string output;
        private readonly Xdv.Pages pages = new Xdv.Pages();
        private readonly Func<bool> closing;
        private readonly Task<string> stderr;
        private int edits;
        private bool damaged;
        internal readonly string Setup;

        internal TexWorker(string session, string setup, bool systemFonts, Func<bool> closing)
        {
            output = Path.Combine(session, "worker.xdv");
            this.closing = closing;
            Setup = setup;
            var config = new XElement("fontconfig", new XElement("cachedir", new XAttribute("prefix", "cwd"), "cache"));
            if (systemFonts)
                foreach (var dir in Fonts.SystemDirs.Where(Directory.Exists))
                    config.Add(new XElement("dir", dir.Replace('\\', '/')));
            config.Save(Path.Combine(session, "fonts.conf"));
            File.WriteAllText(Path.Combine(session, "worker.tex"), setup, Utf8);
            var start = new ProcessStartInfo(Path.Combine(session, "xetex.exe"),
                "-no-shell-escape -no-pdf -file-line-error -interaction=nonstopmode -fmt=labels worker.tex") {
                WorkingDirectory = session, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8
            };
            // In particular do not inherit any installed TeX's search paths.
            var env = start.EnvironmentVariables;
            env.Clear();
            env["SystemRoot"] = env["WINDIR"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            env["PATH"] = Environment.SystemDirectory;
            env["HOME"] = env["TEMP"] = env["TMP"] = session;
            env["TEXMFCNF"] = ".";
            engine = Process.Start(start);
            stderr = engine.StandardError.ReadToEndAsync();
            try
            {
                // Finish initial font loading even when a newer keystroke has
                // superseded the first job. The next edit can use it immediately.
                string error = WaitForReady(CancellationToken.None);
                if (error != null) throw new InvalidDataException(error);
            }
            catch { Dispose(); throw; }
        }

        internal bool Reusable
        {
            get { return !damaged && edits < 2048 && !engine.HasExited; }
        }

        internal Figure Render(string source, Func<string, int, GlyphTypeface> resolve,
                               CancellationToken cancel, out byte[] layout)
        {
            damaged = true;
            edits++;
            // Avoid the Windows console code page and per-edit file I/O.
            byte[] request = Utf8.GetBytes(source.Replace('\n', '\u2028') + "\n");
            var input = engine.StandardInput.BaseStream;
            input.Write(request, 0, request.Length);
            input.Flush();
            string error = WaitForReady(cancel);
            Figure result;
            try { result = pages.Next(output, resolve, out layout); }
            catch { if (error != null) throw new InvalidDataException(error); throw; }
            damaged = false;
            if (error != null) throw new InvalidDataException(error);
            if (result.Bounds.IsEmpty) throw new InvalidDataException("The label has no visible output.");
            return result;
        }

        private string WaitForReady(CancellationToken cancel)
        {
            var reply = Task.Run((Func<string>)ReadReply);
            var timer = Stopwatch.StartNew();
            while (!((IAsyncResult)reply).AsyncWaitHandle.WaitOne(25))
            {
                // A normal edit finishes in a few ms. Let it finish so its
                // page and any new font records stay in sync with the reader.
                if (closing() || (cancel.IsCancellationRequested && timer.ElapsedMilliseconds > 250)
                    || timer.ElapsedMilliseconds > 15000)
                {
                    cancel.ThrowIfCancellationRequested();
                    throw new InvalidDataException("Rendering timed out. Check the LaTeX for loops.");
                }
            }
            return reply.GetAwaiter().GetResult();
        }

        private string ReadReply()
        {
            string line, error = null;
            while ((line = engine.StandardOutput.ReadLine()) != null)
            {
                if (line == "LabelReady") return error;
                if (line == "LabelUnbalanced")
                    throw new InvalidDataException(error ?? "Close any open groups or environments.");
                if (error != null) continue;
                if (line.Contains("Missing character:") || line.Contains("could not represent character"))
                    error = "A character is unavailable in the selected font. Choose another font or math pairing.";
                else if (line.Contains("Font shape") && line.Contains("undefined"))
                    error = "The selected font is missing a requested style.";
                else
                {
                    var m = Regex.Match(line, @"^(?:.*?:\d+: |! )(.+)$");
                    if (m.Success) error = m.Groups[1].Value.Trim();
                }
            }
            throw new InvalidDataException(error ?? (String.IsNullOrWhiteSpace(stderr.Result)
                ? "The renderer stopped. Check the LaTeX." : stderr.Result.Trim()));
        }

        public void Dispose()
        {
            try { if (!engine.HasExited) engine.Kill(); }
            catch (InvalidOperationException) { }
            engine.WaitForExit();
            engine.Dispose();
        }
    }
}

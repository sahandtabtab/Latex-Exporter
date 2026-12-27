using System;
using System.IO;
using System.Runtime.InteropServices;

namespace LatexExporter
{
    // Opt-in integration test only. This replaces the Windows clipboard.
    internal static class PasteTest
    {
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern IntPtr CreateWindowEx(uint style, string cls, string title, uint flags, int x, int y, int w, int h,
            IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);

        public static int Main(string[] args)
        {
            if (args.Length != 1 || args[0] != "--replace-clipboard") return 2;
            var nil = IntPtr.Zero;
            var owner = CreateWindowEx(0, "STATIC", "Label test", 0, 0,0,1,1,nil,nil,nil,nil);
            if (owner == nil) return 3;
            try
            {
                string svg = File.ReadAllText("build/voltage.svg");
                LabelClipboard.Write(owner, svg);
                if (LabelClipboard.Read(owner).Source != LabelSpec.Example) throw new InvalidDataException("Clipboard roundtrip failed.");
                Console.WriteLine("PASS   Windows SVG clipboard write and source recovery");
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { DestroyWindow(owner); }
        }
    }
}

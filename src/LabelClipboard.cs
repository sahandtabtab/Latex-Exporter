using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml.Linq;

namespace LatexExporter
{
    // Publish native bytes. Avoid .NET object serialization and text fallback.
    internal static class LabelClipboard
    {
        private const uint Movable = 2;
        internal static readonly string[] Formats = { "image/x-inkscape-svg", "image/svg+xml", "SVG Image" };

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
        [DllImport("user32.dll")] private static extern bool EmptyClipboard();
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr memory);

        private static void Open(IntPtr window)
        {
            for (int tries = 0; tries < 10; tries++)
            {
                if (OpenClipboard(window)) return;
                Thread.Sleep(15);
            }
            throw new IOException("The clipboard is busy. Try again.");
        }

        internal static void Write(IntPtr window, string svg)
        {
            // Inkscape 1.4 unwraps the clipboard's outer group on paste.
            // Keep the real group and source one level inside that envelope.
            var doc = XElement.Parse(svg);
            var label = doc.Element(doc.Name.Namespace + "g");
            if (label == null) throw new InvalidDataException("No label to copy.");
            label.ReplaceWith(new XElement(label.Name, new XElement(label)));
            var bytes = Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));
            Publish(window, Array.ConvertAll(Formats, RegisterClipboardFormat), new[] { bytes, bytes, bytes });
        }

        internal static void WritePng(IntPtr window, byte[] png, byte[] bitmap)
        {
            const uint dibV5 = 17;
            Publish(window, new[] { RegisterClipboardFormat("PNG"), RegisterClipboardFormat("image/png"), dibV5 },
                new[] { png, png, bitmap });
        }

        private static void Publish(IntPtr window, uint[] formats, byte[][] data)
        {
            Open(window);
            try
            {
                int published = 0;
                for (int i = 0; i < formats.Length; i++)
                {
                    uint format = formats[i];
                    byte[] bytes = data[i];
                    if (format == 0) continue;
                    IntPtr block = GlobalAlloc(Movable, (UIntPtr)bytes.Length);
                    if (block == IntPtr.Zero) throw new OutOfMemoryException();
                    try
                    {
                        IntPtr target = GlobalLock(block);
                        if (target == IntPtr.Zero) throw new IOException("Could not prepare the clipboard.");
                        try { Marshal.Copy(bytes, 0, target, bytes.Length); }
                        finally { GlobalUnlock(block); }
                        if (published == 0 && !EmptyClipboard()) throw new IOException("Could not update the clipboard.");
                        if (SetClipboardData(format, block) != IntPtr.Zero)
                        {
                            block = IntPtr.Zero; // Ownership transferred to Windows.
                            published++;
                        }
                    }
                    finally { if (block != IntPtr.Zero) GlobalFree(block); }
                }
                if (published == 0) throw new IOException("Windows could not copy the label.");
            }
            finally { CloseClipboard(); }
        }

        internal static LabelSpec Read(IntPtr window)
        {
            Open(window);
            try
            {
                foreach (string name in Formats)
                {
                    IntPtr data = GetClipboardData(RegisterClipboardFormat(name));
                    if (data == IntPtr.Zero) continue;
                    ulong size = GlobalSize(data).ToUInt64();
                    if (size == 0 || size > 16000000) continue;
                    IntPtr ptr = GlobalLock(data);
                    if (ptr == IntPtr.Zero) continue;
                    byte[] bytes = new byte[(int)size];
                    try { Marshal.Copy(ptr, bytes, 0, bytes.Length); }
                    finally { GlobalUnlock(data); }
                    return LabelSpec.FromSvg(Encoding.UTF8.GetString(bytes).Trim('\0', '\uFEFF'));
                }
                throw new InvalidDataException("Copy a label made with LaTeX Exporter in Inkscape first.");
            }
            finally { CloseClipboard(); }
        }
    }
}

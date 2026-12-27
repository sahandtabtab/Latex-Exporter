using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LatexExporter
{
    internal static class Units
    {
        internal static readonly string[] Names = { "mm", "cm", "pt", "px", "in", "pc" };
        internal static double Factor(string name)
        {
            switch (name)
            {
                case "mm": return 96 / 25.4;
                case "cm": return 96 / 2.54;
                case "pt": return 96 / 72.0;
                case "px": return 1;
                case "in": return 96;
                case "pc": return 16;
                default: throw new ArgumentException("Unknown font unit.");
            }
        }
        internal static string Number(double v)
        {
            return v.ToString("0.#########", CultureInfo.InvariantCulture);
        }
    }

    internal sealed class LabelSpec
    {
        internal const string Example = @"Voltage $V_\eta$ between leads";
        internal const string Auto = "Automatic";
        internal string Source = Example, Preamble = "", Font = "CMU Serif", Math = Auto;
        internal string Unit = "pt", Color = "#000000";
        // Keep the original 4 mm physical size when displaying it in points.
        internal double Pixels = 4 * Units.Factor("mm");

        internal LabelSpec Clone() { return (LabelSpec)MemberwiseClone(); }
        internal void ApplyStyle(LabelSpec other)
        {
            Font = other.Font;
            Math = other.Math;
            Unit = other.Unit;
            Pixels = other.Pixels;
            Color = other.Color;
        }
        internal string Size { get { return (Pixels / Units.Factor(Unit)).ToString("0.######", CultureInfo.InvariantCulture); } }

        internal XElement ToXml()
        {
            return new XElement("label", new XAttribute("font", Font), new XAttribute("math", Math),
                new XAttribute("unit", Unit), new XAttribute("px", Pixels), new XAttribute("color", Color),
                new XElement("source", Source), new XElement("preamble", Preamble));
        }
        internal static LabelSpec Read(XElement el)
        {
            var item = new LabelSpec {
                Font = (string)el.Attribute("font"), Math = (string)el.Attribute("math"),
                Color = (string)el.Attribute("color"), Unit = (string)el.Attribute("unit"),
                Pixels = (double)el.Attribute("px"), Source = (string)el.Element("source") ?? "",
                Preamble = (string)el.Element("preamble") ?? ""
            };
            if (String.IsNullOrWhiteSpace(item.Font) || String.IsNullOrWhiteSpace(item.Math) ||
                !Units.Names.Contains(item.Unit) || !(item.Pixels >= 0.01 && item.Pixels <= 10000) ||
                !Regex.IsMatch(item.Color ?? "", "^#[0-9a-fA-F]{6}$"))
                throw new InvalidDataException("This label has invalid settings.");
            return item;
        }
        internal static XElement Parse(string text)
        {
            using (var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16000000 }))
                return XElement.Load(reader, LoadOptions.PreserveWhitespace);
        }
        internal string Metadata()
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(ToXml().ToString(SaveOptions.DisableFormatting)));
        }
        internal static LabelSpec FromSvg(string svg)
        {
            var meta = Parse(svg).DescendantsAndSelf().Attributes("data-latex-exporter").FirstOrDefault();
            if (meta == null) throw new InvalidDataException("No LaTeX Exporter source found in this SVG.");
            return Read(Parse(Encoding.UTF8.GetString(Convert.FromBase64String(meta.Value))));
        }
    }

    internal sealed class Preferences
    {
        internal bool Dark, Pinned, Minimize, DarkPaper;
        internal int Dpi = 300;
        internal string Layout;
        internal LabelSpec Current = new LabelSpec();
        internal readonly List<LabelSpec> Recent = new List<LabelSpec>();
        internal readonly SortedDictionary<string, LabelSpec> Presets =
            new SortedDictionary<string, LabelSpec>(StringComparer.OrdinalIgnoreCase);

        internal void Remember(LabelSpec item)
        {
            string key = item.Metadata();
            Recent.RemoveAll(x => x.Metadata() == key);
            Recent.Insert(0, item.Clone());
            if (Recent.Count > 30) Recent.RemoveAt(30);
        }

        internal static Preferences Load(string file)
        {
            if (!File.Exists(file)) return new Preferences();
            XElement doc = LabelSpec.Parse(File.ReadAllText(file));
            var state = new Preferences {
                Dpi = (int?)doc.Attribute("dpi") ?? 300,
                Dark = (bool?)doc.Attribute("dark") ?? false,
                DarkPaper = (bool?)doc.Attribute("paper") ?? false,
                Pinned = (bool?)doc.Attribute("pin") ?? false,
                Minimize = (bool?)doc.Attribute("minimize") ?? false,
                Layout = (string)doc.Element("layout"),
                Current = LabelSpec.Read(doc.Element("label"))
            };
            if (state.Dpi < 1 || state.Dpi > 9600) state.Dpi = 300;
            foreach (var el in doc.Elements("preset")) state.Presets[(string)el.Attribute("name")] = LabelSpec.Read(el.Element("label"));
            foreach (var el in doc.Elements("recent").Elements("label").Take(30)) state.Recent.Add(LabelSpec.Read(el));
            return state;
        }
        internal void Save(string file)
        {
            var doc = new XElement("settings", new XAttribute("dark", Dark), new XAttribute("pin", Pinned),
                new XAttribute("dpi", Dpi),
                new XAttribute("paper", DarkPaper), new XAttribute("minimize", Minimize), Current.ToXml(),
                Layout == null ? null : new XElement("layout", Layout),
                new XElement("recent", Recent.Select(x => x.ToXml())),
                Presets.Select(x => new XElement("preset", new XAttribute("name", x.Key), x.Value.ToXml())));
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            doc.Save(tmp);
            if (File.Exists(file)) File.Replace(tmp, file, null);
            else File.Move(tmp, file);
        }
    }
}

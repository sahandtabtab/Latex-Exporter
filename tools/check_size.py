"""Compare our actual exported outlines with live Inkscape text at 4 mm."""
import csv
import os
from pathlib import Path
import subprocess
import sys
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "build"
NS = "http://www.w3.org/2000/svg"
ET.register_namespace("", NS)
profile = ROOT / ".work" / "inkscape"
profile.mkdir(parents=True, exist_ok=True)
env = dict(os.environ)
for key in ["TMP", "TEMP", "XDG_CONFIG_HOME", "XDG_CACHE_HOME", "XDG_DATA_HOME",
            "LOCALAPPDATA", "APPDATA", "USERPROFILE", "HOME"]:
    env[key] = str(profile)
env["INKSCAPE_PROFILE_DIR"] = str(profile / "profile")
env["FONTCONFIG_FILE"] = str(profile / "fonts.conf")
config = ET.Element("fontconfig")
for directory in (ROOT / ".work" / "tex-files", Path(os.environ["WINDIR"]) / "Fonts"):
    ET.SubElement(config, "dir").text = directory.as_posix()
ET.SubElement(config, "cachedir").text = (profile / "cache").as_posix()
ET.ElementTree(config).write(env["FONTCONFIG_FILE"], encoding="utf-8")
inkscape = sys.argv[1] if len(sys.argv) > 1 else r"C:\Program Files\Inkscape\bin\inkscape.com"

svg = ET.Element("{%s}svg" % NS, {"width": "480", "height": "260"})
for i, (file, font) in enumerate((("voltage", "CMU Serif"), ("Arial", "Arial"))):
    label = ET.parse(BUILD / (file + ".svg")).getroot()
    outlines = ET.SubElement(svg, "g", id="outline" + str(i), transform=f"translate(40 {35 + i*100})")
    # Reuse exactly the first word from the mixed label.
    outlines.extend(list(label[0])[:7])
    text = ET.SubElement(svg, "text", id="text" + str(i), x="180", y=str(47 + i*100),
                         style=f"font-size:4mm;font-family:'{font}'")
    text.text = "Voltage"
ET.ElementTree(svg).write(BUILD / "measure.svg", encoding="utf-8")
rows = subprocess.check_output([inkscape, "--query-all", str(BUILD / "measure.svg")], env=env, cwd=BUILD, text=True)
by_id = {r[0]: tuple(float(v) for v in r[-2:]) for r in csv.reader(rows.splitlines()) if len(r) >= 5}
for i, font in enumerate(["CMU Serif", "Arial"]):
    live, paths = by_id["text"+str(i)], by_id["outline"+str(i)]
    print(font, "native 4 mm", live, "outlined", paths, "in CSS pixels")
    assert abs(live[1]-paths[1]) < 0.02 and abs(live[0]-paths[0]) < 0.08, "Check font scale or shaping"

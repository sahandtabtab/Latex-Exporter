# LaTeX Exporter

A portable Windows x64 editor for mixed text and math labels in Inkscape.

## Build your copy

This repository shares the source code. To make the app on Windows 10 or 11 (x64), you need an internet connection for the first build and [Python 3.9 or newer](https://www.python.org/downloads/windows/) available as `python` on your PATH.

1. On GitHub, choose **Code → Download ZIP** and extract the ZIP to a writable folder.
2. Double-click **Build.cmd** in the extracted folder. It downloads the required files, checks them against the pinned checksums and compiles the app using the Windows .NET Framework tools.
3. When the build finishes, open `dist\LatexExporter.exe`. You can copy just that file to another Windows x64 computer. It runs offline without Python or a separate LaTeX installation.

## Use it

1. Run `dist\LatexExporter.exe` in a writable folder on Windows 10 or 11. Only this executable needs to travel. The first preview can take several seconds while the embedded renderer starts.
2. Type a fragment such as `Voltage $V_\eta$ between leads`. New installations default to **CMU Serif** and **pt**. The initial size is 11.338583 pt (4 mm). Saved labels keep their chosen units and size.
3. Use **Enter** for a new line. Preview updates automatically. **Ctrl+Enter** applies edits immediately in the LaTeX box. Press **Ctrl+Shift+Enter** or **Copy to SVG** to copy. You can request a copy during rendering. Wait for **SVG copied**.
4. In Inkscape, use the Select tool and press **Ctrl+V**. You get one transparent group of vector paths. The SVG is also available through **Save SVG**.

The size field represents the typeface's em size, just like Inkscape's text toolbar. The selection box measures the visible ink. Subscripts, descenders and whitespace affect that box. Switching units keeps the same size. Fit and preview zoom affect the window only. Numbered `align` environments keep equation numbers close to the formula. Use `align*` to omit them.

### Copy or save a transparent PNG

Choose **PNG** next to the export buttons. Set **DPI** beside the preview, check the pixel dimensions, then use **Copy PNG** or **Save PNG**. The setting starts at 300 DPI and is remembered. Each launch starts in SVG mode. Use **SVG** to switch back at any time.

PNG uses the label's physical size, rounds up to whole pixels, and records the requested pixel density. Some receiving apps ignore density metadata. The app also publishes a Windows bitmap for programs that cannot paste a PNG directly. DPI can range from 1 to 9600. To limit memory use, the output is capped at 16 million pixels and 16,384 pixels per side. PNG files contain only the image. To revise the label, keep its SVG or use History.

| Control | Action |
| --- | --- |
| Enter | Insert a line in the LaTeX box, apply other fields or save a named preset |
| Shift+Enter | Insert a line break in the source or preamble |
| Ctrl+Enter | Apply in the LaTeX box or an open panel. Copy elsewhere in the main window |
| Ctrl+Shift+Enter | Copy the selected format from anywhere in the main editor |
| Ctrl+S | Save an SVG or PNG in the selected format |
| Ctrl+H | Open recent labels, named styles and source recovery |
| Ctrl+comma | Open Advanced |
| Escape | Dismiss the current panel |
| Mouse wheel on size | Nudge the font size |
| Ctrl+wheel on preview | Zoom the preview |
| Sun or moon | Switch the app theme and preview paper together |
| Half-filled circle | Override the preview paper until the next theme switch |
| Pin | Keep the editor above other windows |

Dark paper shows black ink in ivory so you can read the preview. Both output formats keep your selected ink color and a transparent background.

**Advanced** includes a math override, optional minimize after copy, and a custom preamble. The preamble starts empty. Import or export UTF-8 `.txt` or `.tex` files. Apply saves the preamble for subsequent labels. A preset stores just the font pairing, size, unit and color.

To revise a label, copy its group in Inkscape and use **History → From clipboard**, or choose **From SVG file**. This restores the first recognized label in the SVG. Paste the revised version into your figure. Ungrouping, optimizing SVG or stripping custom attributes can remove the source. Recent labels are another way to recover it.

## Examples

```tex
Voltage $V_\eta$ between leads
$\ket{\psi}=\alpha\ket{0}+\beta\ket{1}$
$\braket{\phi|\psi}$ and $\bra{0}\boldsymbol{\sigma}\ket{1}$
$\begin{aligned} E &= mc^2 \\ F &= ma \end{aligned}$
$\begin{pmatrix} 0 & 1 \\ 1 & 0 \end{pmatrix}$
```

Use one fragment at a time. Both `$$…$$` and `\[…\]` use the same compact display layout. Ordinary TeX rules apply, so write `\%` for a percent sign and `\&` for a literal ampersand. To reuse a command, put `\newcommand{\ham}{\mathcal{H}}` in the preamble and type `$\ham\ket{\psi}=E\ket{\psi}$` in the editor.

### Tables

Paste a `tabular` directly into the LaTeX box. The `booktabs` rules work with an empty custom preamble. Existing preambles containing `\usepackage{booktabs}` also work.

```tex
\begin{tabular}{@{}lcc@{}}
\toprule
State & Energy & Probability \\
\midrule
$\ket{0}$ & $-\hbar\omega/2$ & $|\alpha|^2$ \\
$\ket{1}$ & $+\hbar\omega/2$ & $|\beta|^2$ \\
\bottomrule
\end{tabular}
```

The app loads amsmath, amssymb, mathtools, fontspec, unicode-math, braket, xcolor and booktabs. The bundled TeX files are listed in [tools/tex-files.lock](tools/tex-files.lock). There is no online package lookup. The renderer is for one-page labels using OpenType fonts, glyphs and rules. External files, arbitrary drawings and full LaTeX documents are outside its scope.

## Fonts and portability

- CMU Serif, CMU Sans Serif, TeX Gyre Heros and TeX Gyre Termes ship in the EXE. CMU Serif uses Latin Modern Math throughout each formula for traditional LaTeX typography. Automatic pairing uses Fira Math for familiar sans-serif families and TeX Gyre Termes Math for Times-style families. Advanced shows the pairing and allows a different math font.
- Arial, Helvetica, Myriad and other installed families depend on the machine. Regular individual OpenType and TrueType faces in the Windows font folders work best. Private application fonts, some collections, synthetic styles and variable fonts may be unavailable. A missing font or glyph can block rendering. The finished paths have no font dependency.
- This app uses the .NET Framework WPF components included with modern x64 Windows. The bundled XeTeX engine works offline without installed TeX. A private session directory beside the EXE holds its extracted files while running. Normal exit removes that directory.
- XeTeX keeps the current fonts and preamble loaded between edits. Launching the app or changing fonts or the preamble can take longer than editing a label. Previously rendered labels and changes to size, units, ink or DPI can reuse existing geometry. If input is incomplete the last successful preview may remain dimmed. Only the current, valid revision can be copied or saved.
- `LatexExporter.settings.xml` beside the EXE holds the current label, preamble, settings, presets and up to 30 recently copied or saved labels. It also caches the most recent small layout using bundled fonts. Installed fonts render again on launch. This optional file can travel with the app. A fresh copy of just the EXE starts with defaults.
- **Source and preamble are embedded in SVG output**, including on the clipboard. Review them before sharing a figure. Only render trusted LaTeX. The private XeTeX process disables shell escape and restricts file access. It does not provide a security sandbox.

## Build and test

Use Windows PowerShell from the repository root. The first build uses Python 3.9+, Windows curl and an internet connection to obtain checksum-pinned resources. It precompiles the common LaTeX packages using the same engine bundled in the EXE. All build inputs and outputs stay local to the project. Subsequent builds can reuse `build\labels.zip`. No Node, Visual Studio or separate .NET SDK is required.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build.ps1 -Test
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\smoke.ps1
python -B tools\check_size.py
```

The test suite creates example SVGs and offscreen UI screenshots in `build`. The smoke test starts a copy of the release in an empty subfolder with a system-only search path. The size comparison needs Inkscape. Run the desktop integration test only when you are ready to replace the Windows clipboard with the voltage example. It uses an isolated Inkscape profile and saves a test figure under `build`.

```powershell
python -B tools\check_paste.py --replace-clipboard
```

## Sharing

Keep your settings file and any `.latex-session-*` folders private. A session folder can contain your LaTeX preamble and intermediate output. When sharing an SVG, remember that the original LaTeX and preamble remain readable in the file.

The source tree includes build scripts and checksums. The build downloads and bundles third-party components. See [NOTICE.md](NOTICE.md) for details and check their redistribution terms before publishing a compiled copy.

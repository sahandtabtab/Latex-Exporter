# LaTeX Exporter

## Setup

**Windows 10 or 11 (x64)** · [Python 3.9+](https://www.python.org/downloads/windows/) on PATH as `python` · Internet for the first build

1. On GitHub, choose **Code → Download ZIP** and extract the ZIP.
2. Double-click **Build.cmd** and wait for the build to finish.
3. Open `dist\LatexExporter.exe` in a writable folder.

The build uses Windows’ built-in PowerShell, curl and .NET Framework. The EXE runs offline on its own, without Python or a LaTeX installation.

## Make an SVG label

1. Type mixed text and math, for example `Fidelity $\Phi = \lvert\operatorname{Tr}[U^\dagger V]\rvert^2/4$`.
2. Choose the font, size and color. Preview zoom leaves the output size unchanged.
3. Click **Copy to SVG** and paste into Inkscape with **Ctrl+V**. The label appears as grouped vector paths.

For a transparent image, select **PNG**, set the DPI and click **Copy PNG**.

**Enter** adds a line. **Ctrl+Enter** applies edits in the LaTeX box. **Ctrl+Shift+Enter** copies. **Ctrl+S** saves a file.

**SVGs include your LaTeX and custom preamble.** Review them before sharing. The app saves settings and history beside the EXE.

[MIT license](LICENSE) · [Third-party notices](NOTICE.md)

## Credits

Coding and documentation assistance by GPT-6.3 Astra.

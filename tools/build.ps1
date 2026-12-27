param([switch]$Test, [switch]$Resources)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
foreach ($folder in '.work','build','dist') {
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
}
$env:TEMP = "$PWD\.work"
$env:TMP = $env:TEMP
$env:PYTHONDONTWRITEBYTECODE = '1'
$payload = Get-Item -LiteralPath build\labels.zip -ErrorAction SilentlyContinue
$inputs = Get-Item -LiteralPath tools\resources.py,tools\label-format.tex,tools\tex-files.lock,tools\texmf.cnf
if ($Resources -or !$payload -or ($inputs | Where-Object { $_.LastWriteTimeUtc -gt $payload.LastWriteTimeUtc })) {
    python -B tools\resources.py
    if ($LASTEXITCODE) { throw 'Resource build failed.' }
}
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object { "/reference:$framework\WPF\$_.dll" }
$refs += 'System','System.Core','System.Xaml','System.Xml','System.Xml.Linq','System.IO.Compression','System.IO.Compression.FileSystem','System.Windows.Forms','System.Drawing' |
    ForEach-Object { "/reference:$_.dll" }
$options = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/resource:build\labels.zip,payload','/resource:src\LabelSpacing.tex,LabelSpacing.tex')
$options += '/resource:src\Worker.tex,Worker.tex'
if (Test-Path src\Main.xaml) { $options += '/resource:src\Main.xaml,Main.xaml' }
if (Test-Path NOTICE.md) {
    $notices = @(Get-Content -LiteralPath LICENSE,NOTICE.md -Raw -Encoding UTF8)
    foreach ($license in (Get-ChildItem -LiteralPath licenses -File -Filter '*.txt' | Sort-Object Name)) {
        $notices += $license.BaseName
        $notices += Get-Content -LiteralPath $license.FullName -Raw -Encoding UTF8
    }
    [System.IO.File]::WriteAllText("$PWD\build\NOTICE.txt", ($notices -join "`n`n"))
    $options += '/resource:build\NOTICE.txt,NOTICE.md'
}
if ($Test) {
    $options += '/target:exe','/main:LatexExporter.Tests','/out:build\Tests.exe'
    $files = @('src\*.cs','tests\*.cs')
} else {
    & "$framework\csc.exe" $refs /nologo /platform:x64 /out:build\Icon.exe tools\Icon.cs
    if ($LASTEXITCODE) { throw 'Icon compiler failed.' }
    & .\build\Icon.exe
    if ($LASTEXITCODE) { throw 'Icon rendering failed.' }
    $options += '/target:winexe','/main:LatexExporter.Program','/win32icon:build\app.ico','/out:dist\LatexExporter.exe'
    $files = @('src\*.cs')
}
& "$framework\csc.exe" $refs $options $files
if ($LASTEXITCODE) { throw 'Compilation failed.' }
if ($Test) {
    & .\build\Tests.exe
    if ($LASTEXITCODE) { throw 'Tests failed.' }
} else {
    Get-Item dist\LatexExporter.exe | Select-Object FullName, Length
}

# Launch only the release EXE in a fresh portable directory.
# The optional switch replaces the system clipboard with a sample PNG.
param([switch]$ReplaceClipboardWithPng)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$folder = Join-Path "$PWD\.work" ("smoke-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder | Out-Null
Copy-Item -LiteralPath "$PWD\dist\LatexExporter.exe" -Destination $folder
$env:Path = "$env:WINDIR\System32;$env:WINDIR"
$env:TEMP = "$PWD\.work"
$env:TMP = $env:TEMP
$timer = [Diagnostics.Stopwatch]::StartNew()
$app = Start-Process -FilePath "$folder\LatexExporter.exe" -WorkingDirectory $folder -PassThru -WindowStyle Hidden
function Find-EditorElement([string]$Id) {
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    return $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}
function Invoke-EditorButton([string]$Id) {
    (Find-EditorElement $Id).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 150
}
function Test-PngMode {
    Invoke-EditorButton 'PngMode'
    $dpi = (Find-EditorElement 'DpiBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $dpi.SetValue('600')
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 100
        $dimensions = (Find-EditorElement 'PngSize').Current.Name
        if ($dimensions -match '^1037 . 104 px$') { break }
    }
    if ($dimensions -notmatch '^1037 . 104 px$') { throw "Unexpected pixel dimensions $dimensions" }
    if ($ReplaceClipboardWithPng) {
        Invoke-EditorButton 'Copy'
        for ($i = 0; $i -lt 50; $i++) {
            if ((Find-EditorElement 'Status').Current.Name -eq 'PNG copied') { break }
            Start-Sleep -Milliseconds 100
        }
        if ($i -ge 50) { throw 'The app did not confirm a PNG copy.' }
        Add-Type -AssemblyName PresentationCore
        foreach ($format in 'PNG', 'image/png') {
            $data = [System.Windows.Clipboard]::GetData($format)
            if (!$data) { throw "No $format stream was published." }
            $frame = [System.Windows.Media.Imaging.BitmapFrame]::Create($data)
            if ($frame.PixelWidth -ne 1037 -or $frame.PixelHeight -ne 104 -or [math]::Abs($frame.DpiX - 600) -gt 0.1) {
                throw "Invalid image pasted from $format"
            }
        }
        $fallback = [System.Windows.Clipboard]::GetImage()
        if (!$fallback -or $fallback.PixelWidth -ne 1037 -or $fallback.PixelHeight -ne 104) { throw 'Windows bitmap paste failed.' }
        Write-Output 'Windows paste of PNG, image/png and bitmap verified.'
    }
    Invoke-EditorButton 'SvgMode'
}
function Wait-EditorReady {
    $limit = $timer.Elapsed.TotalSeconds + 45
    do {
        Start-Sleep -Milliseconds 200
        $status = Find-EditorElement 'Status'
        if ($null -ne $status -and $status.Current.Name -eq 'Ready') {
            Write-Output ("Ready at {0:N2} s" -f $timer.Elapsed.TotalSeconds)
            return
        }
    } while ($timer.Elapsed.TotalSeconds -lt $limit -and !$app.HasExited)
    throw ("Editor not ready. Status was " + $status.Current.Name)
}
function Measure-EditorChange([string]$Text) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $value.SetValue($Text)
    do {
        $state = $status.Current.Name
        if ($state -eq 'Ready') {
            Write-Output ("Edit through UI Automation to Ready in {0} ms" -f $watch.ElapsedMilliseconds)
            return
        }
        Start-Sleep -Milliseconds 8
    } while ($watch.ElapsedMilliseconds -lt 15000 -and !$app.HasExited)
    throw "No new preview. Editor shows $state"
}
function Wait-EditorWindow {
    $query = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $app.Id)
    do {
        Start-Sleep -Milliseconds 200
        $editor = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [System.Windows.Automation.TreeScope]::Children, $query)
    } while ($null -eq $editor -and $timer.Elapsed.TotalSeconds -lt 25 -and !$app.HasExited)
    if ($null -eq $editor) { throw 'No release window was found.' }
    return $editor
}
function Close-TestEditor {
    $close = Find-EditorElement 'Close'
    $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if (!$app.WaitForExit(10000)) { throw 'Editor did not exit normally.' }
    if ($app.ExitCode -ne 0) { throw 'Editor reported an error.' }
}
try {
    $main = Wait-EditorWindow
    Write-Output ("Opened {0} in {1:N2} s" -f $main.Current.Name, $timer.Elapsed.TotalSeconds)
    Wait-EditorReady
    Test-PngMode
    $source = Find-EditorElement 'Source'
    $status = Find-EditorElement 'Status'
    $value = $source.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $mixed = @'
Voltage $V_\eta = 2x^3 + \cos x$ between leads
$$x^2 = \int dx$$

\begin{align}
x^3 &= 1\\
1 &= x
\end{align}
'@
    foreach ($i in 1..5) {
        Measure-EditorChange $mixed.Replace('x^3 &= 1', ('x^3 &= ' + $i))
    }
    $value.SetValue('An incomplete equation $x_{')
    $value.SetValue('A newer revision $V_3$')
    Measure-EditorChange ("Energy" + [Environment]::NewLine + '$\mathcal{H}\ket{\psi}=E\ket{\psi}$')
    Close-TestEditor
    $files = @(Get-ChildItem -LiteralPath $folder -Force)
    $files | Select-Object Name,Length
    if ($files.Count -ne 2 -or !(Test-Path -LiteralPath "$folder\LatexExporter.settings.xml")) {
        throw 'Unexpected files in portable directory.'
    }
    if (!(Select-String -LiteralPath "$folder\LatexExporter.settings.xml" -Pattern 'Energy' -Quiet)) {
        throw 'The release did not save the edited label.'
    }
    $timer.Restart()
    $app = Start-Process -FilePath "$folder\LatexExporter.exe" -WorkingDirectory $folder -PassThru -WindowStyle Hidden
    $main = Wait-EditorWindow
    Write-Output 'Reopened with saved label'
    Wait-EditorReady
    if (Get-ChildItem -LiteralPath $folder -Filter 'worker.xdv' -Recurse -Force | Where-Object Length -gt 0) {
        throw 'Did not reuse bundled font layout.'
    }
    Close-TestEditor
    Write-Output 'Portable smoke test passed.'
} finally {
    if (!$app.HasExited) {
        $app.CloseMainWindow() | Out-Null
        if (!$app.WaitForExit(5000)) { $app.Kill() }
    }
}

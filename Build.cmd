@echo off
setlocal
echo Building LaTeX Exporter for Windows x64...
echo The first build downloads and verifies the required TeX files and fonts.
python -B -c "import sys; sys.exit(sys.version_info < (3, 9))" >nul 2>&1
if errorlevel 1 goto python_required
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\build.ps1"
if errorlevel 1 goto build_failed
echo.
echo Done. Open "dist\LatexExporter.exe" to start the app.
pause
exit /b 0

:python_required
echo Install Python 3.9 or newer from https://www.python.org/downloads/windows/
echo Enable the Python command on PATH, then run Build.cmd again.
pause
exit /b 1

:build_failed
echo Build failed. See the error above.
pause
exit /b 1

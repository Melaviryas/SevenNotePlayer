@echo off
setlocal
cd /d "%~dp0"
set "SEVENNOTE_CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%SEVENNOTE_CSC%" set "SEVENNOTE_CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%SEVENNOTE_CSC%" (
  echo C# compiler not found. Install .NET Framework 4.8 developer tools.
  pause
  exit /b 1
)
"%SEVENNOTE_CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /out:SevenNotePlayer.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.dll src\*.cs
if errorlevel 1 (
  echo Build failed.
  pause
  exit /b 1
)
echo Build complete: SevenNotePlayer.exe
pause

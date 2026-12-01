@echo off
rem Builds GlumberLordSoundCombine.exe with the C# compiler that ships with Windows.
rem No Visual Studio, no .NET SDK, no NuGet. Just floppa.
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist dist mkdir dist
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /unsafe ^
  /out:dist\GlumberLordSoundCombine.exe ^
  /win32icon:art\floppa.ico ^
  /resource:art\floppa.jpg,floppa.jpg ^
  /resource:art\floppa-face.png,floppa-face.png ^
  /resource:art\glumbus.png,glumbus.png ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  src\*.cs
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
echo Built dist\GlumberLordSoundCombine.exe

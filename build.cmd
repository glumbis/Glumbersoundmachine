@echo off
rem Builds GlumberLordSoundCombine.exe with the C# compiler that ships with Windows.
rem No Visual Studio, no .NET SDK, no NuGet. Just floppa.
rem (native\rnnoise.dll is prebuilt; rebuild it with native\build-rnnoise.cmd if you want.)
setlocal
cd /d "%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist dist mkdir dist
"%FW%\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /unsafe /codepage:65001 ^
  /out:dist\GlumberLordSoundCombine.exe ^
  /win32icon:art\floppa.ico ^
  /lib:"%FW%\WPF" ^
  /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Drawing.dll ^
  /resource:art\floppa.jpg,floppa.jpg ^
  /resource:art\floppa-face.png,floppa-face.png ^
  /resource:art\glumbus.png,glumbus.png ^
  /resource:src\ui\Theme.xaml,Theme.xaml ^
  /resource:src\ui\MainWindow.xaml,MainWindow.xaml ^
  /resource:native\rnnoise.dll,rnnoise.dll ^
  /resource:native\THIRD-PARTY-LICENSES.txt,THIRD-PARTY-LICENSES.txt ^
  src\*.cs src\ui\*.cs
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
echo Built dist\GlumberLordSoundCombine.exe

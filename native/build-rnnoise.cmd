@echo off
rem Builds native\rnnoise.dll (x64) from the official Xiph RNNoise sources with MSVC.
rem Usage: build-rnnoise.cmd <path-to-rnnoise-checkout-with-model-extracted>
rem   git clone https://github.com/xiph/rnnoise ^&^& cd rnnoise ^&^& sh download_model.sh
setlocal
if "%~1"=="" (echo usage: %~nx0 ^<rnnoise source dir^> & exit /b 1)
set "SRC=%~f1\src"
set "OUT=%~dp0"
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
set "VS="
for /f "usebackq delims=" %%i in (`call "%VSWHERE%" -latest -products * -property installationPath`) do set "VS=%%i"
if not defined VS (echo Visual Studio with C++ tools not found & exit /b 1)
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set "TMPB=%TEMP%\rnnoise-build-%RANDOM%"
mkdir "%TMPB%" && type nul > "%TMPB%\config.h"
cl /nologo /O2 /fp:fast /MT /LD "/DRNNOISE_EXPORT=__declspec(dllexport)" /D_USE_MATH_DEFINES ^
   /I"%TMPB%" /I"%~f1\include" /I"%SRC%" ^
   "%SRC%\denoise.c" "%SRC%\rnn.c" "%SRC%\pitch.c" "%SRC%\kiss_fft.c" "%SRC%\celt_lpc.c" "%SRC%\nnet.c" ^
   "%SRC%\nnet_default.c" "%SRC%\parse_lpcnet_weights.c" "%SRC%\rnnoise_data.c" "%SRC%\rnnoise_tables.c" ^
   /Fo"%TMPB%\\" /Fe"%OUT%rnnoise.dll" /link /NOIMPLIB /NOEXP || exit /b 1
rmdir /s /q "%TMPB%"
echo Built %OUT%rnnoise.dll

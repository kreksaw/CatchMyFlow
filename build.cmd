@echo off
setlocal
cd /d "%~dp0"
if not exist build mkdir build
if not exist bin mkdir bin
if /I "%1"=="ui" goto ui
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%i"
if not defined VSROOT set "VSROOT=%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools"
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
rc /nologo /fobuild\FlowCapture.res src\FlowCapture.rc || exit /b 1
cl /nologo /std:c++20 /utf-8 /EHsc /O2 /MT /LD /DUNICODE /D_UNICODE /Fobuild\Capture.obj src\Capture.cpp /link build\FlowCapture.res /out:bin\FlowCapture.dll /implib:build\Capture.lib windowsapp.lib ole32.lib user32.lib d3d11.lib mmdevapi.lib shell32.lib uuid.lib gdi32.lib avrt.lib dwmapi.lib || exit /b 1
if /I "%1"=="native" exit /b 0
:ui
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
"%fx%\csc.exe" /nologo /out:build\BuildIcon.exe /r:"%fx%\WPF\PresentationCore.dll" /r:"%fx%\WPF\WindowsBase.dll" /r:System.Xaml.dll src\BuildIcon.cs || exit /b 1
build\BuildIcon.exe || exit /b 1
"%fx%\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /out:bin\CatchMyFlow.exe /win32icon:build\Flow.ico /win32manifest:src\app.manifest /resource:src\Main.xaml,Main.xaml /resource:LICENSE,LICENSE /r:"%fx%\WPF\PresentationFramework.dll" /r:"%fx%\WPF\PresentationCore.dll" /r:"%fx%\WPF\WindowsBase.dll" /r:System.Xaml.dll src\AssemblyInfo.cs src\LivePreview.cs src\App.cs src\Recorder.cs || exit /b 1
copy /Y LICENSE bin\LICENSE >nul || exit /b 1
exit /b %errorlevel%




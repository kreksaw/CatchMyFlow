@echo off
setlocal
cd /d "%~dp0.."
if not exist build mkdir build
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "ff=%ProgramFiles(x86)%\ffmpeg\bin"
copy /Y bin\FlowCapture.dll build\ >nul || exit /b 1
"%fx%\csc.exe" /nologo /codepage:65001 /platform:x64 /win32manifest:src\app.manifest /out:build\Smoke.exe src\Recorder.cs tests\Smoke.cs || exit /b 1
"%fx%\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ /out:build\Interface.exe /win32manifest:src\app.manifest /resource:src\Main.xaml,Main.xaml /resource:LICENSE,LICENSE /r:"%fx%\WPF\PresentationFramework.dll" /r:"%fx%\WPF\PresentationCore.dll" /r:"%fx%\WPF\WindowsBase.dll" /r:System.Xaml.dll src\AssemblyInfo.cs src\LivePreview.cs src\App.cs src\Recorder.cs tests\Interface.cs /main:InterfaceTest || exit /b 1
build\Interface.exe || exit /b 1
if /I "%1"=="ui" exit /b 0
set "run=%RANDOM%-%RANDOM%"
build\Smoke.exe build\video-%run%.mkv 1920x1080 8 || exit /b 1
"%ff%\ffprobe.exe" -v error -show_entries stream=codec_name,width,height,sample_rate,channels:format=duration build\video-%run%.mkv || exit /b 1
build\Smoke.exe build\silent-%run%.mkv 640x360 4 silent || exit /b 1
"%fx%\csc.exe" /nologo /codepage:65001 /platform:x64 /win32manifest:src\app.manifest /out:build\Cadence.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll src\Recorder.cs tests\Cadence.cs || exit /b 1
build\Cadence.exe 30 build\cadence30-%run%.mkv || exit /b 1
build\Cadence.exe 60 build\cadence60-%run%.mkv || exit /b 1

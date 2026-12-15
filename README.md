# CatchMyFlow™

**Record a single window and its audio on Windows 11.** Pause during a loading screen, resume when the game starts and save the whole session as one MKV. Your microphone stays out of the recording.

**v1.0.0** · Windows 11 x64 · [MIT License](LICENSE) · By [kreksaw](https://github.com/kreksaw)

![CatchMyFlow recording a test window with an audio meter, frame rate selector and pause and stop controls](docs/recording.png)

## Get started

1. **Get the app.** If you have the portable ZIP, extract it and keep `CatchMyFlow.exe`, `FlowCapture.dll` and `LICENSE` together. If you downloaded the source from GitHub, [build it first](#build-from-source).
2. **Install [FFmpeg](https://ffmpeg.org/download.html).** Choose a Windows build with AAC and `libx264` support. Place `ffmpeg.exe` next to `CatchMyFlow.exe` or add its folder to your `PATH`. FFmpeg is a separate download.
3. **Choose a window.** Open the game or app, launch `CatchMyFlow.exe` and select the window to record. Use the circular arrow to refresh the list.
4. **Choose where to save.** Click **Browse…** or keep the default `CatchMyFlow` folder under Videos. Click the folder path to open it in File Explorer.
5. **Choose a frame rate.** Leave **Auto** on if you are unsure. For a game running at 60 fps, select **60** before recording.
6. Click **RECORD**. The timer shows recorded time and the meter shows the app’s audio level. Click **PAUSE** and **RESUME** as often as you like.
7. Click **STOP**, even while paused. Choose **Show file** to locate the finished MKV.

When **Ctrl + Alt + P** appears, you can pause and resume from inside the game. CatchMyFlow reserves the shortcut only while recording and only if it is available.

## What gets recorded

| Setting | Behaviour |
| --- | --- |
| Video | H.264 at the initial size of the window’s client area, excluding the Windows frame and title bar. Odd dimensions are padded by one pixel. |
| Audio | Stereo AAC at 48 kHz and 192 kb/s from the selected process and its children. Browser tabs may share audio processes. Mute other tabs if needed. |
| Frame rate | **Auto** samples about one second of motion before recording. It chooses a fixed rate and defaults to 60 fps if uncertain. **30**, **60** and **120** skip sampling. |
| Encoding | CatchMyFlow checks for NVIDIA NVENC on eligible windows and uses FFmpeg’s CPU encoder, `libx264`, when hardware encoding is unavailable. |
| Storage | Recording runs locally without a network connection. The app remembers your output folder in `%LOCALAPPDATA%\CatchMyFlow\folder.txt`. |

### Recording tips

- **Keep the source window open and restored.** You can minimise CatchMyFlow itself. Closing or minimising the source ends the recording and saves the file. Closing CatchMyFlow also finalises the recording.
- **For games, try borderless windowed mode.** Keep the window size stable. The captured size can differ from the game’s internal rendering resolution.
- **If a menu runs at 30 fps**, Auto may choose 30 fps for the entire session. Pick a fixed rate before you start. Recording at 120 fps requires both a fast source and enough encoding capacity.
- **The distinct frame count** estimates how many frames changed in the previous second by sampling pixels. It can reach zero on a still image. The output frame rate stays constant by repeating frames when necessary.
- **If the picture freezes or stays black**, check whether the app allows capture. Windows may show a capture border. When Windows Graphics Capture is unavailable, the `PrintWindow` fallback can struggle with games. Protected video may appear black.
- **If the encoder falls behind**, try a smaller window or a lower frame rate.

CatchMyFlow also looks for `ffmpeg.exe` in `ffmpeg\bin` under the application folder, Program Files (x86) and Program Files, before searching `PATH`.

## Build from source

Use Windows 11 x64 with Visual Studio Build Tools (MSVC x64 and C++20), the Windows SDK 10.0.26100 with C++/WinRT and .NET Framework 4.8. From the project root, run the following in Command Prompt.

```bat
build.cmd
bin\CatchMyFlow.exe
```

The build copies the licence into `bin` and embeds it in the executable. Click **MIT License** in the app to read it offline.

### Run the tests

Close the app and run `tests\run.cmd` from the project root after building. The tests use an interactive Windows desktop and expect `ffmpeg.exe`, `ffplay.exe` and `ffprobe.exe` in `%ProgramFiles(x86)%\ffmpeg\bin`.

The suite records a synthetic window with a quiet test tone, checks pause and resume, inspects the audio and video streams, tests a silent source and checks automatic frame rate selection at 30 and 60 fps. Test clips and screenshots stay in `build`.

## Licence and trademarks

Copyright © 2026 kreksaw. CatchMyFlow is open-source software under the [MIT License](LICENSE).

You may use, modify, distribute and sell the software, including as part of a closed-source product. Keep the copyright and permission notices in all copies or substantial portions of the software. The software comes without warranty.

CatchMyFlow™ is a trademark of kreksaw. The MIT License covers the software and documentation. It does not grant trademark rights or imply endorsement of third-party builds. Other trademarks belong to their respective owners.

[FFmpeg](https://ffmpeg.org/legal.html) runs as a separate process and is distributed separately under its own licence. Check the terms of your specific FFmpeg build before redistributing it.

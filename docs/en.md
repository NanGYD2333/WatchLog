# WatchLog for Windows

[Download WatchLog for Windows x64](https://github.com/NanGYD2333/WatchLog/releases/latest/download/WatchLog-win-x64.zip) · [简体中文](../README.md) · [繁體中文](zh-TW.md)

Track Overwatch matches, review hero and map statistics, and capture full matches or highlights. WatchLog reads six stats when your scoreboard appears.

1. Extract the entire ZIP into a writable folder. Keep lib and web24 next to WatchLog29.exe.
2. Launch WatchLog29.exe. Select English at the top right. The app remembers your choice.
3. Check recording preferences, audio and the destination folder. Use Tab in game to display your scoreboard.

Requires Windows 10 or 11 x64, .NET Framework 4.8, Microsoft Edge WebView2 Runtime and the Windows OCR language pack matching your game. Windows 11 is recommended for recording.

The interface language is independent of OCR. Recognition was tested primarily on Simplified Chinese game screens. Some messages, names and saved data may remain in the original language. Brief, obstructed or spectator views may not yield personal stats.

Stats and recordings stay on your PC. Check player details and audio before sharing. This independent project is not affiliated with Blizzard Entertainment.

To build from source on Windows, run `./build29.ps1` with PowerShell 7. Copy lib/engine.exe from the release ZIP for recording and trimming. See lib/engine-README.txt for FFmpeg build and source information.

Version 2.9.2 adds detection for the six-player English scoreboard and an English victory banner. [Test setup and limitations (Chinese)](2.9.2.md)

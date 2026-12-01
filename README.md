<p align="center">
  <img src="art/glumbus.png" height="150" alt="glumbus">
  &nbsp;&nbsp;
  <img src="art/floppa.jpg" height="150" alt="floppa">
</p>

<h1 align="center">GlumberLordSoundCombine</h1>

<p align="center"><b>Your mic + guitar + Spotify = one mic for Discord.</b><br>
Talk, play <i>and</i> blast music at the same time. Brown. Free. Floppa-approved.</p>

<p align="center">
  <a href="https://github.com/glumbis/Glumbersoundmachine/releases/latest/download/GlumberLordSoundCombine.exe"><b>⬇ Download for Windows</b></a>
  &nbsp;·&nbsp;
  <a href="https://glumbis.github.io/Glumbersoundmachine/">Website</a>
</p>

<p align="center"><img src="docs/screenshot.png" width="560" alt="GlumberLordSoundCombine window"></p>

## How it works

```
 your mic ──────────────┐
 guitar / sound card ───┼──► GlumberLordSoundCombine ──► CABLE Input ══► CABLE Output ──► Discord mic
 Spotify (just Spotify) ┘        (mixes, volume each)     (VB-CABLE virtual cable)
```

- **Your voice + instruments**: any recording device, like mics, a sound card's line-in or an audio interface with a guitar.
- **Apps**: captures only one app's sound (Spotify, a browser, a game). You keep hearing it in your headset as normal, and Discord voices are never mixed in, so there's no echo. Needs Windows 11.
- **Advanced**: captures everything a whole speaker or headset plays (WASAPI loopback).
- Each source has an on/off switch, a 0–200 % volume slider and a level meter. Switches work while it's running.
- The output is set to the VB-CABLE fake mic automatically. The app remembers your setup and can auto-start it.

Windows only lets signed kernel drivers create new audio devices, so the "fake mic" itself is the free
[VB-CABLE](https://vb-audio.com/Cable/) driver. GlumberLordSoundCombine does the combining.

## Setup

1. Install [VB-CABLE](https://vb-audio.com/Cable/) once (run as admin, reboot).
2. Run `GlumberLordSoundCombine.exe`. If SmartScreen says "Windows protected your PC", click **More info → Run anyway** (the exe isn't code-signed).
3. Switch on your mic, guitar input and Spotify. Apps show up once they've played something.
4. Press **START**.
5. Discord → Settings → Voice & Video → **Input Device** → `CABLE Output (VB-Audio Virtual Cable)`. Turn off noise suppression, echo cancellation and automatic gain control so Discord doesn't eat the music and guitar.

## Build it yourself

No Visual Studio or .NET SDK needed. It uses the C# compiler that ships with Windows:

```
build.cmd
```

Output: `dist\GlumberLordSoundCombine.exe`. The source is in [`src/`](src):

| File | What |
| --- | --- |
| `Wasapi.cs` | Windows audio (WASAPI) interop: devices, capture, render |
| `AppCapture.cs` | Per-app capture (process loopback) and the list of apps making sound |
| `Mixer.cs` | Capture, resample, mix, send to the output |
| `MainForm.cs` | The brown UI |

Settings are saved to `%APPDATA%\GlumberLordSoundCombine\settings.txt`. The app never touches the network.

<p align="center"><img src="art/floppa-face.png" width="64" alt=""> <img src="art/glumbus.png" width="52" alt=""></p>

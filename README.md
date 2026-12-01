<p align="center">
  <img src="art/glumbus.png" height="150" alt="glumbus">
  &nbsp;&nbsp;
  <img src="art/floppa.jpg" height="150" alt="floppa">
</p>

<h1 align="center">GlumberLordSoundCombine</h1>

<p align="center"><b>Your mic + your PC sound = one input device.</b><br>
Talk <i>and</i> play music to Discord at the same time. Brown. Free. Floppa-approved.</p>

<p align="center">
  <a href="https://github.com/glumbis/Glumbersoundmachine/releases/latest/download/GlumberLordSoundCombine.exe"><b>⬇ Download for Windows</b></a>
  &nbsp;·&nbsp;
  <a href="https://glumbis.github.io/Glumbersoundmachine/">Website</a>
</p>

<p align="center"><img src="docs/screenshot.png" width="560" alt="GlumberLordSoundCombine window"></p>

## How it works

```
 your mic ─────────┐
                   ├──► GlumberLordSoundCombine ──► CABLE Input ══► CABLE Output ──► Discord mic
 PC sound (music) ─┘        (mixes, volume each)     (VB-CABLE virtual cable)
```

- Tick any number of **microphones** and **"PC sound"** devices (PC sound = exactly what that speaker/headset plays, captured with WASAPI loopback).
- Each source has its own volume slider (0–200 %) and level meter, plus a master volume.
- The mix is played into a virtual audio cable. Discord (or OBS, Zoom, games…) picks the cable's other end as its microphone.

Windows only lets signed kernel drivers create brand-new audio devices, so the "fake mic" itself is the free
[VB-CABLE](https://vb-audio.com/Cable/) driver. GlumberLordSoundCombine does the combining.

## Setup

1. Install [VB-CABLE](https://vb-audio.com/Cable/) once (run as admin, reboot).
2. Run `GlumberLordSoundCombine.exe`. If SmartScreen says "Windows protected your PC", click **More info → Run anyway** (the exe isn't code-signed).
3. Tick your mic and the PC-sound device your music plays on.
4. Under **Send the combined sound to**, pick `CABLE Input` and press **START COMBINING**.
5. Discord → Settings → Voice & Video → **Input Device** → `CABLE Output (VB-Audio Virtual Cable)`. Turn off Discord's noise suppression so it doesn't eat the music.

**Friends hear themselves echo?** "PC sound" captures everything on that device, including Discord voices. Set Discord's *Output Device* to a different device than the one you capture (e.g. music on speakers, Discord on headset), or route your music app to its own output in Windows' volume mixer.

## Build it yourself

No Visual Studio or .NET SDK needed — it uses the C# compiler that ships with Windows:

```
build.cmd
```

Output: `dist\GlumberLordSoundCombine.exe`. The source is in [`src/`](src): `Wasapi.cs` (Windows audio interop), `Mixer.cs` (capture, resample, mix, output) and `MainForm.cs` (the brown UI). Settings are saved to `%APPDATA%\GlumberLordSoundCombine\settings.txt`. The app never touches the network.

<p align="center"><img src="art/floppa-face.png" width="64" alt=""> <img src="art/glumbus.png" width="52" alt=""></p>

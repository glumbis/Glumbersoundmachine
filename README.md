<p align="center">
  <img src="art/glumbus.png" height="150" alt="glumbus">
  &nbsp;&nbsp;
  <img src="art/floppa.jpg" height="150" alt="floppa">
</p>

<h1 align="center">GlumberLordSoundCombine</h1>

<p align="center"><b>Your mic + guitar + Spotify = one mic for Discord.</b><br>
Talk, play <i>and</i> blast music at the same time, with AI noise cancellation on your voice. Brown. Free. Floppa-approved.</p>

<p align="center">
  <a href="https://github.com/glumbis/Glumbersoundmachine/releases/latest/download/GlumberLordSoundCombine.exe"><b>⬇ Download for Windows</b></a>
  &nbsp;·&nbsp;
  <a href="https://glumbis.github.io/Glumbersoundmachine/">Website</a>
</p>

<p align="center"><img src="docs/screenshot.png" width="420" alt="GlumberLordSoundCombine window"></p>

## How it works

```
 your mic ──(AI noise cancel)──┐
 guitar / sound card ──────────┼──► GlumberLordSoundCombine ──► CABLE Input ══► CABLE Output ──► Discord mic
 Spotify (just Spotify) ───────┘        (mixes, volume each)     (VB-CABLE virtual cable)
```

- **Tap the floppa** to go live. It glows and pulses with your sound.
- **Voice & instruments**: any recording device, like mics, a sound card's line-in or an audio interface with a guitar. Mics get a **noise cancellation** switch, powered by [RNNoise](https://github.com/xiph/rnnoise). A guitar on only one side of a stereo interface is centered automatically.
- **Apps**: only one app's sound (Spotify, a browser, a game). You keep hearing it, and Discord voices never get mixed in, so there's no echo. Apps pop up on their own once they play, or tap **+ Add app** to pick any open app, even if it's silent. Turned-on apps connect automatically when they start. Needs Windows 11.
- **Advanced**: everything a whole speaker or headset plays.
- **EARRAPE button** (or **Ctrl+Shift+E**, even mid-game): a huge bass boost and way too much gain on everything Discord hears. Floppa shakes and glows red. It always starts off.
- Every switch, slider and noise toggle works live. The output is set to the VB-CABLE fake mic automatically, and the app remembers everything and can go live on launch.

Windows only lets signed kernel drivers create new audio devices, so the "fake mic" itself is the free
[VB-CABLE](https://vb-audio.com/Cable/) driver. GlumberLordSoundCombine does the combining.

## Setup

1. Install [VB-CABLE](https://vb-audio.com/Cable/) once (run as admin, reboot).
2. Run `GlumberLordSoundCombine.exe`. If SmartScreen says "Windows protected your PC", click **More info → Run anyway** (the exe isn't code-signed).
3. Switch on your mic, guitar input and Spotify, then tap the floppa.
4. Discord → Settings → Voice & Video → **Input Device** → `CABLE Output (VB-Audio Virtual Cable)`. Turn off Discord's own noise suppression, echo cancellation and automatic gain control.

**Spotify keeps pausing?** That's Discord: when Spotify is linked to your Discord account, Discord pauses it after 30 seconds of "talking", and music counts. Discord → Settings → **Connections** → Spotify → **X** to disconnect.

## Build it yourself

No Visual Studio or .NET SDK needed for the app. It uses the C# compiler and WPF that ship with Windows:

```
build.cmd
```

Output: `dist\GlumberLordSoundCombine.exe` (64-bit). `native\rnnoise.dll` is prebuilt from the official Xiph sources and model. Rebuild it with `native\build-rnnoise.cmd <rnnoise checkout>` (needs MSVC).

| File | What |
| --- | --- |
| `src/Wasapi.cs` | Windows audio (WASAPI) interop: devices, capture, render |
| `src/AppCapture.cs` | Per-app capture (process loopback), apps making sound, app icons |
| `src/Rnnoise.cs` | Loads the embedded RNNoise model and streams audio through it |
| `src/Mixer.cs` | Capture, resample, noise-cancel, mix, send to the output |
| `src/ui/` | The WPF UI: `Theme.xaml` (styles + animations), `MainWindow.xaml` (layout), `MainWindow.cs` (logic) |

Settings are saved to `%APPDATA%\GlumberLordSoundCombine\settings.txt`. The app never touches the network.

**Something broke?** The app keeps a diagnostics log at `%LOCALAPPDATA%\GlumberLordSoundCombine\log.txt`. In the app, Settings → Troubleshooting → **Copy debug info** copies it together with your Windows version and audio devices, so it can be sent to whoever is debugging. Window glitches? Turn on **Safe graphics mode** there.

## Licenses

GlumberLordSoundCombine includes [RNNoise](https://github.com/xiph/rnnoise) (BSD 3-Clause, © Xiph.Org Foundation, Mozilla, Amazon, Jean-Marc Valin and others). See [`native/THIRD-PARTY-LICENSES.txt`](native/THIRD-PARTY-LICENSES.txt), also available in the app under Settings → Licenses.

<p align="center"><img src="art/floppa-face.png" width="64" alt=""> <img src="art/glumbus.png" width="52" alt=""></p>

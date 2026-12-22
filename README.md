# SpatialTheater

> **下载即用（Windows x64 懒人包）**：[`SpatialTheater_v33_win64.zip`](https://github.com/jiangxiaobai-xb/SpatialTheater/releases/download/v33/SpatialTheater_v33_win64.zip)（182 MB，解压运行 `SpatialTheater.exe`，内含中文 `使用说明.txt`）  
> 全部版本：[Releases](https://github.com/jiangxiaobai-xb/SpatialTheater/releases)

Windows / VR spatial-audio theater built with Unity 2022.3.

- Decodes multichannel audio (FLAC / MP3 / AAC / AC3 / DTS / MKA / …) with ffmpeg, splits every channel onto its own streamed voice, and renders each voice at its speaker position with Steam Audio HRTF + reflections.
- Bass management (12-detent crossover, LFE playback trim), 12-band full-range EQ, per-channel delay/trim, force-all-channels upmix, 3D room + ocean scenes, video playback, and a NetEase-style lyric page on the big screen.
- Output routing: binaural HRTF (default, any headphones/speakers) or real 5.1 / 7.1 speaker layouts (1:1 channel mapping onto a matching Windows audio endpoint, automatic fallback to binaural when the device is stereo).
- Desktop (mouse-look) and VR modes.

## Run

Download `SpatialTheater_v33_win64.zip`, unzip, run `SpatialTheater.exe`.

Full manual (Chinese): [使用说明.md](使用说明.md)

## Build from source

- Unity **2022.3.22f1c1**
- Large third-party binaries are **not** committed (see `.gitignore`). Fetch them with:
  ```
  powershell -ExecutionPolicy Bypass -File tools\fetch-deps.ps1
  ```
  or provide them yourself:
  - `Assets/StreamingAssets/ffmpeg/ffmpeg.exe` + `ffprobe.exe` — any Windows ffmpeg build (GPL/LGPL). `fetch-deps.ps1` uses gyan.dev *release essentials*.
  - `Assets/Plugins/SteamAudio/` — the official Steam Audio Unity plugin **v4.8.1** (Apache-2.0): <https://github.com/ValveSoftware/steam-audio/releases/download/v4.8.1/steamaudio_unity_4.8.1.zip> (API names/behavior differ in other versions)
- Batch build:

```
Unity.exe -batchmode -quit -projectPath <repo> ^
  -executeMethod SpatialTheater.EditorTools.BuildScript.BuildWindows
```

## Layout

```
Assets/Scripts/        all runtime code (AudioEngine, AudioFilters, SpeakerMixer, TheaterUI, LyricsView, …)
Assets/Editor/         BuildScript
Assets/Resources/      shaders (GlassUI, Firefly, Grass, …)
Assets/StreamingAssets/ffmpeg/  ffmpeg + ffprobe binaries
Assets/Plugins/SteamAudio/      Steam Audio Unity plugin
CHANGELOG.md           release history
使用说明.md             full user manual (Chinese)
```

## Third-party

Steam Audio v4.8.1 (Apache-2.0, Valve) · FFmpeg n8.1.4 GPLv3 build (external binaries) · Unity 2022.3 · online lyric lookup via music.163.com.

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for details.

## License

MIT — see [LICENSE](LICENSE).

The prebuilt release archive bundles FFmpeg (GPLv3) and Steam Audio (Apache-2.0), so the **archive** is distributed under GPLv3 with respect to FFmpeg — see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

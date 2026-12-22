# SpatialTheater

Windows / VR spatial-audio theater built with Unity 2022.3.

- Decodes multichannel audio (FLAC / MP3 / AAC / AC3 / DTS / MKA / …) with ffmpeg, splits every channel onto its own streamed voice, and renders each voice at its speaker position with Steam Audio HRTF + reflections.
- Bass management (12-detent crossover, LFE playback trim), 12-band full-range EQ, per-channel delay/trim, force-all-channels upmix, 3D room + ocean scenes, video playback, and a NetEase-style lyric page on the big screen.
- Desktop (mouse-look) and VR modes.

## Run

Download `SpatialTheater_v31_win64.zip`, unzip, run `SpatialTheater.exe`.

Full manual (Chinese): [使用说明.md](使用说明.md)

## Build from source

- Unity **2022.3.22f1c1**
- Large third-party binaries are **not** committed (see `.gitignore`). Provide them yourself:
  - `Assets/StreamingAssets/ffmpeg/ffmpeg.exe` + `ffprobe.exe` — any Windows ffmpeg build (GPL/LGPL)
  - `Assets/Plugins/SteamAudio/` — the official Steam Audio Unity plugin (Apache-2.0), from Valve's Steam Audio SDK
- Batch build:

```
Unity.exe -batchmode -quit -projectPath <repo> ^
  -executeMethod SpatialTheater.EditorTools.BuildScript.BuildWindows
```

## Layout

```
Assets/Scripts/        all runtime code (AudioEngine, AudioFilters, TheaterUI, LyricsView, …)
Assets/Editor/         BuildScript
Assets/Resources/      shaders (GlassUI, Firefly, Grass, …)
Assets/StreamingAssets/ffmpeg/  ffmpeg + ffprobe binaries
Assets/Plugins/SteamAudio/      Steam Audio Unity plugin
logs/                  development notes (PROGRESS.md, build logs)
```

## Third-party

Steam Audio (Apache-2.0) · FFmpeg (see its license) · Unity 2022.3 · online lyric lookup via music.163.com.

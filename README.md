# BinauralStudio

> **BinauralStudio**（原 SpatialTheater）— 耳机多声道渲染器 / 空间音频处理器：把 5.1、7.1.4、Atmos、DTS:X 和实时音频流在耳机里还原成多声道现场。
>
> **下载即用（Windows x64 懒人包）**：[`SpatialTheater_v42.51_win64.zip`](https://github.com/jiangxiaobai-xb/BinauralStudio/releases/download/v42.51/SpatialTheater_v42.51_win64.zip)（约 445 MB，解压运行 `SpatialTheater.exe`；中文手册见仓库 [使用说明.md](使用说明.md)）  
> 全部版本：[Releases](https://github.com/jiangxiaobai-xb/BinauralStudio/releases)
>
> 注：v41.8 及更早版本因开源协议合规问题暂不提供下载（仅保留更新日志）；请使用 v41.9 及之后版本。

![BinauralStudio](docs/screenshots/main-theater.jpg)

Windows / VR spatial-audio renderer & processor built with Unity 2022.3: multichannel content (files or live input) rendered binaurally for headphones, with a 3D room, big screen lyrics/video and a live mixing/processing console.

## Screenshots

| | |
|---|---|
| ![Theater](docs/screenshots/main-theater.jpg) 3D theater & lyric screen | ![Mixer](docs/screenshots/mixer.jpg) 12-channel mixer |
| ![Experiment](docs/screenshots/experiment.jpg) Experimental features | ![EQ](docs/screenshots/eq-crossover.jpg) EQ & bass crossover |
| ![Key bindings](docs/screenshots/keybindings.jpg) Key bindings | |

- Decodes multichannel audio (FLAC / MP3 / AAC / AC3 / DTS / MKA / …) with ffmpeg, splits every channel onto its own streamed voice, and renders each voice at its speaker position with Steam Audio HRTF + reflections.
- Bass management (12-detent crossover, selectable LFE playback trim 轻/标准/重 = +4/+10/+16 dB), 12-band full-range EQ, per-channel delay/trim, force-all-channels upmix, 3D room + ocean scenes, video playback, and a NetEase-style lyric page on the big screen.
- Output routing: binaural HRTF (default, any headphones/speakers) or real 5.1 / 7.1 speaker layouts (1:1 channel mapping onto a matching Windows audio endpoint, automatic fallback to binaural when the device is stereo).
- Video via embedded **LibVLC 4 / vlc-unity** (mp4, mkv, ts, m2ts, HEVC, D3D11VA hardware decode; automatic fallback to Unity VideoPlayer) with **multi audio track** switching in the transport panel.
- **Speaker placement mode**: drag speakers in 3D, fine 3-axis + yaw gizmo, positions/rotations persisted with automatic distance-delay recalculation; an experimental **source directivity** mode (speaker orientation affects sound via Steam Audio).
- **AmbiX** (Ambisonics) file detection & decoding into a Steam Audio ambisonic source (1st-order effective; higher orders truncated).
- **Time-of-day sky (v42)**: a new 「时间」 tab drives a procedural day/night sky (gradient sky, sun disc, stars, clouds) with matching sun light, ambient, fog and ocean colours for the window / ocean scenes; static hour or automatic time flow (1–30 real minutes per day).
- Remappable keyboard shortcuts (33 actions, saved to `keybindings.cfg`), Apple-style UI with eased micro-animations.
- Desktop (mouse-look) and VR modes.

> **Scope / limitations**: real-speaker output is 5.1 / 7.1 only (7.1.4 height channels are folded into surrounds); Dolby Atmos (E-AC-3 JOC / TrueHD) streams are auto-exported to ADM BWF via bundled oadec and played with object trajectories (needs ~15-25 GB temp disk per hour of content); online lyrics are optional and only queried via a user-supplied URL template (empty by default; local `.lrc` files and embedded tags take priority); audio is decoded progressively in 15 s segments and cached under `%TEMP%\SpatialTheater` (16 GB LRU quota, most recent entry protected). The binary bundle embeds FFmpeg (GPLv3) — see `THIRD_PARTY_NOTICES.md` for redistribution terms. DTS:X (DTS-HD MA + DTS:X) is decoded via the bundled harletty CLI to DAMF and converted to ADM BWF. The following are the technical limits of the current pipeline: fixed 7.1.4 layouts play as four static height channels (no moving sources, since the bitstream carries no dynamic objects); object-based tracks play with their trajectories; non-standard files tagged with a custom `dtsx` codec (not a standard DTS bitstream) are not supported.

## Experimental (off by default)

![God-view reflection rays](docs/screenshots/god-view-rays.jpg)

*God-view reflection rays (arrow mode) — 1st–2nd order specular paths from the speakers to the listener.*

![Sound field map](docs/screenshots/sound-field-map.jpg)

*Sound field map (v42.31) — horizontal SPL slice in god view, computed from the live speaker levels, directivity, room material reflectivity and occlusion.*

These features live under the **实验玩法 EXPERIMENTS** tab and are **off by default**. They are visual / analysis aids only: none of them touches the audio rendering path and they cost nothing when disabled.

- **God-view acoustic ray tracing** (v42.26–v42.30): press `G` for the overhead observer camera; the separate **上帝视角声线 GOD-VIEW RAYS** panel toggles geometric reflection paths (image-source method, 1st–2nd order against the room walls / floor / ceiling, attenuated by the selected room materials), switches between *ripple* and *arrow* display, and an *always-show* mode. The selected / hovered speaker is highlighted (orange, 1–2 orders); other speakers that are actually carrying signal are drawn in cyan (1st order).
- **Sound field map** (v42.31): a horizontal heatmap slice through the room (default ear height 1.2 m) showing relative SPL — direct (1/r² + optional directivity + occlusion) and 1st–2nd order reflections weighted by the room materials. Four modes (total / direct / reflected / reflection ratio), adjustable slice height, resolution (32/48/64) and display dynamic range (dB span, thermal-camera style, shown as a live min–max readout), big-screen occlusion plus a draggable virtual blocker. Computed on a worker thread (~18 ms per 48×48 grid) and refreshed ~2.5 Hz only while visible in god view.
- Source directivity (speaker orientation affects the sound), A/B bypass, ADM object drag offsets, binaural head micro-motion, virtual sound-card line input and the embedded web-browser panel.

## Run

Download the latest [`SpatialTheater_v42.51_win64.zip`](https://github.com/jiangxiaobai-xb/BinauralStudio/releases) from Releases, unzip, run `SpatialTheater.exe`.

Full manual (Chinese): [使用说明.md](使用说明.md)

## Build from source

- Unity **2022.3.22f1c1**
- Large third-party binaries are **not** committed (see `.gitignore`). Fetch them with:
  ```
  powershell -ExecutionPolicy Bypass -File tools\fetch-deps.ps1
  ```
  or provide them yourself:
  - `Assets/StreamingAssets/ffmpeg/ffmpeg.exe` + `ffprobe.exe` — any Windows ffmpeg build (GPL/LGPL). `fetch-deps.ps1` uses gyan.dev *release essentials*.
  - `Assets/StreamingAssets/ffmpeg/oadec.exe` — oadec v0.18.0 (GPLv3, <https://github.com/blast1see/oadec>) for Atmos -> ADM BWF export; `fetch-deps.ps1` downloads it.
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

## Testing

Test hardware and audio chain used for the subjective listening notes: [docs/TEST_DEVICES.md](docs/TEST_DEVICES.md) (built-in speakers · Beyerdynamic AVENTHO 300 · VB-Audio Virtual Cable 2ch/16ch).

## Third-party

Steam Audio v4.8.1 (Apache-2.0, Valve) · FFmpeg n8.1.4 GPLv3 build (external binaries) · oadec v0.18.0 (GPLv3, external binary) · Unity 2022.3.

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for details.

## License

BSD 3-Clause — see [LICENSE](LICENSE).

The prebuilt release archive bundles FFmpeg/oadec (GPLv3, standalone executables aggregated with the app) and Steam Audio (Apache-2.0). SpatialTheater itself remains BSD 3-Clause; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and [GPL_SOURCE_OFFER.md](GPL_SOURCE_OFFER.md).

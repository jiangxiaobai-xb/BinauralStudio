# Third-Party Notices

SpatialTheater's own source code is licensed under the MIT License (see `LICENSE`).
The prebuilt Windows package (`SpatialTheater_v*_win64.zip`) additionally bundles
third-party components, which remain under their own licenses:

## FFmpeg (ffmpeg.exe / ffprobe.exe)

- **What**: FFmpeg n8.1.4 Windows x64 build (`--enable-gpl --enable-version3`), used as
  external executables in `Assets/StreamingAssets/ffmpeg/`.
- **License**: GNU General Public License v3 (GPLv3), because this build is compiled with
  `--enable-gpl`. Source code: <https://ffmpeg.org/download.html> /
  <https://git.ffmpeg.org/ffmpeg.git> (tag `n8.1.4` or the commit shown by `ffmpeg -version`).
- **Provenance**: build string `n8.1.4-43-gfc652537fd-20261220` (see `ffmpeg -version`).
- Because the release archive includes these GPLv3 binaries, **the release archive as a
  whole is distributed under GPLv3** with respect to FFmpeg. If you redistribute the
  archive, keep this notice and the FFmpeg license/source offer.
- The source repository does **not** contain the FFmpeg binaries; you may supply any
  FFmpeg build yourself (GPL or LGPL) when building from source.

## oadec (oadec.exe)

- **What**: oadec v0.18.0 Windows x64 (`Assets/StreamingAssets/ffmpeg/oadec.exe`), an external
  tool that decodes Dolby Atmos (E-AC-3 JOC / TrueHD) elementary streams to ADM BWF.
- **License**: GNU General Public License v3 (GPLv3) — <https://github.com/blast1see/oadec>
  (release `v0.18.0`, <https://github.com/blast1see/oadec/releases/tag/v0.18.0>).
- **Provenance**: official GitHub release asset `oadec-v0.18.0-windows-x64.zip`.
- Invoked as a separate process for Atmos files; not linked into SpatialTheater's own code.
- Because the release archive includes this GPLv3 binary (alongside FFmpeg), **the release
  archive as a whole is distributed under GPLv3** with respect to these components.

## Steam Audio Unity plugin

- **What**: Valve Steam Audio Unity plugin v4.8.1 (`Assets/Plugins/SteamAudio/`), not
  committed to this repository.
- **License**: Apache License 2.0 — <https://www.apache.org/licenses/LICENSE-2.0>
- **Copyright**: Valve Corporation. Project: <https://github.com/ValveSoftware/steam-audio>
- Redistributions of the prebuilt package must retain this notice and the Apache-2.0
  license text (https://github.com/ValveSoftware/steam-audio/blob/master/LICENSE).

## Unity

- Runtime and engine are subject to the Unity Companion License. Not included in this
  repository; the prebuilt package includes the Unity runtime as permitted by Unity.

## Online lyrics lookup

- Optional lyric search queries the public `music.163.com` endpoint. No third-party code
  is bundled for this feature.

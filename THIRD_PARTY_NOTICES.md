# Third-Party Notices

SpatialTheater's own source code is licensed under the BSD 3-Clause License (see `LICENSE`).
The prebuilt Windows package (`SpatialTheater_v*_win64.zip`) additionally bundles
third-party components, which remain under their own licenses. The prebuilt package
includes this notice, `LICENSE`, `LICENSES/` (GPLv3, LGPL-2.1, Apache-2.0, MIT-UltraWater) and
`GPL_SOURCE_OFFER.md`:

## FFmpeg (ffmpeg.exe / ffprobe.exe)

- **What**: FFmpeg n8.1.4 Windows x64 build (`--enable-gpl --enable-version3`), used as
  external executables in `Assets/StreamingAssets/ffmpeg/`.
- **License**: GNU General Public License v3 (GPLv3), because this build is compiled with
  `--enable-gpl`. Source code: <https://ffmpeg.org/download.html> /
  <https://git.ffmpeg.org/ffmpeg.git> (tag `n8.1.4` or the commit shown by `ffmpeg -version`).
- **Provenance**: build string `n8.1.4-43-gfc652537fd-20261220` (see `ffmpeg -version`).
- FFmpeg is a standalone executable aggregated with SpatialTheater and invoked via
  `Process.Start`; it is **not linked into** SpatialTheater. SpatialTheater itself remains
  under the BSD 3-Clause License. FFmpeg's own GPLv3 obligations are fulfilled by shipping
  `LICENSES/GPLv3.txt`, the corresponding source archive in the same release, and the
  written offer in `GPL_SOURCE_OFFER.md`. If you redistribute the archive, keep these files.
- The source repository does **not** contain the FFmpeg binaries; you may supply any
  FFmpeg build yourself (GPL or LGPL) when building from source.

## oadec (oadec.exe)

- **What**: oadec v0.18.0 Windows x64 (`Assets/StreamingAssets/ffmpeg/oadec.exe`), an external
  tool that decodes Dolby Atmos (E-AC-3 JOC / TrueHD) elementary streams to ADM BWF.
- **License**: GNU General Public License v3 (GPLv3) — <https://github.com/blast1see/oadec>
  (release `v0.18.0`, <https://github.com/blast1see/oadec/releases/tag/v0.18.0>).
- **Provenance**: official GitHub release asset `oadec-v0.18.0-windows-x64.zip`.
- Invoked as a separate process for Atmos files; not linked into SpatialTheater's own code.
- oadec is a standalone executable aggregated with SpatialTheater and invoked as a separate
  process; it is **not linked into** SpatialTheater's own code. SpatialTheater itself remains
  under the BSD 3-Clause License. oadec's GPLv3 obligations are fulfilled by `LICENSES/GPLv3.txt`,
  the corresponding source archive in the same release, and `GPL_SOURCE_OFFER.md`.

## harletty (harletty.exe)

- **What**: harletty-bridge CLI v0.10.0 Windows x64 (`Assets/StreamingAssets/ffmpeg/harletty.exe`),
  an external tool that decodes DTS / DTS-HD MA / DTS:X streams to DAMF (`.atmos` +
  `.atmos.audio` + `.atmos.metadata`). SpatialTheater then converts DAMF to ADM BWF internally.
- **License**: GNU General Public License v3 or later (GPL-3.0-or-later) for the binary as a
  whole. Parts derived from truehdd (`damf`, `truehd`, `truehdd-macros`) remain Apache-2.0;
  the statically linked `dca` crate is LGPL-2.1-or-later (a Rust translation of FFmpeg's DCA
  decoder). See `LICENSES/harletty-LICENSES.txt`, `LICENSES/NOTICE.dca`,
  `LICENSES/LGPL-2.1.txt` and `LICENSES/Apache-2.0.txt`.
- **Provenance**: official GitHub release asset
  `harletty-cli-v0.10.0-windows-x86_64.zip` (tag `v0.10.0`,
  <https://github.com/harletty/harletty-bridge>).
- **Source offer**: corresponding source archive `harletty-bridge-v0.10.0-source.tar.gz`
  is published in the same GitHub Release; see `GPL_SOURCE_OFFER.md`.
- Invoked as a separate process for DTS:X files; not linked into SpatialTheater's own code.
  SpatialTheater itself remains under the BSD 3-Clause License.

## Steam Audio Unity plugin

- **What**: Valve Steam Audio Unity plugin v4.8.1 (`Assets/Plugins/SteamAudio/`), not
  committed to this repository.
- **License**: Apache License 2.0 — <https://www.apache.org/licenses/LICENSE-2.0>
- **Copyright**: Valve Corporation. Project: <https://github.com/ValveSoftware/steam-audio>
- Redistributions of the prebuilt package must retain this notice and the Apache-2.0
  license text (`LICENSES/Apache-2.0.txt`, also at
  https://github.com/ValveSoftware/steam-audio/blob/master/LICENSE.md).
- Bundled runtime libraries include `phonon.dll`, `audioplugin_phonon.dll`,
  `SteamAudioUnity.dll` and AMD TrueAudio Next (`TrueAudioNext.dll`), redistributed as part
  of the Steam Audio Unity plugin.

## Ultra-Water ocean shader (OceanFFT.compute)

- **What**: `Assets/Resources/OceanFFT.compute` is a port of the FFT ocean simulation from
  IanCadle/Ultra-Water (`OceanSim.js`), used for the optional ocean scene.
- **License**: MIT — Copyright (c) 2026 Humpalumps.
- Full license text: `LICENSES/MIT-UltraWater.txt` (also included in the prebuilt package).
- Upstream: <https://github.com/IanCadle/Ultra-Water>

## Unity

- Runtime and engine are subject to the Unity Companion License. Not included in this
  repository; the prebuilt package includes the Unity runtime as permitted by Unity.

## Online lyrics lookup

- Optional lyric search queries the public `music.163.com` endpoint. No third-party code
  is bundled for this feature.

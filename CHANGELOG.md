# Changelog

## v32 — Speaker output modes
- New **OUTPUT** cycle in the SPATIAL card: Binaural (HRTF, default) → 5.1 real speakers → 7.1 real speakers.
- New `SpeakerMixer`: custom procedural multi-channel clip (`AudioClip.Create` streaming callback) that performs the per-voice DSP (12-band EQ, bass management, per-channel gain/mute/delay) and maps channels 1:1 onto the physical output device.
- 5.1: FL/FR/FC/LFE/SL/SR; extra surround and height channels are folded into SL/SR (×0.71). 7.1: FL/FR/FC/LFE/SL/SR/BL/BR.
- Automatic fallback to binaural when the Windows output device is not configured for 5.1/7.1 (with a red hint in the panel).
- CLI: `-out=5.1|7.1|binaural`. Settings version 5 (`outputMode`).

## v31 — EQ & panel layout
- 12-band full-range EQ (20 Hz – 16 kHz, ±12 dB, RBJ peaking biquads) running before bass management on every channel.
- 12-detent crossover panel; `Q`/`E` adjust the selected EQ band ±1 dB (`Shift+Q/E` rotates the view).
- All three control panels placed on the right side; all panels draggable with persisted positions.

## v24–v27 — Big-screen lyrics
- NetEase-style lyric page on the theater screen (current line highlighted, smooth scroll, progress bar, title/source).
- Sources: same-name `.lrc` (UTF-8 / UTF-16 / GBK), embedded tags, online lookup via music.163.com.
- `L` toggles lyrics; hidden automatically for video files.

## v20–v22 — Bass management / LFE
- LFE playback gain (+16 dB) applied to the whole LFE output, tanh soft limiter.
- LFE volume range widened to −25…+30 dB; other channels −12…+6 dB.

## v6–v19 — Scenes & look
- Three scenes: theater, glass ocean window, ocean platform (walkable beach, animated ocean, grass, trees, fireflies).
- Frosted-glass control panel (custom GlassUI shader), per-channel delay alignment, full-bed upmix ("ALL CH"), distance/reverb controls.

## v4–v5 — Core
- ffmpeg decode → per-channel streamed PCM → Steam Audio HRTF spatialization, bass management, per-channel mixer panel, desktop/VR modes.

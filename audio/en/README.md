# Prerecorded Audio (WAV) & Subtitle Guide

Place `.wav` files under the event folders in this directory. They are automatically loaded at startup, filtered through the radio DSP effect, and preloaded into memory.

When `language` in `config/app.json` is set to `"auto"`, the companion reads `VoiceLanguage` from `System.sav` (read-only) and automatically switches to `audio/en/` for non-Japanese voice settings. For any event folder where real `.wav` files are not placed yet, playback automatically falls back to `audio/sample/en/<event>/` (beep WAVs) and then to in-memory synthetic beeps. Subtitle definitions live separately under `subtitles/<lang>.json` (with `subtitles/sample/en.json` as fallback).

## Recommended Format
- Format: **WAV (uncompressed PCM 16-bit)**
- Channels: Mono recommended (stereo is downmixed automatically at load time)
- Sample rate: `24000 Hz`, `44100 Hz`, or `48000 Hz`
- Filenames: Any name works (e.g., `missile_01.wav`, `missile_02.wav`). Multiple files are played randomly while avoiding immediate repeats.

## Event Folders
- `sfx/` — `ptt_in.wav` / `ptt_out.wav` (radio transmission start/end beeps)
- `missile_alert/` — Incoming missile alert (`MISSILE ALERT` only)
- `stall_warning/` — Stall warning (suppressed during PSM)
- `low_altitude/` — Terrain proximity warning (follows HUD `PULL UP`)
- `damage_taken/` — Aircraft hit / damage taken
- `flare_deployed/` — Flare deployed
- `flare_low/` — Flares running low
- `flare_empty/` — Out of flares
- `flare_reloading/` — Flare pressed while both launchers are reloading
- `high_g/` — High-G turn (default `cooldownMs: 45000`, `chance: 0.25`)
- `low_ammo/` — Low ammo (Gun, MSL, SP1, SP2)
- `enemy_destroyed/` — Enemy / ground target destroyed (default `cooldownMs: 35000`, `chance: 0.4`)
- `aircraft_changed/` — Two-seater intro line (first launch only; suppressed on M1 & M2)

## Subtitles (`subtitles/en.json`)
Subtitle definitions are stored separately under [../../subtitles/en.json](../../subtitles/en.json) so additional subtitle languages can be added without touching `audio/` (see [../../subtitles/README.md](../../subtitles/README.md)):
- `speaker`: Speaker label (leave empty to auto-display the aircraft seat role: `WSO` / `RIO` / `BN` / `ECMO` / `EWO`)
- `events`: Default subtitle per event
- `clips`: `"folder/filename.wav": "subtitle text"` for per-clip overrides (takes priority over `events`)

## Replacing Voices
1. Export your recorded or synthesized voice lines as uncompressed PCM 16-bit WAV.
2. Replace the `.wav` files in the corresponding event folder.
3. Update `clips` in `subtitles/en.json` if needed.
4. Re-run `.\scripts\package-mod.ps1 -CoreOnly` to rebuild the Core ZIP (`AC8WsoMod-Core-v<version>.zip`), or copy the files into `ue4ss\Mods\AC8WsoModCore\companion\audio\<lang>\` and restart the game.

*Radio filter intensity, noise, and PTT beeps (`pttBeep`, `pttInGapMs`, `pttOutEnabled`, `pttOutGapMs`) can be tuned under `audio.radioEffect` in `companion\config\app.json`.*

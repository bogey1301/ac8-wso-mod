# AC8 WSO Radio Companion (`ac8-wso`)

[日本語 README](README.md)

A **WSO (Weapon Systems Officer) radio voice & subtitle overlay mod** for **ACE COMBAT 8: WINGS OF THEVE** (single-player / offline only; audio/UI only — no gameplay, flight, flare, or weapon automation).

- **No Node.js required — 2-ZIP distribution**: Register both the binary-only `Companion` ZIP and the Lua/config/audio/subtitle `Core` ZIP in **ACE8 Mod Launcher**. `AC8WsoCompanion.exe` launches silently with the game (no console flash) and exits automatically when the game closes.
- **Two-seater aircraft only**: `F-14A` / `F-14D` / `F-15E` / `F/A-18F` / `F-4E` / `MiG-31B` / `A-6E` / `Su-34` / `Su-30SM -MHY-` / `EA-6B` / `EA-18G`
- **Authentic radio presentation**:
  - In-memory aviation radio DSP filter (bandpass, soft saturation, light static, PTT start/end beeps)
  - Automatically lowers WSO volume during in-game radio dialogue (both portrait and non-portrait lines; latched 60ms fade-down if dialogue starts mid-line)
  - Click-through, non-focusing transparent subtitle overlay (`#63F0A8` speaker & brackets, `<< line >>`, crisp cut-in/cut-out)
  - **Automatic voice & subtitle language switching**: Includes both Japanese and English voice packs (`audio/ja/` and `audio/en/`), following your in-game `VoiceLanguage` and `SubtitleLanguage` settings (`System.sav`, read-only). If any English voice folder is removed or missing, playback automatically falls back to sample beep WAVs under `audio/sample/en/` (or synthetic beeps in memory if `sample/` is removed)
- **Scene exclusions & accurate triggers**:
  - Automatically muted in Prologue (`PL_Mission001`), scripted WSO story mission (`PL_Mission015`), Ending/Cinematics, in-game cutscenes, `_Opening` maps, and **Free Flight**
  - Special sequences: aerial refueling (`weapon_disabled`), landing/trap (`landing`), takeoff/catapult (`takeoff`: plays intro line once after `CLEARED FOR TAKEOFF`; never repeats on mid-mission re-launch)
  - Mission 1 (`PL_Mission002`) & Mission 2 (`PL_Mission003`): normal callouts enabled, intro line suppressed
  - Missile alert fires only on `MISSILE ALERT` (not lock-on `WARNING`)
  - Low-altitude callout tracks the HUD `PULL UP` warning (terrain & pitch-down aware, including mountainous areas)
  - Stall warning suppressed during intentional Post-Stall Maneuvers (PSM)
- **Callout frequency control**: Per-event cooldowns, `globalCooldownMs`, and probability (`chance`) for lower-priority events
- **Zero external dependencies**: Built with standard Windows `.NET Framework 4.x` (`csc.exe`), a tiny `kernel32.dll`-only silent launcher (`AC8WsoLauncher.dll`), and UE4SS Lua

---

## Installation (Release ZIPs / ACE8 Mod Launcher)

To separate binary review from routine data updates, this mod is distributed as **two ZIP files** — both can be registered directly in **ACE8 Mod Launcher**:

1. **`AC8WsoMod-Companion-v0.1.0.zip`** (root `AC8WsoModCompanion/`) — Executables (`AC8WsoCompanion.exe` / `AC8WsoLauncher.dll`) + minimal launcher recognition stub
2. **`AC8WsoMod-Core-v0.2.0.zip`** (root `AC8WsoModCore/`) — Lua scripts, config, audio, and subtitles only (contains **no** `.exe` or `.dll` files)

### Steps
1. Prepare **RE-UE4SS (experimental)** and an offline EAC-disabled setup (**ACE8 Mod Launcher** Modded mode is recommended).
2. Install **both ZIP files** (**both are required** for initial setup).
   - **Using ACE8 Mod Launcher (recommended)**: Drag & drop both ZIPs directly into the launcher and keep both **`AC8WsoModCore`** and **`AC8WsoModCompanion`** enabled (ON) under `SCRIPT MODS`. They automatically find and communicate with each other from separate folders.
   - **Manual install**: Extract both archives into:
     ```text
     <ACE COMBAT 8>\Game\Binaries\Win64\ue4ss\Mods\AC8WsoModCore\
     <ACE COMBAT 8>\Game\Binaries\Win64\ue4ss\Mods\AC8WsoModCompanion\
     ```
3. Launch the game. `AC8WsoCompanion.exe` starts automatically in the background (no console window).
4. To display the subtitle overlay, set the game display mode to **Borderless Windowed** or **Windowed** (overlays cannot appear over Exclusive Fullscreen).

*For future script, config, audio, or subtitle updates, you normally only need to update **`AC8WsoMod-Core-vX.Y.Z.zip`** (leave `AC8WsoModCompanion` as-is unless an update is required).*

### Uninstall
Disable or remove both **`AC8WsoModCore`** and **`AC8WsoModCompanion`** in ACE8 Mod Launcher, or delete both folders under `ue4ss\Mods\`.

---

## Customization (`companion\config\` & `companion\subtitles\`)

| File | Key Options |
| :--- | :--- |
| `app.json` | Voice language (`language`: `"auto"` follows in-game `VoiceLanguage`, or pin `"ja"` / `"en"`), subtitle language (`subtitleLanguage`: `"auto"` follows in-game subtitle setting, or pin `"ja"` / `"en"`), voice volume (`masterVolume`, default `0.65`), radio filter & PTT beeps (`radioEffect`, including `pttInGapMs`, `pttOutEnabled`, `pttOutGapMs`), auto-lower volume during in-game dialogue (`ducking.volumeMultiplier`, default `0.65`, `fadeDownMs`), minimum gap (`globalCooldownMs`), subtitle overlay (`overlay.enabled`, `topRatio`, `fontFamily`, `fontSize`, `speakerColor`, `textColor`, `lingerMs`, `fadeInMs`, `fadeOutMs`) |
| `events.json` | Per-event `enabled`, `priority`, `interrupt`, `cooldownMs`, `chance` |
| `aircraft.json` | Two-seater detection table (`enabled`, `seatRole`, `patterns`) |
| `exclusions.json` | Excluded missions/maps and intro-suppressed missions (`suppressIntroMissions`) |
| `companion\subtitles\ja.json` / `en.json`, etc. | Overlay subtitle text stored independently from `audio\{ja,en}\` so additional languages can be added cleanly (`clips` per WAV file, `events` as per-event fallback; missing languages fall back to `en.json` -> `sample\en.json`) |

### Volume, Auto Volume Lowering & Voice/Subtitle Language Example (`companion\config\app.json`)
Restart the game after editing config files.
```json
{
  "language": "auto",
  "subtitleLanguage": "auto",
  "audio": {
    "masterVolume": 0.65,
    "ducking": {
      "enabled": true,
      "volumeMultiplier": 0.65
    }
  }
}
```
- `language`: `"auto"` (reads `VoiceLanguage` from `System.sav` read-only; non-Japanese languages use `audio/en/`, falling back to `audio/sample/en/` beep WAVs and then in-memory synthetic beeps if missing), `"ja"`, or `"en"`
- `masterVolume`: Overall WSO voice volume (`0.0` to `1.0`)
- `ducking.volumeMultiplier`: Volume multiplier while in-game radio dialogue is playing (`0.65` = 65%)
- `subtitleLanguage`: `"auto"` (reads `SubtitleLanguage` from `System.sav` read-only; loads `subtitles\<lang>.json` when available and falls back to `en.json` -> `sample\en.json`), `"ja"`, `"en"`, etc.

*Runtime logs are written in English to `companion\runtime\companion.log` (auto-rotated above 2 MB).*

---

## Build & Package (Developers)

```powershell
# Build standalone companion (bin\AC8WsoCompanion.exe & bin\AC8WsoLauncher.dll)
.\scripts\build-companion.ps1

# Package both release ZIPs (Companion / Core split; disables debug flags & excludes probe.lua)
.\scripts\package-mod.ps1

# Package Core ZIP only (when Companion binaries are unchanged)
.\scripts\package-mod.ps1 -CoreOnly

# Package Companion ZIP only (supports pinning -CompanionVersion independently)
.\scripts\package-mod.ps1 -CompanionOnly -CompanionVersion 0.1.0

# Package while keeping debug logging, F8/F9 hotkeys, and probe.lua
.\scripts\package-mod.ps1 -KeepDebug

# Install the standalone release build (AC8WsoModCore / AC8WsoModCompanion) directly into ue4ss\Mods\
.\scripts\install-mod.ps1 -Standalone
```

See [audio/en/README.md](audio/en/README.md) for custom WAV replacement details and [subtitles/README.md](subtitles/README.md) for multilingual subtitle configuration.

---

## Credits & License

- **Voice Conversion Tool**: [Seed-VC](https://github.com/Plachtaa/seed-vc) (GPL-3.0) — used as an external tool for voice conversion; Seed-VC source code is not bundled in this repository.
- **Speech Synthesis & Reference Voice Design**: [Qwen3-TTS](https://github.com/QwenLM/Qwen3-TTS) (Apache 2.0)
  - Bundled `audio/en/` lines are generated with Qwen3-TTS (`CustomVoice` / `ryan`) as guide audio and converted via Seed-VC to an original reference voice designed with Qwen3-TTS (`VoiceDesign`).
  - Bundled `audio/ja/` lines use the author's own recorded guide audio converted via Seed-VC to the same original reference voice.

## Notice

- This is an **unofficial fan-made mod** and is not affiliated with the game developer or publisher.
- Disabling EasyAntiCheat and installing UE4SS are strictly for **single-player / offline use only**. Always switch back to Unmodded mode in ACE8 Mod Launcher (or disable UE4SS and this mod) before playing online.

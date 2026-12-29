# AC8 WSO Companion (`ac8-wso`)

[日本語 README](README.md)

A **WSO (Weapon Systems Officer) voice & subtitle overlay mod** for **ACE COMBAT 8: WINGS OF THEVE** (single-player / offline only).

- **Standalone `.exe` included — no Node.js required**: Install the UE4SS mod (`AC8WsoMod`) via **ACE8 Mod Launcher** or under `ue4ss\Mods\`. `AC8WsoCompanion.exe` launches silently with the game (no console flash) and exits automatically when the game closes.
- **Two-seater aircraft only**: `F-14A` / `F-14D` / `F-15E` / `F/A-18F` / `F-4E` / `MiG-31B` / `A-6E` / `Su-34` / `Su-30SM -MHY-` / `EA-6B` / `EA-18G`
- **Authentic radio presentation**:
  - In-memory aviation radio DSP filter (bandpass, soft saturation, light static, PTT start/end beeps)
  - Automatic ducking during in-game radio dialogue (both portrait and non-portrait lines; latched 60ms fade-down if dialogue starts mid-line)
  - Click-through, non-focusing transparent subtitle overlay (`#63F0A8` speaker & brackets, `<< line >>`, crisp cut-in/cut-out)
  - **Automatic subtitle language switching**: Japanese or English subtitles follow your in-game `SubtitleLanguage` setting (`System.sav`, read-only) while using the currently bundled voice set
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

## Installation (Release ZIP / ACE8 Mod Launcher)

1. Prepare **RE-UE4SS (experimental)** and an offline EAC-disabled setup (**ACE8 Mod Launcher** Modded mode is recommended).
2. Register `dist\AC8WsoMod-v0.1.0.zip` in **ACE8 Mod Launcher**, or extract the `AC8WsoMod` folder into:
   ```text
   <ACE COMBAT 8>\Game\Binaries\Win64\ue4ss\Mods\AC8WsoMod\
   ```
3. Launch the game. `companion\AC8WsoCompanion.exe` starts automatically in the background (no console window).
4. To display the subtitle overlay, set the game display mode to **Borderless Windowed** or **Windowed** (overlays cannot appear over Exclusive Fullscreen).

### Uninstall
Remove `ue4ss\Mods\AC8WsoMod\` (or disable it in ACE8 Mod Launcher).

---

## Customization (`companion\config\`)

| File | Key Options |
| :--- | :--- |
| `app.json` | Subtitle language (`subtitleLanguage`: `"auto"` follows in-game subtitle setting, or pin `"ja"` / `"en"`), voice volume (`masterVolume`, default `0.4`), radio filter & PTT beeps (`radioEffect`, including `pttInGapMs`, `pttOutEnabled`, `pttOutGapMs`), ducking during game dialogue (`ducking.volumeMultiplier`, default `0.65`, `fadeDownMs`), minimum gap (`globalCooldownMs`), subtitle overlay (`overlay.enabled`, `topRatio`, `fontFamily`, `fontSize`, `speakerColor`, `textColor`, `lingerMs`, `fadeInMs`, `fadeOutMs`) |
| `events.json` | Per-event `enabled`, `priority`, `interrupt`, `cooldownMs`, `chance` |
| `aircraft.json` | Two-seater detection table (`enabled`, `seatRole`, `patterns`) |
| `exclusions.json` | Excluded missions/maps and intro-suppressed missions (`suppressIntroMissions`) |
| `audio\ja\subtitles.json` / `audio\en\subtitles.json` | Subtitle text for Japanese and English (`clips` per WAV file, `events` as per-event fallback) |

### Volume, Ducking & Subtitle Language Example (`companion\config\app.json`)
Restart the game after editing config files.
```json
{
  "subtitleLanguage": "auto",
  "audio": {
    "masterVolume": 0.4,
    "ducking": {
      "enabled": true,
      "volumeMultiplier": 0.65
    }
  }
}
```
- `masterVolume`: Overall WSO voice volume (`0.0` to `1.0`)
- `ducking.volumeMultiplier`: Volume multiplier while in-game radio dialogue is playing (`0.65` = 65%)
- `subtitleLanguage`: `"auto"` (reads `SubtitleLanguage` from `System.sav` read-only; non-Japanese languages use English subtitles), `"ja"`, or `"en"`

*Runtime logs are written in English to `companion\runtime\companion.log` (auto-rotated above 2 MB).*

---

## Build & Package (Developers)

```powershell
# Build standalone companion (bin\AC8WsoCompanion.exe & bin\AC8WsoLauncher.dll)
.\scripts\build-companion.ps1

# Package release folder & ZIP (reads VERSION, disables debug flags, excludes probe.lua)
.\scripts\package-mod.ps1

# Package while keeping debug logging, F8/F9 hotkeys, and probe.lua
.\scripts\package-mod.ps1 -KeepDebug

# Install the standalone release build directly into ue4ss\Mods\AC8WsoMod
.\scripts\install-mod.ps1 -Standalone
```

See [audio/en/README.md](audio/en/README.md) for custom WAV & subtitle replacement details.

---

## Credits & License

- **Voice Conversion Tool**: [Seed-VC](https://github.com/Plachtaa/seed-vc) (GPL-3.0) — used as an external tool to convert the author's own recorded voice; Seed-VC source code is not bundled in this repository.
- **Voice Model**: 阿井田 茂 (created by 古山キリヲ / AivisSpeech / ACML 1.0)
  - Bundled audio under `audio/ja/` consists of **unofficial synthesized/converted voices** and is not affiliated with or endorsed by the speaker, model creator, or game publisher.
  - Used and distributed in compliance with the Aivis Common Model License (ACML) 1.0 (official text is in Japanese only).

## Notice

- This is an **unofficial fan-made mod** and is not affiliated with the game developer, publisher, or voice model creator/speaker.
- Disabling EasyAntiCheat and installing UE4SS are strictly for **single-player / offline use only**. Always switch back to Unmodded mode in ACE8 Mod Launcher (or disable UE4SS and this mod) before playing online.

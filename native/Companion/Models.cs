// 設定データモデル
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace AC8WsoCompanion
{
    internal sealed class AppConfig
    {
        public string Language = "auto";
        public string SubtitleLanguage = "auto";
        public string VoicePack = "";
        public bool RequireTwoSeater = true;

        // IPC (events.jsonl ファイル監視)
        public bool FileEnabled = true;
        public string EventFilePath = "./runtime/events.jsonl";
        public int FilePollIntervalMs = 15;

        // Audio
        public double MasterVolume = 0.9;
        public bool RadioEnabled = true;
        public double HighPassHz = 320.0;
        public double LowPassHz = 3300.0;
        public double Drive = 1.4;
        public double NoiseLevel = 0.012;
        public bool PttBeep = true;
        public double PttVolume = 0.35;
        public int PttInGapMs = 100;
        public bool PttOutEnabled = true;
        public int PttOutGapMs = 100;
        public bool AvoidImmediateRepeat = true;
        public int MaxQueueSize = 4;
        public int GlobalCooldownMs = 3000;

        // Ducking
        public bool DuckingEnabled = true;
        public double DuckingMultiplier = 0.65;
        public int DuckingFadeDownMs = 60;
        public bool DuckingSkipInterrupt = false;
        public bool DuckingPttFollows = true;
        public int DuckingTimeoutMs = 15000;

        // Input
        public bool FlareGamepadEnabled = true;
        public int FlarePollIntervalMs = 50;

        // Timing
        public int AircraftIntroDelayMs = 2500;

        // Overlay
        public bool OverlayEnabled = true;
        public double OverlayTopRatio = 0.18;
        public double OverlayWidthRatio = 0.65;
        public string OverlayFontFamily = "Noto Sans JP";
        public float OverlayFontSize = 22f;
        public string OverlaySpeakerColor = "#63F0A8";
        public string OverlayTextColor = "#F2FAFF";
        public int OverlayLingerMs = 900;
        public int OverlayFadeInMs = 0;
        public int OverlayFadeOutMs = 0;
    }

    internal sealed class SubtitlesConfig
    {
        public string Speaker = "";
        public Dictionary<string, string> Events = new Dictionary<string, string>(StringComparer.Ordinal);
        public Dictionary<string, string> Clips = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string ResolveText(string eventType, string clipLabel)
        {
            string txt;
            if (!string.IsNullOrEmpty(clipLabel))
            {
                string norm = clipLabel.Replace('\\', '/');
                if (Clips.TryGetValue(norm, out txt) && !string.IsNullOrWhiteSpace(txt))
                {
                    return txt;
                }
            }
            if (!string.IsNullOrEmpty(eventType) && Events.TryGetValue(eventType, out txt) && !string.IsNullOrWhiteSpace(txt))
            {
                return txt;
            }
            return null;
        }

        public string ResolveSpeaker(string seatRole)
        {
            if (!string.IsNullOrWhiteSpace(Speaker)) return Speaker.Trim();
            if (!string.IsNullOrWhiteSpace(seatRole)) return seatRole.Trim();
            return "WSO";
        }
    }

    internal sealed class AircraftEntry
    {
        public string Id;
        public string Name;
        public string SeatRole;
        public bool Enabled;
        public List<Regex> Regexes = new List<Regex>();
    }

    internal sealed class MatchRule
    {
        public string Id;
        public string Name;
        public bool Enabled;
        public List<Regex> Regexes = new List<Regex>();
    }

    internal sealed class ExclusionsConfig
    {
        public bool ExcludeCutscenes = true;
        public bool ExcludeWhenPlayerIsWso = true;
        public bool ExcludeFreeFlight = true;
        public List<MatchRule> SuppressIntroMissions = new List<MatchRule>();
        public List<MatchRule> Missions = new List<MatchRule>();
    }

    internal sealed class EventRule
    {
        public string Type;
        public bool Enabled;
        public int Priority;
        public bool Interrupt;
        public int CooldownMs;
        public double Chance = 1.0;
        public string Folder;
        public string Label;
    }

    internal sealed class VoicePackEntry
    {
        public string Id;
        public string Name;
        public string DirName;
        public string RootPath;
        public int Priority;
        public bool Enabled;
        public string DisabledReason = "";
    }

    internal sealed class FullConfig
    {
        public string BaseDir;
        public AppConfig App = new AppConfig();
        public List<VoicePackEntry> VoicePacks = new List<VoicePackEntry>();
        public List<AircraftEntry> Aircraft = new List<AircraftEntry>();
        public ExclusionsConfig Exclusions = new ExclusionsConfig();
        public Dictionary<string, EventRule> Events = new Dictionary<string, EventRule>(StringComparer.Ordinal);
        public SubtitlesConfig Subtitles = new SubtitlesConfig();
        public Dictionary<string, SubtitlesConfig> SubtitlesByLang = new Dictionary<string, SubtitlesConfig>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, SubtitlesConfig> SampleSubtitlesByLang = new Dictionary<string, SubtitlesConfig>(StringComparer.OrdinalIgnoreCase);
    }
}

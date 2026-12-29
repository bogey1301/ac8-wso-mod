// JSON ヘルパー・ロガー・設定読込（System.sav 自動言語検出を含む）
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Timer = System.Threading.Timer;

namespace AC8WsoCompanion
{
    internal static class JsonHelper
    {
        public static IDictionary<string, object> AsDict(object obj)
        {
            return obj as IDictionary<string, object>;
        }

        public static string GetString(IDictionary<string, object> d, string key, string fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static bool GetBool(IDictionary<string, object> d, string key, bool fallback)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            bool parsed;
            if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out parsed)) return parsed;
            return fallback;
        }

        public static bool TryGetBool(IDictionary<string, object> d, string key, out bool value)
        {
            value = false;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return false;
            if (v is bool)
            {
                value = (bool)v;
                return true;
            }
            return false;
        }

        public static bool TryGetString(IDictionary<string, object> d, string key, out string value)
        {
            value = null;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return false;
            string s = v as string;
            if (s != null)
            {
                value = s;
                return true;
            }
            return false;
        }

        public static bool TryGetDouble(IDictionary<string, object> d, string key, out double value)
        {
            value = 0;
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return false;
            if (v is bool) return false;
            try
            {
                value = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (double.IsNaN(value) || double.IsInfinity(value)) return false;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static double GetDouble(IDictionary<string, object> d, string key, double fallback)
        {
            double v;
            return TryGetDouble(d, key, out v) ? v : fallback;
        }

        public static int GetInt(IDictionary<string, object> d, string key, int fallback)
        {
            double v;
            return TryGetDouble(d, key, out v) ? (int)Math.Round(v) : fallback;
        }
    }

    internal static class Logger
    {
        private static readonly object Sync = new object();
        private static StreamWriter _writer;
        private static bool _toConsole;

        public static void Init(string logPath, bool toConsole)
        {
            lock (Sync)
            {
                _toConsole = toConsole;
                try
                {
                    string dir = Path.GetDirectoryName(logPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    // 前回ログが大きすぎる場合はローテーション
                    if (File.Exists(logPath) && new FileInfo(logPath).Length > 2 * 1024 * 1024)
                    {
                        string bak = logPath + ".old";
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(logPath, bak);
                    }
                    FileStream fs = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _writer = new StreamWriter(fs, new UTF8Encoding(false));
                    _writer.AutoFlush = true;
                }
                catch
                {
                    _writer = null;
                }
            }
        }

        public static void Log(string msg)
        {
            string line = string.Format(CultureInfo.InvariantCulture, "[{0:HH:mm:ss}] {1}", DateTime.Now, msg);
            lock (Sync)
            {
                if (_toConsole)
                {
                    try { Console.WriteLine(line); } catch { }
                }
                if (_writer != null)
                {
                    try { _writer.WriteLine(line); } catch { }
                }
            }
        }

        public static void Close()
        {
            lock (Sync)
            {
                if (_writer != null)
                {
                    try { _writer.Dispose(); } catch { }
                    _writer = null;
                }
            }
        }
    }

    internal static class ConfigLoader
    {
        public static FullConfig Load(string baseDir)
        {
            FullConfig cfg = new FullConfig();
            cfg.BaseDir = baseDir;
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 8 * 1024 * 1024;

            // app.json
            string appPath = Path.Combine(baseDir, "config", "app.json");
            if (File.Exists(appPath))
            {
                IDictionary<string, object> root = JsonHelper.AsDict(js.DeserializeObject(File.ReadAllText(appPath, Encoding.UTF8)));
                if (root != null)
                {
                    cfg.App.Language = JsonHelper.GetString(root, "language", cfg.App.Language);
                    cfg.App.SubtitleLanguage = JsonHelper.GetString(root, "subtitleLanguage", cfg.App.Language);
                    cfg.App.RequireTwoSeater = JsonHelper.GetBool(root, "requireTwoSeater", cfg.App.RequireTwoSeater);

                    IDictionary<string, object> ipc = JsonHelper.AsDict(GetObj(root, "ipc"));
                    if (ipc != null)
                    {
                        cfg.App.UdpEnabled = JsonHelper.GetBool(ipc, "udpEnabled", cfg.App.UdpEnabled);
                        cfg.App.UdpHost = JsonHelper.GetString(ipc, "udpHost", cfg.App.UdpHost);
                        cfg.App.UdpPort = JsonHelper.GetInt(ipc, "udpPort", cfg.App.UdpPort);
                        cfg.App.FileEnabled = JsonHelper.GetBool(ipc, "fileEnabled", cfg.App.FileEnabled);
                        cfg.App.EventFilePath = JsonHelper.GetString(ipc, "eventFilePath", cfg.App.EventFilePath);
                        cfg.App.FilePollIntervalMs = JsonHelper.GetInt(ipc, "filePollIntervalMs", cfg.App.FilePollIntervalMs);
                    }

                    IDictionary<string, object> audio = JsonHelper.AsDict(GetObj(root, "audio"));
                    if (audio != null)
                    {
                        cfg.App.MasterVolume = JsonHelper.GetDouble(audio, "masterVolume", cfg.App.MasterVolume);
                        cfg.App.AvoidImmediateRepeat = JsonHelper.GetBool(audio, "avoidImmediateRepeat", cfg.App.AvoidImmediateRepeat);
                        cfg.App.MaxQueueSize = JsonHelper.GetInt(audio, "maxQueueSize", cfg.App.MaxQueueSize);
                        cfg.App.GlobalCooldownMs = JsonHelper.GetInt(audio, "globalCooldownMs", cfg.App.GlobalCooldownMs);

                        IDictionary<string, object> radio = JsonHelper.AsDict(GetObj(audio, "radioEffect"));
                        if (radio != null)
                        {
                            cfg.App.RadioEnabled = JsonHelper.GetBool(radio, "enabled", cfg.App.RadioEnabled);
                            cfg.App.HighPassHz = JsonHelper.GetDouble(radio, "highPassHz", cfg.App.HighPassHz);
                            cfg.App.LowPassHz = JsonHelper.GetDouble(radio, "lowPassHz", cfg.App.LowPassHz);
                            cfg.App.Drive = JsonHelper.GetDouble(radio, "drive", cfg.App.Drive);
                            cfg.App.NoiseLevel = JsonHelper.GetDouble(radio, "noiseLevel", cfg.App.NoiseLevel);
                            cfg.App.PttBeep = JsonHelper.GetBool(radio, "pttBeep", cfg.App.PttBeep);
                            cfg.App.PttVolume = JsonHelper.GetDouble(radio, "pttVolume", cfg.App.PttVolume);
                            cfg.App.PttInGapMs = JsonHelper.GetInt(radio, "pttInGapMs", cfg.App.PttInGapMs);
                            cfg.App.PttOutEnabled = JsonHelper.GetBool(radio, "pttOutEnabled", cfg.App.PttOutEnabled);
                            cfg.App.PttOutGapMs = JsonHelper.GetInt(radio, "pttOutGapMs", cfg.App.PttOutGapMs);
                        }

                        IDictionary<string, object> duck = JsonHelper.AsDict(GetObj(audio, "ducking"));
                        if (duck != null)
                        {
                            cfg.App.DuckingEnabled = JsonHelper.GetBool(duck, "enabled", cfg.App.DuckingEnabled);
                            cfg.App.DuckingMultiplier = JsonHelper.GetDouble(duck, "volumeMultiplier", cfg.App.DuckingMultiplier);
                            cfg.App.DuckingFadeDownMs = JsonHelper.GetInt(duck, "fadeDownMs", cfg.App.DuckingFadeDownMs);
                            cfg.App.DuckingSkipInterrupt = JsonHelper.GetBool(duck, "skipInterruptEvents", cfg.App.DuckingSkipInterrupt);
                            cfg.App.DuckingPttFollows = JsonHelper.GetBool(duck, "pttFollowsDucking", cfg.App.DuckingPttFollows);
                            cfg.App.DuckingTimeoutMs = JsonHelper.GetInt(duck, "timeoutMs", cfg.App.DuckingTimeoutMs);
                        }
                    }

                    IDictionary<string, object> input = JsonHelper.AsDict(GetObj(root, "input"));
                    if (input != null)
                    {
                        cfg.App.FlareGamepadEnabled = JsonHelper.GetBool(input, "flareGamepadEnabled", cfg.App.FlareGamepadEnabled);
                        cfg.App.FlarePollIntervalMs = JsonHelper.GetInt(input, "flarePollIntervalMs", cfg.App.FlarePollIntervalMs);
                    }

                    IDictionary<string, object> timing = JsonHelper.AsDict(GetObj(root, "timing"));
                    if (timing != null)
                    {
                        cfg.App.AircraftIntroDelayMs = JsonHelper.GetInt(timing, "aircraftIntroDelayMs", cfg.App.AircraftIntroDelayMs);
                    }

                    IDictionary<string, object> overlay = JsonHelper.AsDict(GetObj(root, "overlay"));
                    if (overlay != null)
                    {
                        cfg.App.OverlayEnabled = JsonHelper.GetBool(overlay, "enabled", cfg.App.OverlayEnabled);
                        cfg.App.OverlayTopRatio = JsonHelper.GetDouble(overlay, "topRatio", cfg.App.OverlayTopRatio);
                        cfg.App.OverlayWidthRatio = JsonHelper.GetDouble(overlay, "widthRatio", cfg.App.OverlayWidthRatio);
                        cfg.App.OverlayFontFamily = JsonHelper.GetString(overlay, "fontFamily", cfg.App.OverlayFontFamily);
                        cfg.App.OverlayFontSize = (float)JsonHelper.GetDouble(overlay, "fontSize", cfg.App.OverlayFontSize);
                        cfg.App.OverlaySpeakerColor = JsonHelper.GetString(overlay, "speakerColor", cfg.App.OverlaySpeakerColor);
                        cfg.App.OverlayTextColor = JsonHelper.GetString(overlay, "textColor", cfg.App.OverlayTextColor);
                        cfg.App.OverlayLingerMs = JsonHelper.GetInt(overlay, "lingerMs", cfg.App.OverlayLingerMs);
                        cfg.App.OverlayFadeInMs = JsonHelper.GetInt(overlay, "fadeInMs", cfg.App.OverlayFadeInMs);
                        cfg.App.OverlayFadeOutMs = JsonHelper.GetInt(overlay, "fadeOutMs", cfg.App.OverlayFadeOutMs);
                    }
                }
            }

            if (!Path.IsPathRooted(cfg.App.EventFilePath))
            {
                cfg.App.EventFilePath = Path.GetFullPath(Path.Combine(baseDir, cfg.App.EventFilePath));
            }

            // aircraft.json
            string acPath = Path.Combine(baseDir, "config", "aircraft.json");
            if (File.Exists(acPath))
            {
                IDictionary<string, object> root = JsonHelper.AsDict(js.DeserializeObject(File.ReadAllText(acPath, Encoding.UTF8)));
                IList arr = GetObj(root, "aircraft") as IList;
                if (arr != null)
                {
                    foreach (object item in arr)
                    {
                        IDictionary<string, object> d = JsonHelper.AsDict(item);
                        if (d == null || !JsonHelper.GetBool(d, "enabled", false)) continue;
                        AircraftEntry entry = new AircraftEntry();
                        entry.Id = JsonHelper.GetString(d, "id", "");
                        entry.Name = JsonHelper.GetString(d, "name", entry.Id);
                        entry.SeatRole = JsonHelper.GetString(d, "seatRole", "WSO");
                        entry.Enabled = true;
                        AddRegexes(entry.Regexes, GetObj(d, "patterns") as IList);
                        cfg.Aircraft.Add(entry);
                    }
                }
            }

            // exclusions.json
            string exPath = Path.Combine(baseDir, "config", "exclusions.json");
            if (File.Exists(exPath))
            {
                IDictionary<string, object> root = JsonHelper.AsDict(js.DeserializeObject(File.ReadAllText(exPath, Encoding.UTF8)));
                if (root != null)
                {
                    cfg.Exclusions.ExcludeCutscenes = JsonHelper.GetBool(root, "excludeCutscenes", true);
                    cfg.Exclusions.ExcludeWhenPlayerIsWso = JsonHelper.GetBool(root, "excludeWhenPlayerIsWso", true);
                    cfg.Exclusions.ExcludeFreeFlight = JsonHelper.GetBool(root, "excludeFreeFlight", true);
                    LoadMatchRules(cfg.Exclusions.SuppressIntroMissions, GetObj(root, "suppressIntroMissions") as IList);
                    LoadMatchRules(cfg.Exclusions.Missions, GetObj(root, "missions") as IList);
                }
            }

            // events.json
            string evPath = Path.Combine(baseDir, "config", "events.json");
            if (File.Exists(evPath))
            {
                IDictionary<string, object> root = JsonHelper.AsDict(js.DeserializeObject(File.ReadAllText(evPath, Encoding.UTF8)));
                IDictionary<string, object> evs = JsonHelper.AsDict(GetObj(root, "events"));
                if (evs != null)
                {
                    foreach (KeyValuePair<string, object> kv in evs)
                    {
                        IDictionary<string, object> d = JsonHelper.AsDict(kv.Value);
                        if (d == null) continue;
                        EventRule rule = new EventRule();
                        rule.Type = kv.Key;
                        rule.Enabled = JsonHelper.GetBool(d, "enabled", false);
                        rule.Priority = JsonHelper.GetInt(d, "priority", 0);
                        rule.Interrupt = JsonHelper.GetBool(d, "interrupt", false);
                        rule.CooldownMs = JsonHelper.GetInt(d, "cooldownMs", 0);
                        rule.Chance = JsonHelper.GetDouble(d, "chance", 1.0);
                        rule.Folder = JsonHelper.GetString(d, "folder", kv.Key);
                        rule.Label = JsonHelper.GetString(d, "label", kv.Key);
                        cfg.Events[kv.Key] = rule;
                    }
                }
            }

            // subtitles.json（audio/<lang>/subtitles.json を全言語ロードして字幕のみ独立切替可能にする）
            string audioRootDir = Path.Combine(baseDir, "audio");
            if (Directory.Exists(audioRootDir))
            {
                string[] langDirs = Directory.GetDirectories(audioRootDir);
                for (int i = 0; i < langDirs.Length; i++)
                {
                    string langName = Path.GetFileName(langDirs[i]);
                    string subPath = Path.Combine(langDirs[i], "subtitles.json");
                    if (!File.Exists(subPath)) continue;
                    SubtitlesConfig sc = LoadSubtitlesFile(js, subPath, langName);
                    if (sc != null)
                    {
                        cfg.SubtitlesByLang[langName] = sc;
                    }
                }
            }
            string activeSubLang = NormalizeSubtitleLang(cfg.App.SubtitleLanguage, cfg.App.Language);
            SubtitlesConfig preferredSub;
            if (cfg.SubtitlesByLang.TryGetValue(activeSubLang, out preferredSub))
            {
                cfg.Subtitles = preferredSub;
            }
            else if (cfg.SubtitlesByLang.TryGetValue(cfg.App.Language, out preferredSub))
            {
                cfg.Subtitles = preferredSub;
            }

            return cfg;
        }

        public static string NormalizeSubtitleLang(string configured, string fallbackLang)
        {
            if (string.IsNullOrWhiteSpace(configured)) return fallbackLang;
            string s = configured.Trim().ToLowerInvariant();
            if (s == "auto") return fallbackLang;
            return s;
        }

        private static SubtitlesConfig LoadSubtitlesFile(JavaScriptSerializer js, string subPath, string langName)
        {
            try
            {
                IDictionary<string, object> root = JsonHelper.AsDict(js.DeserializeObject(File.ReadAllText(subPath, Encoding.UTF8)));
                if (root == null) return null;
                SubtitlesConfig sc = new SubtitlesConfig();
                sc.Speaker = JsonHelper.GetString(root, "speaker", "");
                IDictionary<string, object> evMap = JsonHelper.AsDict(GetObj(root, "events"));
                if (evMap != null)
                {
                    foreach (KeyValuePair<string, object> kv in evMap)
                    {
                        string s = kv.Value as string;
                        if (!string.IsNullOrEmpty(s)) sc.Events[kv.Key] = s;
                    }
                }
                IDictionary<string, object> clipMap = JsonHelper.AsDict(GetObj(root, "clips"));
                if (clipMap != null)
                {
                    foreach (KeyValuePair<string, object> kv in clipMap)
                    {
                        string s = kv.Value as string;
                        if (!string.IsNullOrEmpty(s)) sc.Clips[kv.Key.Replace('\\', '/')] = s;
                    }
                }
                return sc;
            }
            catch (Exception ex)
            {
                Logger.Log("[Subtitles] Failed to load (" + langName + "): " + ex.Message);
                return null;
            }
        }

        private static object GetObj(IDictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v)) return null;
            return v;
        }

        private static void LoadMatchRules(List<MatchRule> target, IList arr)
        {
            if (arr == null) return;
            foreach (object item in arr)
            {
                IDictionary<string, object> d = JsonHelper.AsDict(item);
                if (d == null || !JsonHelper.GetBool(d, "enabled", false)) continue;
                MatchRule rule = new MatchRule();
                rule.Id = JsonHelper.GetString(d, "id", "");
                rule.Name = JsonHelper.GetString(d, "name", rule.Id);
                rule.Enabled = true;
                AddRegexes(rule.Regexes, GetObj(d, "patterns") as IList);
                target.Add(rule);
            }
        }

        private static void AddRegexes(List<Regex> target, IList patterns)
        {
            if (patterns == null) return;
            foreach (object p in patterns)
            {
                string s = p as string;
                if (string.IsNullOrEmpty(s)) continue;
                try
                {
                    target.Add(new Regex(s, RegexOptions.IgnoreCase | RegexOptions.Compiled));
                }
                catch (Exception ex)
                {
                    Logger.Log("[Config] Skipping invalid regex: " + s + " (" + ex.Message + ")");
                }
            }
        }

        // System.sav（UE GVAS 形式）を読み取り専用で解析し、ゲーム内字幕言語を返す
        // 戻り値: "ja" / "en" 等（判定不能時は null）
        public static bool TryReadGameSubtitleLanguage(
            string savePath,
            ref DateTime lastWriteUtc,
            out string langCode,
            out string rawEnumName)
        {
            langCode = null;
            rawEnumName = null;
            if (string.IsNullOrEmpty(savePath) || !File.Exists(savePath))
            {
                return false;
            }
            DateTime writeUtc;
            try
            {
                writeUtc = File.GetLastWriteTimeUtc(savePath);
            }
            catch
            {
                return false;
            }
            if (writeUtc == lastWriteUtc && lastWriteUtc != DateTime.MinValue)
            {
                return false;
            }
            try
            {
                byte[] data;
                using (FileStream fs = new FileStream(savePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int len = (int)Math.Min(fs.Length, 256 * 1024);
                    data = new byte[len];
                    int readTotal = 0;
                    while (readTotal < len)
                    {
                        int n = fs.Read(data, readTotal, len - readTotal);
                        if (n <= 0) break;
                        readTotal += n;
                    }
                    if (readTotal != len)
                    {
                        Array.Resize(ref data, readTotal);
                    }
                }
                lastWriteUtc = writeUtc;
                string txt = Encoding.ASCII.GetString(data);
                int idx = txt.IndexOf("SubtitleLanguage", StringComparison.Ordinal);
                if (idx < 0) return false;
                int searchLen = Math.Min(220, txt.Length - idx);
                string slice = txt.Substring(idx, searchLen);
                Match m = Regex.Match(slice, @"ELanguages::([A-Za-z0-9_]+)");
                if (!m.Success) return false;
                rawEnumName = "ELanguages::" + m.Groups[1].Value;
                string name = m.Groups[1].Value.ToLowerInvariant();
                if (name.Contains("japanese"))
                {
                    langCode = "ja";
                }
                else
                {
                    // English および他の非日本語言語は英語字幕へマップ
                    langCode = "en";
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string GetDefaultSystemSavePath()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData)) return "";
            return Path.Combine(localAppData, "BANDAI NAMCO Entertainment", "ACE COMBAT 8", "Saved", "SaveGames", "System.sav");
        }

        public static AircraftEntry MatchTwoSeater(string rawName, List<AircraftEntry> entries)
        {
            if (string.IsNullOrEmpty(rawName)) return null;
            string normalized = rawName.Trim().ToLowerInvariant();
            for (int i = 0; i < entries.Count; i++)
            {
                AircraftEntry entry = entries[i];
                for (int j = 0; j < entry.Regexes.Count; j++)
                {
                    if (entry.Regexes[j].IsMatch(normalized))
                    {
                        return entry;
                    }
                }
            }
            return null;
        }

        public static MatchRule MatchExcludedContext(string mission, string map, bool cutscene, bool playerIsWso, bool freeFlight, ExclusionsConfig ex)
        {
            if (ex == null) return null;
            if (ex.ExcludeFreeFlight && freeFlight)
            {
                MatchRule r = new MatchRule();
                r.Id = "free_flight";
                r.Name = "free flight";
                return r;
            }
            if (ex.ExcludeCutscenes && cutscene)
            {
                MatchRule r = new MatchRule();
                r.Id = "cutscene";
                r.Name = "cutscene / demo";
                return r;
            }
            if (ex.ExcludeWhenPlayerIsWso && playerIsWso)
            {
                MatchRule r = new MatchRule();
                r.Id = "player_is_wso";
                r.Name = "player is WSO";
                return r;
            }
            return MatchByText(mission, map, ex.Missions);
        }

        public static MatchRule MatchIntroSuppressed(string mission, string map, ExclusionsConfig ex)
        {
            if (ex == null) return null;
            return MatchByText(mission, map, ex.SuppressIntroMissions);
        }

        private static MatchRule MatchByText(string mission, string map, List<MatchRule> rules)
        {
            if (rules == null || rules.Count == 0) return null;
            string[] candidates = new string[] { mission, map };
            for (int c = 0; c < candidates.Length; c++)
            {
                string text = candidates[c];
                if (string.IsNullOrWhiteSpace(text)) continue;
                text = text.Trim();
                for (int i = 0; i < rules.Count; i++)
                {
                    MatchRule rule = rules[i];
                    for (int j = 0; j < rule.Regexes.Count; j++)
                    {
                        if (rule.Regexes[j].IsMatch(text))
                        {
                            return rule;
                        }
                    }
                }
            }
            return null;
        }
    }
}

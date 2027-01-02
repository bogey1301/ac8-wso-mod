// 設定・字幕 JSON 読込および機体／除外コンテキスト判定
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AC8WsoCompanion
{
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
                    cfg.App.VoicePack = JsonHelper.GetString(root, "voicePack", cfg.App.VoicePack);
                    cfg.App.RequireTwoSeater = JsonHelper.GetBool(root, "requireTwoSeater", cfg.App.RequireTwoSeater);

                    IDictionary<string, object> ipc = JsonHelper.AsDict(GetObj(root, "ipc"));
                    if (ipc != null)
                    {
                        // 旧 app.json に udp* キーが残っていても後方互換のため無視する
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

            // 兄弟フォルダ型ボイスパックを検出（enabled.txt 有りかつ mods.txt で無効化されていないもの）
            cfg.VoicePacks = VoicePackLoader.Discover(baseDir, cfg.App.VoicePack, js);

            // subtitles/<lang>.json と subtitles/sample/<lang>.json を全言語ロード（音声の ja/en とは独立）
            string subtitlesRootDir = Path.Combine(baseDir, "subtitles");
            if (Directory.Exists(subtitlesRootDir))
            {
                string[] subFiles = Directory.GetFiles(subtitlesRootDir, "*.json");
                for (int i = 0; i < subFiles.Length; i++)
                {
                    string langName = Path.GetFileNameWithoutExtension(subFiles[i]);
                    if (string.IsNullOrWhiteSpace(langName)) continue;
                    SubtitlesConfig sc = LoadSubtitlesFile(js, subFiles[i], langName);
                    if (sc != null)
                    {
                        cfg.SubtitlesByLang[langName] = sc;
                    }
                }

                string sampleSubDir = Path.Combine(subtitlesRootDir, "sample");
                if (Directory.Exists(sampleSubDir))
                {
                    string[] sampleFiles = Directory.GetFiles(sampleSubDir, "*.json");
                    for (int i = 0; i < sampleFiles.Length; i++)
                    {
                        string langName = Path.GetFileNameWithoutExtension(sampleFiles[i]);
                        if (string.IsNullOrWhiteSpace(langName)) continue;
                        SubtitlesConfig ssc = LoadSubtitlesFile(js, sampleFiles[i], langName + "/sample");
                        if (ssc != null)
                        {
                            cfg.SampleSubtitlesByLang[langName] = ssc;
                        }
                    }
                }
            }

            // 有効なボイスパックの字幕を下位 → 上位の順でオーバーライドマージ（上位パック優先）
            for (int p = cfg.VoicePacks.Count - 1; p >= 0; p--)
            {
                VoicePackEntry pack = cfg.VoicePacks[p];
                string packSubDir = Path.Combine(pack.RootPath, "subtitles");
                if (!Directory.Exists(packSubDir)) continue;
                string[] packSubFiles = Directory.GetFiles(packSubDir, "*.json");
                for (int i = 0; i < packSubFiles.Length; i++)
                {
                    string langName = Path.GetFileNameWithoutExtension(packSubFiles[i]);
                    if (string.IsNullOrWhiteSpace(langName)) continue;
                    SubtitlesConfig overlay = LoadSubtitlesFile(js, packSubFiles[i], langName + "@" + pack.DirName);
                    if (overlay == null) continue;
                    SubtitlesConfig target;
                    if (!cfg.SubtitlesByLang.TryGetValue(langName, out target))
                    {
                        target = new SubtitlesConfig();
                        cfg.SubtitlesByLang[langName] = target;
                    }
                    MergeSubtitles(target, overlay);
                    Logger.Log("[Subtitles] Merged override lang=" + langName + " from voice pack: " + pack.Name);
                }
            }
            string activeAudioLang = NormalizeLanguageSetting(cfg.App.Language, "ja");
            string activeSubLang = NormalizeSubtitleLang(cfg.App.SubtitleLanguage, activeAudioLang);
            SubtitlesConfig preferredSub;
            if (TryGetSubtitlesForLang(cfg, activeSubLang, out preferredSub) ||
                TryGetSubtitlesForLang(cfg, "en", out preferredSub) ||
                TryGetSubtitlesForLang(cfg, activeAudioLang, out preferredSub) ||
                TryGetSubtitlesForLang(cfg, "ja", out preferredSub))
            {
                cfg.Subtitles = preferredSub;
            }

            return cfg;
        }

        public static bool IsAutoLanguage(string configured)
        {
            return !string.IsNullOrWhiteSpace(configured) &&
                   configured.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeLanguageSetting(string configured, string fallbackLang)
        {
            if (string.IsNullOrWhiteSpace(configured)) return fallbackLang;
            string s = configured.Trim().ToLowerInvariant();
            if (s == "auto") return fallbackLang;
            return s;
        }

        public static string NormalizeSubtitleLang(string configured, string fallbackLang)
        {
            return NormalizeLanguageSetting(configured, fallbackLang);
        }

        public static bool TryGetSubtitlesForLang(FullConfig cfg, string langCode, out SubtitlesConfig result)
        {
            result = null;
            if (cfg == null || string.IsNullOrWhiteSpace(langCode)) return false;
            string key = langCode.Trim();
            if (cfg.SubtitlesByLang.TryGetValue(key, out result)) return true;
            if (cfg.SampleSubtitlesByLang.TryGetValue(key, out result)) return true;
            return false;
        }

        private static void MergeSubtitles(SubtitlesConfig target, SubtitlesConfig overlay)
        {
            if (target == null || overlay == null) return;
            if (!string.IsNullOrWhiteSpace(overlay.Speaker))
            {
                target.Speaker = overlay.Speaker;
            }
            foreach (KeyValuePair<string, string> kv in overlay.Events)
            {
                target.Events[kv.Key] = kv.Value;
            }
            foreach (KeyValuePair<string, string> kv in overlay.Clips)
            {
                target.Clips[kv.Key] = kv.Value;
            }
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
                r.Name = "cutscene";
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

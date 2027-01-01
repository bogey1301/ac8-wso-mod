// WSO イベント判定・除外ゲート・ダッキング・キュー制御エンジン
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using Timer = System.Threading.Timer;

namespace AC8WsoCompanion
{
    internal sealed class QueuedEvent
    {
        public string Type;
        public EventRule Rule;
        public string Source;
        public int Priority;
        public long EnqueuedAtMs;
    }

    internal sealed class WsoEngine : IDisposable
    {
        private readonly FullConfig _cfg;
        private readonly AudioEngine _audio;
        private readonly SubtitleOverlayForm _overlay;
        private readonly object _sync = new object();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private string _currentAircraftRaw = "";
        private AircraftEntry _currentAircraft;
        private string _currentMissionRaw = "";
        private string _currentMapRaw = "";
        private bool _inCutscene;
        private bool _playerIsWso;
        private bool _inFreeFlight;
        private string _detectedVoiceLang = "";
        private string _detectedSubtitleLang = "";
        private MatchRule _currentExclusion;
        private bool _inSpecialSequence;
        private string _specialSequenceReason = "";
        private bool _aircraftIntroPlayed;
        private bool _pendingAircraftIntro;
        private string _pendingAircraftIntroSource = "";
        private string _lastFlightMapKey = "";

        private bool _flareLeftReloading;
        private bool _flareRightReloading;
        private bool _flareBothReloading;
        private int _flareCount = -1;

        private readonly Dictionary<string, long> _cooldowns = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Random _eventRng = new Random();
        private int _activePriority = -1;
        private bool _activeInterrupt;
        private long _activeUntilMs;
        private long _dialogueActiveUntilMs;
        private readonly List<QueuedEvent> _queue = new List<QueuedEvent>();
        private Timer _drainTimer;
        private Timer _introTimer;

        public long LastTelemetryMs { get; private set; }

        public WsoEngine(FullConfig cfg, AudioEngine audio, SubtitleOverlayForm overlay)
        {
            _cfg = cfg;
            _audio = audio;
            _overlay = overlay;
            LastTelemetryMs = _clock.ElapsedMilliseconds;
        }

        private long NowMs()
        {
            return _clock.ElapsedMilliseconds;
        }

        public void HandleEvent(IDictionary<string, object> ev, string source)
        {
            if (ev == null) return;
            string type = JsonHelper.GetString(ev, "type", "");
            if (string.IsNullOrEmpty(type)) return;

            lock (_sync)
            {
                long now = NowMs();
                LastTelemetryMs = now;

                if (type == "mod_started")
                {
                    string coreVer = JsonHelper.GetString(ev, "version", "unknown");
                    Logger.Log("[WSO] UE4SS mod connected (Core v" + coreVer + " / Companion v" + BuildInfo.Version + ", via " + source + ")");
                    return;
                }
                if (type == "probe_completed")
                {
                    Logger.Log("[WSO] Probe dump saved: " + JsonHelper.GetString(ev, "path", ""));
                    return;
                }
                if (type == "intro_ready")
                {
                    if (CanPlayPendingIntro())
                    {
                        ClearIntroTimer();
                        PlayPendingIntro(source);
                    }
                    return;
                }
                if (type == "dialogue_state")
                {
                    bool flag;
                    if (JsonHelper.TryGetBool(ev, "active", out flag) ||
                        JsonHelper.TryGetBool(ev, "dialogue_playing", out flag))
                    {
                        UpdateDialoguePlaying(flag, now, source);
                    }
                    return;
                }

                bool dlgInline;
                if (JsonHelper.TryGetBool(ev, "dialogue_playing", out dlgInline))
                {
                    UpdateDialoguePlaying(dlgInline, now, source);
                }

                // フレア状態同期
                double flareVal;
                if (JsonHelper.TryGetDouble(ev, "flare", out flareVal))
                {
                    _flareCount = (int)Math.Round(flareVal);
                }
                bool fl, fr, both;
                bool hasL = JsonHelper.TryGetBool(ev, "flare_l", out fl);
                bool hasR = JsonHelper.TryGetBool(ev, "flare_r", out fr);
                if (hasL) _flareLeftReloading = fl;
                if (hasR) _flareRightReloading = fr;
                if (JsonHelper.TryGetBool(ev, "both_reloading", out both))
                {
                    _flareBothReloading = both;
                }
                else if (hasL || hasR)
                {
                    _flareBothReloading = _flareLeftReloading && _flareRightReloading;
                }
                if (type == "flare_reload_state")
                {
                    return;
                }

                UpdateContext(ev, source);
                if (type == "context_changed")
                {
                    return;
                }

                string ac;
                if (type == "heartbeat")
                {
                    if (JsonHelper.TryGetString(ev, "aircraft", out ac) && ac != _currentAircraftRaw)
                    {
                        UpdateAircraft(ac);
                    }
                    return;
                }

                if (JsonHelper.TryGetString(ev, "aircraft", out ac) && ac.Length > 0 && ac != _currentAircraftRaw)
                {
                    UpdateAircraft(ac);
                }

                // 同一マップでのミッションリスタート時は搭乗セリフ状態とクールダウンをリセット（context_changed 未到達時の保険）
                bool isRestart;
                if (type == "aircraft_changed" && JsonHelper.TryGetBool(ev, "restart", out isRestart) && isRestart)
                {
                    _cooldowns.Remove("aircraft_changed");
                    if (_aircraftIntroPlayed)
                    {
                        ClearIntroTimer();
                        _aircraftIntroPlayed = false;
                        _pendingAircraftIntro = false;
                        _pendingAircraftIntroSource = "";
                        Logger.Log("[WSO] Mission restart detected; intro line re-armed (via " + source + ")");
                    }
                }

                // 完全除外ゲート
                if (_currentExclusion != null)
                {
                    if (type == "aircraft_changed" && _currentExclusion.Id == "cutscene" && !_aircraftIntroPlayed)
                    {
                        _pendingAircraftIntro = true;
                        _pendingAircraftIntroSource = source;
                    }
                    return;
                }

                if (type == "aircraft_changed" && _aircraftIntroPlayed)
                {
                    return;
                }

                if (type == "aircraft_changed" && IsIntroSuppressed())
                {
                    ClearIntroTimer();
                    _aircraftIntroPlayed = true;
                    _pendingAircraftIntro = false;
                    _pendingAircraftIntroSource = "";
                    return;
                }

                // 特殊シーケンスゲート
                if (_inSpecialSequence)
                {
                    bool allowInitialTakeoffIntro =
                        type == "aircraft_changed" &&
                        !_aircraftIntroPlayed &&
                        _specialSequenceReason == "takeoff";
                    if (!allowInitialTakeoffIntro)
                    {
                        if (type == "aircraft_changed" && !_aircraftIntroPlayed)
                        {
                            _pendingAircraftIntro = true;
                            _pendingAircraftIntroSource = source;
                        }
                        return;
                    }
                }

                // 複座機ゲート
                if (_cfg.App.RequireTwoSeater && _currentAircraft == null)
                {
                    return;
                }

                EventRule rule;
                if (!_cfg.Events.TryGetValue(type, out rule) || !rule.Enabled)
                {
                    return;
                }

                // クールダウン判定
                long lastPlayed;
                if (_cooldowns.TryGetValue(type, out lastPlayed) && now - lastPlayed < rule.CooldownMs)
                {
                    return;
                }

                bool isBusy = now < _activeUntilMs;

                // グローバル最小間隔（直前発話終了後、緊急の interrupt=true と aircraft_changed 以外を抑止）
                int globalCd = Math.Max(0, _cfg.App.GlobalCooldownMs);
                if (!isBusy && globalCd > 0 && !rule.Interrupt && type != "aircraft_changed" && _activeUntilMs > 0 && now < _activeUntilMs + globalCd)
                {
                    return;
                }

                // 発火確率チェック（省略時は 1.0）
                if (rule.Chance < 1.0 && _eventRng.NextDouble() > Math.Max(0.0, rule.Chance))
                {
                    return;
                }

                int priority = rule.Priority;
                if (isBusy)
                {
                    if (rule.Interrupt && priority >= _activePriority)
                    {
                        for (int i = _queue.Count - 1; i >= 0; i--)
                        {
                            if (_queue[i].Priority <= priority) _queue.RemoveAt(i);
                        }
                        PlayNow(type, rule, source);
                        return;
                    }

                    int maxQueue = Math.Max(1, _cfg.App.MaxQueueSize);
                    if (_queue.Count >= maxQueue)
                    {
                        SortQueueDesc();
                        QueuedEvent lowest = _queue[_queue.Count - 1];
                        if (lowest == null || priority <= lowest.Priority) return;
                        _queue.RemoveAt(_queue.Count - 1);
                    }
                    QueuedEvent item = new QueuedEvent();
                    item.Type = type;
                    item.Rule = rule;
                    item.Source = source;
                    item.Priority = priority;
                    item.EnqueuedAtMs = now;
                    _queue.Add(item);
                    SortQueueDesc();
                    ScheduleDrain();
                    return;
                }

                PlayNow(type, rule, source);
            }
        }

        public void SetDetectedVoiceLanguage(string langCode, string source)
        {
            if (string.IsNullOrWhiteSpace(langCode)) return;
            string norm = langCode.Trim().ToLowerInvariant();
            bool shouldSwitchAudio = ConfigLoader.IsAutoLanguage(_cfg.App.Language);
            lock (_sync)
            {
                if (norm != _detectedVoiceLang)
                {
                    _detectedVoiceLang = norm;
                    Logger.Log("[Audio] Detected game voice language: " + norm + " (via " + source + ")");
                }
            }
            if (shouldSwitchAudio)
            {
                _audio.SetActiveLanguage(norm, source);
            }
        }

        public void SetDetectedSubtitleLanguage(string langCode, string source)
        {
            if (string.IsNullOrWhiteSpace(langCode)) return;
            string norm = langCode.Trim().ToLowerInvariant();
            lock (_sync)
            {
                if (norm != _detectedSubtitleLang)
                {
                    _detectedSubtitleLang = norm;
                    Logger.Log("[Subtitles] Detected game subtitle language: " + norm + " (via " + source + ")");
                }
            }
        }

        public bool ShouldPollFlareInput()
        {
            lock (_sync)
            {
                if (_currentExclusion != null || _inSpecialSequence) return false;
                if (_cfg.App.RequireTwoSeater && _currentAircraft == null) return false;
                return _flareBothReloading || _flareCount == 0;
            }
        }

        public void HandleFlareInputPress(string source)
        {
            Dictionary<string, object> ev = new Dictionary<string, object>();
            lock (_sync)
            {
                if (_currentExclusion != null || _inSpecialSequence) return;
                if (_cfg.App.RequireTwoSeater && _currentAircraft == null) return;
                if (_flareCount == 0)
                {
                    ev["type"] = "flare_empty";
                    ev["flare"] = 0;
                    ev["source"] = source;
                }
                else if (_flareBothReloading)
                {
                    ev["type"] = "flare_reloading";
                    ev["flare"] = _flareCount;
                    ev["source"] = source;
                }
                else
                {
                    return;
                }
            }
            HandleEvent(ev, source);
        }

        private void UpdateContext(IDictionary<string, object> ev, string source)
        {
            bool touched = false;
            string missionVal;
            if (JsonHelper.TryGetString(ev, "mission", out missionVal))
            {
                _currentMissionRaw = missionVal;
                touched = true;
            }
            string mapVal;
            if (JsonHelper.TryGetString(ev, "map", out mapVal) || JsonHelper.TryGetString(ev, "level", out mapVal))
            {
                _currentMapRaw = mapVal;
                touched = true;
            }
            bool csVal;
            if (JsonHelper.TryGetBool(ev, "cutscene", out csVal) || JsonHelper.TryGetBool(ev, "in_cutscene", out csVal))
            {
                _inCutscene = csVal;
                touched = true;
            }
            bool wsoVal;
            if (JsonHelper.TryGetBool(ev, "player_is_wso", out wsoVal))
            {
                _playerIsWso = wsoVal;
                touched = true;
            }
            bool ffVal;
            if (JsonHelper.TryGetBool(ev, "free_flight", out ffVal))
            {
                _inFreeFlight = ffVal;
                touched = true;
            }
            string voiceLangVal;
            if (JsonHelper.TryGetString(ev, "voice_lang", out voiceLangVal) && !string.IsNullOrWhiteSpace(voiceLangVal))
            {
                string normVoice = voiceLangVal.Trim().ToLowerInvariant();
                if (normVoice != _detectedVoiceLang)
                {
                    _detectedVoiceLang = normVoice;
                    Logger.Log("[Audio] Detected game voice language: " + normVoice + " (via " + source + ")");
                }
                if (ConfigLoader.IsAutoLanguage(_cfg.App.Language))
                {
                    _audio.SetActiveLanguage(normVoice, source);
                }
            }
            string subLangVal;
            if (JsonHelper.TryGetString(ev, "subtitle_lang", out subLangVal) && !string.IsNullOrWhiteSpace(subLangVal))
            {
                _detectedSubtitleLang = subLangVal.Trim().ToLowerInvariant();
            }

            bool seqVal;
            if (JsonHelper.TryGetBool(ev, "special_sequence", out seqVal))
            {
                bool prevSeq = _inSpecialSequence;
                string prevReason = _specialSequenceReason;
                _inSpecialSequence = seqVal;
                _specialSequenceReason = seqVal ? JsonHelper.GetString(ev, "sequence_reason", "special_sequence") : "";
                if (_inSpecialSequence && !prevSeq)
                {
                    StopPlaybackAndQueue();
                    Logger.Log("[WSO] Paused due to special sequence: " + GetSpecialSequenceLabel() + " (via " + source + ")");
                }
                else if (!_inSpecialSequence && prevSeq)
                {
                    Logger.Log("[WSO] Special sequence ended; resuming normal detection (via " + source + ")");
                }
                else if (_inSpecialSequence && _specialSequenceReason != prevReason)
                {
                    touched = true;
                }
            }

            bool restartVal;
            if (JsonHelper.TryGetBool(ev, "mission_restart", out restartVal) && restartVal)
            {
                StopPlaybackAndQueue();
                _aircraftIntroPlayed = false;
                _pendingAircraftIntro = false;
                _pendingAircraftIntroSource = "";
                _cooldowns.Remove("aircraft_changed");
                string restartReason = JsonHelper.GetString(ev, "restart_reason", "mission_restart");
                Logger.Log("[WSO] Mission restart detected (" + restartReason + "); intro line re-armed (via " + source + ")");
            }

            bool checkpointVal;
            if (JsonHelper.TryGetBool(ev, "checkpoint_restart", out checkpointVal) && checkpointVal)
            {
                double distVal;
                string distTag = JsonHelper.TryGetDouble(ev, "start_dist_m", out distVal)
                    ? (", dist=" + Math.Round(distVal).ToString(CultureInfo.InvariantCulture) + "m")
                    : "";
                Logger.Log("[WSO] Checkpoint restart detected; intro line kept suppressed" + distTag + " (via " + source + ")");
            }

            if (touched)
            {
                MatchRule next = ConfigLoader.MatchExcludedContext(_currentMissionRaw, _currentMapRaw, _inCutscene, _playerIsWso, _inFreeFlight, _cfg.Exclusions);
                string prevId = _currentExclusion != null ? _currentExclusion.Id : null;
                string nextId = next != null ? next.Id : null;
                _currentExclusion = next;

                string nextMapKey = !string.IsNullOrEmpty(_currentMapRaw) ? _currentMapRaw : _currentMissionRaw;
                if (nextId == "non_flight_map")
                {
                    ClearIntroTimer();
                    _inFreeFlight = false;
                    _aircraftIntroPlayed = false;
                    _pendingAircraftIntro = false;
                    _pendingAircraftIntroSource = "";
                    _lastFlightMapKey = "";
                }
                else if (!string.IsNullOrEmpty(nextMapKey) && nextMapKey != _lastFlightMapKey)
                {
                    ClearIntroTimer();
                    _aircraftIntroPlayed = false;
                    _pendingAircraftIntro = false;
                    _pendingAircraftIntroSource = "";
                    _lastFlightMapKey = nextMapKey;
                }

                if (next != null && nextId != prevId)
                {
                    StopPlaybackAndQueue();
                    Logger.Log("[WSO] Paused due to exclusion: " + nextId + " (via " + source + ")");
                }
                else if (next == null && prevId != null)
                {
                    Logger.Log("[WSO] Exclusion cleared; resuming normal detection (via " + source + ")");
                }
            }

            if (CanPlayPendingIntro())
            {
                int delayMs = _cfg.App.AircraftIntroDelayMs;
                if (delayMs <= 0)
                {
                    ClearIntroTimer();
                    PlayPendingIntro(source);
                }
                else if (_introTimer == null)
                {
                    _introTimer = new Timer(OnIntroTimer, source, delayMs, Timeout.Infinite);
                }
            }
            else
            {
                ClearIntroTimer();
            }
        }

        private void OnIntroTimer(object state)
        {
            string fallbackSrc = state as string ?? "timer";
            lock (_sync)
            {
                ClearIntroTimer();
                if (CanPlayPendingIntro())
                {
                    PlayPendingIntro(string.IsNullOrEmpty(_pendingAircraftIntroSource) ? fallbackSrc : _pendingAircraftIntroSource);
                }
            }
        }

        private void UpdateAircraft(string rawName)
        {
            _currentAircraftRaw = rawName;
            AircraftEntry matched = ConfigLoader.MatchTwoSeater(rawName, _cfg.Aircraft);
            string prevId = _currentAircraft != null ? _currentAircraft.Id : null;
            _currentAircraft = matched;

            if (matched != null)
            {
                if (matched.Id != prevId)
                {
                    Logger.Log("[WSO] Two-seater detected: " + matched.Name + " (" + matched.SeatRole + " active) [" + rawName + "]");
                }
            }
            else
            {
                Logger.Log("[WSO] Single-seat / unsupported aircraft; standing by: [" + rawName + "]");
            }
        }

        private void UpdateDialoguePlaying(bool active, long now, string source)
        {
            bool wasActive = now < _dialogueActiveUntilMs;
            if (active)
            {
                int timeoutMs = _cfg.App.DuckingTimeoutMs > 0 ? _cfg.App.DuckingTimeoutMs : 15000;
                _dialogueActiveUntilMs = now + timeoutMs;
            }
            else
            {
                _dialogueActiveUntilMs = 0;
            }
            if (active && _cfg.App.DuckingEnabled && now < _activeUntilMs && !(_cfg.App.DuckingSkipInterrupt && _activeInterrupt))
            {
                if (_audio.LatchDuckVoice(_cfg.App.DuckingMultiplier, _cfg.App.DuckingFadeDownMs))
                {
                    Logger.Log(string.Format(
                        CultureInfo.InvariantCulture,
                        "[WSO] Latched ducking on active voice ({0}% / {1}ms fade)",
                        Math.Round(_cfg.App.DuckingMultiplier * 100.0),
                        Math.Max(0, _cfg.App.DuckingFadeDownMs)));
                }
            }
            if (active != wasActive)
            {
                Logger.Log("[WSO] Game dialogue state: " + (active ? "active (ducking)" : "ended (normal volume for next line)") + " (via " + source + ")");
            }
        }

        private double ResolveDucking(EventRule rule, long now, out bool ducked)
        {
            ducked = false;
            if (!_cfg.App.DuckingEnabled) return 1.0;
            if (now >= _dialogueActiveUntilMs) return 1.0;
            if (_cfg.App.DuckingSkipInterrupt && rule.Interrupt) return 1.0;
            double scale = Math.Max(0.0, Math.Min(1.0, _cfg.App.DuckingMultiplier));
            ducked = scale < 0.999;
            return scale;
        }

        private bool IsIntroSuppressed()
        {
            return ConfigLoader.MatchIntroSuppressed(_currentMissionRaw, _currentMapRaw, _cfg.Exclusions) != null;
        }

        private string GetSpecialSequenceLabel()
        {
            if (_specialSequenceReason == "takeoff") return "takeoff";
            if (_specialSequenceReason == "landing") return "landing";
            return "refuel / non-combat";
        }

        private bool CanPlayPendingIntro()
        {
            return _currentExclusion == null &&
                   _pendingAircraftIntro &&
                   !_aircraftIntroPlayed &&
                   !IsIntroSuppressed() &&
                   (!_inSpecialSequence || _specialSequenceReason == "takeoff") &&
                   (!_cfg.App.RequireTwoSeater || _currentAircraft != null);
        }

        private void PlayPendingIntro(string source)
        {
            EventRule rule;
            _pendingAircraftIntro = false;
            _pendingAircraftIntroSource = "";
            if (!_cfg.Events.TryGetValue("aircraft_changed", out rule) || !rule.Enabled) return;
            PlayNow("aircraft_changed", rule, source);
        }

        private void PlayNow(string type, EventRule rule, string source)
        {
            long now = NowMs();
            bool ducked;
            double scale = ResolveDucking(rule, now, out ducked);
            string clipLabel;
            int durationMs;
            string playedLang;
            bool isSample;
            bool isSynthetic;
            if (!_audio.TryPlayEvent(type, rule.Interrupt, scale, out clipLabel, out durationMs, out playedLang, out isSample, out isSynthetic))
            {
                return;
            }

            _cooldowns[type] = now;
            if (type == "aircraft_changed")
            {
                _aircraftIntroPlayed = true;
                _pendingAircraftIntro = false;
                _pendingAircraftIntroSource = "";
            }
            _activePriority = rule.Priority;
            _activeInterrupt = rule.Interrupt;
            _activeUntilMs = now + (durationMs > 0 ? durationMs : 1200);

            string acLabel = _currentAircraft != null ? (_currentAircraft.Name + "/" + _currentAircraft.SeatRole) : "WSO";
            string duckLabel = ducked ? (", ducked " + Math.Round(scale * 100.0).ToString(CultureInfo.InvariantCulture) + "%") : "";
            string langTag = isSynthetic
                ? (" [" + playedLang + "/synthetic-beep]")
                : (isSample ? (" [" + playedLang + "/sample]") : (" [" + playedLang + "]"));
            Logger.Log("[" + acLabel + "] " + type + " -> " + clipLabel + langTag + " (" + durationMs + "ms" + duckLabel + ", via " + source + ")");

            if (_overlay != null)
            {
                string activeSubLang;
                SubtitlesConfig activeSubs = ResolveActiveSubtitles(out activeSubLang);
                string subText = activeSubs.ResolveText(type, clipLabel);
                if (isSample && !string.IsNullOrEmpty(activeSubLang))
                {
                    SubtitlesConfig sampleSubs;
                    if (_cfg.SampleSubtitlesByLang.TryGetValue(activeSubLang, out sampleSubs))
                    {
                        // 本番字幕 JSON（subtitles/<lang>.json）に個別クリップ定義がない場合、サンプル字幕を優先
                        string clipText;
                        if (activeSubs == sampleSubs ||
                            string.IsNullOrEmpty(clipLabel) ||
                            !activeSubs.Clips.TryGetValue(clipLabel.Replace('\\', '/'), out clipText))
                        {
                            string sampleText = sampleSubs.ResolveText(type, clipLabel);
                            if (!string.IsNullOrEmpty(sampleText))
                            {
                                subText = sampleText;
                            }
                        }
                    }
                }
                if (!string.IsNullOrEmpty(subText))
                {
                    string seatRole = _currentAircraft != null ? _currentAircraft.SeatRole : "WSO";
                    _overlay.ShowSubtitle(activeSubs.ResolveSpeaker(seatRole), subText, durationMs > 0 ? durationMs : 1500);
                }
            }

            ScheduleDrain();
        }

        private SubtitlesConfig ResolveActiveSubtitles(out string resolvedLang)
        {
            string wanted = _cfg.App.SubtitleLanguage;
            string effectiveVoice = ConfigLoader.IsAutoLanguage(_cfg.App.Language)
                ? (!string.IsNullOrEmpty(_detectedVoiceLang) ? _detectedVoiceLang : _audio.ActiveLanguage)
                : _cfg.App.Language;
            if (string.IsNullOrWhiteSpace(wanted))
            {
                wanted = effectiveVoice;
            }
            else if (ConfigLoader.IsAutoLanguage(wanted))
            {
                wanted = !string.IsNullOrEmpty(_detectedSubtitleLang) ? _detectedSubtitleLang : effectiveVoice;
            }
            resolvedLang = string.IsNullOrWhiteSpace(wanted) ? "ja" : wanted.Trim();
            SubtitlesConfig found;
            if (ConfigLoader.TryGetSubtitlesForLang(_cfg, resolvedLang, out found))
            {
                return found;
            }
            // 未翻訳の多言語字幕は英語（subtitles/en.json -> subtitles/sample/en.json）へフォールバック
            if (!resolvedLang.Equals("en", StringComparison.OrdinalIgnoreCase) &&
                ConfigLoader.TryGetSubtitlesForLang(_cfg, "en", out found))
            {
                resolvedLang = "en";
                return found;
            }
            if (ConfigLoader.TryGetSubtitlesForLang(_cfg, "ja", out found))
            {
                resolvedLang = "ja";
                return found;
            }
            return _cfg.Subtitles;
        }

        private void SortQueueDesc()
        {
            _queue.Sort(delegate (QueuedEvent a, QueuedEvent b)
            {
                return b.Priority.CompareTo(a.Priority);
            });
        }

        private void ScheduleDrain()
        {
            ClearDrainTimer();
            if (_queue.Count == 0) return;
            int delay = (int)Math.Max(10, _activeUntilMs - NowMs() + 25);
            _drainTimer = new Timer(OnDrainTimer, null, delay, Timeout.Infinite);
        }

        private void OnDrainTimer(object state)
        {
            lock (_sync)
            {
                ClearDrainTimer();
                if (_queue.Count == 0) return;
                QueuedEvent next = _queue[0];
                _queue.RemoveAt(0);
                if (NowMs() - next.EnqueuedAtMs > 6000)
                {
                    ScheduleDrain();
                    return;
                }
                if (_currentExclusion != null || _inSpecialSequence) return;
                PlayNow(next.Type, next.Rule, next.Source);
            }
        }

        private void StopPlaybackAndQueue()
        {
            ClearDrainTimer();
            ClearIntroTimer();
            _queue.Clear();
            _activePriority = -1;
            _activeInterrupt = false;
            _activeUntilMs = 0;
            _audio.StopAll();
            if (_overlay != null)
            {
                _overlay.HideImmediate();
            }
        }

        private void ClearDrainTimer()
        {
            if (_drainTimer != null)
            {
                _drainTimer.Dispose();
                _drainTimer = null;
            }
        }

        private void ClearIntroTimer()
        {
            if (_introTimer != null)
            {
                _introTimer.Dispose();
                _introTimer = null;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                StopPlaybackAndQueue();
            }
        }
    }
}

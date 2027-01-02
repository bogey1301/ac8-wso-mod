// 言語別音声バンク管理・サンプルフォールバック・PTT ビープ再生エンジン
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace AC8WsoCompanion
{
    internal sealed class LanguageAudioBank
    {
        public string Language;
        public WavClip PttIn;
        public WavClip PttOut;
        public Dictionary<string, List<WavClip>> ClipsByEvent = new Dictionary<string, List<WavClip>>(StringComparer.Ordinal);
        public Dictionary<string, bool> EventIsSample = new Dictionary<string, bool>(StringComparer.Ordinal);
        public Dictionary<string, bool> EventIsSynthetic = new Dictionary<string, bool>(StringComparer.Ordinal);
        public int RealCount;
        public int SampleCount;
        public int SyntheticCount;
    }

    internal sealed class AudioEngine : IDisposable
    {
        private readonly FullConfig _cfg;
        private readonly bool _mute;
        private readonly Dictionary<string, LanguageAudioBank> _banks = new Dictionary<string, LanguageAudioBank>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _lastClipId = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Random _rng = new Random();
        private readonly VoiceSlot _voiceSlot = new VoiceSlot();
        private readonly VoiceSlot _sfxSlot1 = new VoiceSlot();
        private readonly VoiceSlot _sfxSlot2 = new VoiceSlot();
        private string _activeLang = "ja";
        private int _playSeq;
        private Timer _pttInTimer;
        private Timer _pttOutTimer;
        private float _currentPttVol;
        private readonly object _sync = new object();

        public string ActiveLanguage
        {
            get
            {
                lock (_sync)
                {
                    return _activeLang;
                }
            }
        }

        public AudioEngine(FullConfig cfg, bool mute)
        {
            _cfg = cfg;
            _mute = mute;
            _activeLang = ConfigLoader.NormalizeLanguageSetting(cfg.App.Language, "ja");
        }

        private void ClearPttTimers()
        {
            if (_pttInTimer != null)
            {
                _pttInTimer.Dispose();
                _pttInTimer = null;
            }
            if (_pttOutTimer != null)
            {
                _pttOutTimer.Dispose();
                _pttOutTimer = null;
            }
        }

        private VoiceSlot PickSfxSlot()
        {
            return _sfxSlot1.IsDone() ? _sfxSlot1 : (_sfxSlot2.IsDone() ? _sfxSlot2 : _sfxSlot1);
        }

        public int LoadAll()
        {
            lock (_sync)
            {
                _banks.Clear();
                // 音声言語は公式対応の ja / en を基本とし、明示指定された言語のみ追加ロードする
                List<string> langsToLoad = new List<string>();
                AddUniqueLang(langsToLoad, "ja");
                AddUniqueLang(langsToLoad, "en");
                AddUniqueLang(langsToLoad, _activeLang);

                int totalLoaded = 0;
                for (int i = 0; i < langsToLoad.Count; i++)
                {
                    LanguageAudioBank bank = LoadLanguageBank(langsToLoad[i]);
                    _banks[bank.Language] = bank;
                    totalLoaded += bank.RealCount + bank.SampleCount + bank.SyntheticCount;
                }

                Logger.Log(string.Format(
                    CultureInfo.InvariantCulture,
                    "[Audio] Active voice language: {0} (configured={1}, radioEffect={2}, mute={3})",
                    _activeLang,
                    _cfg.App.Language,
                    _cfg.App.RadioEnabled ? "ON" : "OFF",
                    _mute ? "ON" : "OFF"));
                return totalLoaded;
            }
        }

        public void SetActiveLanguage(string langCode, string source)
        {
            if (string.IsNullOrWhiteSpace(langCode)) return;
            string norm = langCode.Trim().ToLowerInvariant();
            lock (_sync)
            {
                if (!_banks.ContainsKey(norm))
                {
                    LanguageAudioBank bank = LoadLanguageBank(norm);
                    _banks[bank.Language] = bank;
                }
                if (!string.Equals(_activeLang, norm, StringComparison.OrdinalIgnoreCase))
                {
                    string prev = _activeLang;
                    _activeLang = norm;
                    Logger.Log("[Audio] Active voice language switched: " + prev + " -> " + norm + " (via " + source + ")");
                }
            }
        }

        private static void AddUniqueLang(List<string> list, string lang)
        {
            if (string.IsNullOrWhiteSpace(lang)) return;
            string norm = lang.Trim().ToLowerInvariant();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], norm, StringComparison.OrdinalIgnoreCase)) return;
            }
            list.Add(norm);
        }

        private LanguageAudioBank LoadLanguageBank(string lang)
        {
            LanguageAudioBank bank = new LanguageAudioBank();
            bank.Language = lang;

            string audioBase = Path.Combine(_cfg.BaseDir, "audio");
            string audioRoot = Path.Combine(audioBase, lang);
            string sampleRoot = Path.Combine(audioBase, "sample", lang);
            string jaRoot = Path.Combine(audioBase, "ja");

            if (_cfg.App.PttBeep)
            {
                List<string> pttInCandidates = new List<string>();
                AddVoicePackSfxCandidates(pttInCandidates, lang, "ptt_in.wav");
                pttInCandidates.Add(Path.Combine(audioRoot, "sfx", "ptt_in.wav"));
                pttInCandidates.Add(Path.Combine(sampleRoot, "sfx", "ptt_in.wav"));
                pttInCandidates.Add(Path.Combine(jaRoot, "sfx", "ptt_in.wav"));
                bank.PttIn = LoadFirstAvailableSfx("sfx:ptt_in", "sfx/ptt_in.wav", pttInCandidates.ToArray());
            }
            if (_cfg.App.PttBeep && _cfg.App.PttOutEnabled)
            {
                List<string> pttOutCandidates = new List<string>();
                AddVoicePackSfxCandidates(pttOutCandidates, lang, "ptt_out.wav");
                pttOutCandidates.Add(Path.Combine(audioRoot, "sfx", "ptt_out.wav"));
                pttOutCandidates.Add(Path.Combine(sampleRoot, "sfx", "ptt_out.wav"));
                pttOutCandidates.Add(Path.Combine(jaRoot, "sfx", "ptt_out.wav"));
                bank.PttOut = LoadFirstAvailableSfx("sfx:ptt_out", "sfx/ptt_out.wav", pttOutCandidates.ToArray());
            }

            Dictionary<string, int> packEventCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, EventRule> kv in _cfg.Events)
            {
                string folderName = string.IsNullOrEmpty(kv.Value.Folder) ? kv.Key : kv.Value.Folder;

                // 優先順①: 有効なボイスパック（上位パックから順に探索、1 件以上あるパックを採用）
                List<WavClip> packClips = null;
                VoicePackEntry matchedPack = null;
                for (int p = 0; p < _cfg.VoicePacks.Count; p++)
                {
                    VoicePackEntry pack = _cfg.VoicePacks[p];
                    string packFolder = Path.Combine(pack.RootPath, "audio", lang, folderName);
                    List<WavClip> found = LoadWavFolder(kv.Key, folderName, packFolder);
                    if (found.Count > 0)
                    {
                        packClips = found;
                        matchedPack = pack;
                        break;
                    }
                }
                if (packClips != null)
                {
                    bank.ClipsByEvent[kv.Key] = packClips;
                    bank.EventIsSample[kv.Key] = false;
                    bank.EventIsSynthetic[kv.Key] = false;
                    bank.RealCount += packClips.Count;
                    int prevCount;
                    packEventCounts.TryGetValue(matchedPack.Name, out prevCount);
                    packEventCounts[matchedPack.Name] = prevCount + 1;
                    continue;
                }

                // 優先順②: Core 本体
                string primaryFolder = Path.Combine(audioRoot, folderName);
                List<WavClip> clips = LoadWavFolder(kv.Key, folderName, primaryFolder);
                if (clips.Count > 0)
                {
                    bank.ClipsByEvent[kv.Key] = clips;
                    bank.EventIsSample[kv.Key] = false;
                    bank.EventIsSynthetic[kv.Key] = false;
                    bank.RealCount += clips.Count;
                    continue;
                }

                // 未配置時フォールバック①: audio/sample/<lang>/<folder>/ のサンプルビープ WAV
                string sampleFolder = Path.Combine(sampleRoot, folderName);
                List<WavClip> sampleClips = LoadWavFolder(kv.Key, folderName, sampleFolder);
                if (sampleClips.Count > 0)
                {
                    bank.ClipsByEvent[kv.Key] = sampleClips;
                    bank.EventIsSample[kv.Key] = true;
                    bank.EventIsSynthetic[kv.Key] = false;
                    bank.SampleCount += sampleClips.Count;
                    continue;
                }

                // 未配置時フォールバック②: サンプル WAV すら無い場合はメモリ生成のダミービープ音
                WavClip synth = WavDsp.CreateSyntheticBeepClip(kv.Key, _cfg.App.RadioEnabled, _cfg.App);
                bank.ClipsByEvent[kv.Key] = new List<WavClip> { synth };
                bank.EventIsSample[kv.Key] = true;
                bank.EventIsSynthetic[kv.Key] = true;
                bank.SyntheticCount++;
            }

            if (packEventCounts.Count > 0)
            {
                List<string> summary = new List<string>();
                foreach (KeyValuePair<string, int> kv in packEventCounts)
                {
                    summary.Add(kv.Key + "=" + kv.Value + " events");
                }
                Logger.Log("[Audio] Voice pack overrides (lang=" + lang + "): " + string.Join(", ", summary.ToArray()));
            }

            Logger.Log(string.Format(
                CultureInfo.InvariantCulture,
                "[Audio] Preloaded lang={0}: real={1}, sampleFallback={2}, syntheticFallback={3}",
                lang,
                bank.RealCount,
                bank.SampleCount,
                bank.SyntheticCount));
            return bank;
        }

        private void AddVoicePackSfxCandidates(List<string> candidates, string lang, string fileName)
        {
            for (int p = 0; p < _cfg.VoicePacks.Count; p++)
            {
                candidates.Add(Path.Combine(_cfg.VoicePacks[p].RootPath, "audio", lang, "sfx", fileName));
            }
        }

        private WavClip LoadFirstAvailableSfx(string id, string label, string[] candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                string path = candidates[i];
                if (!File.Exists(path)) continue;
                try
                {
                    WavClip clip = WavDsp.LoadClip(id, label, path, false, _cfg.App);
                    if (IsFromAnyVoicePack(path))
                    {
                        Logger.Log("[Audio] Loaded SFX " + label + " from voice pack: " + path);
                    }
                    return clip;
                }
                catch (Exception ex)
                {
                    Logger.Log("[Audio] Skipping SFX (" + path + "): " + ex.Message);
                }
            }
            return null;
        }

        private bool IsFromAnyVoicePack(string fullPath)
        {
            for (int p = 0; p < _cfg.VoicePacks.Count; p++)
            {
                string root = _cfg.VoicePacks[p].RootPath;
                if (!string.IsNullOrEmpty(root) && fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private List<WavClip> LoadWavFolder(string eventKey, string folderName, string folderPath)
        {
            List<WavClip> clips = new List<WavClip>();
            if (!Directory.Exists(folderPath)) return clips;

            string[] files = Directory.GetFiles(folderPath, "*.wav");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                string fileName = Path.GetFileName(files[i]);
                string clipId = eventKey + ":" + fileName;
                try
                {
                    WavClip clip = WavDsp.LoadClip(clipId, folderName + "/" + fileName, files[i], _cfg.App.RadioEnabled, _cfg.App);
                    clips.Add(clip);
                }
                catch (Exception ex)
                {
                    Logger.Log("[Audio] Skipping WAV: " + files[i] + " (" + ex.Message + ")");
                }
            }
            return clips;
        }

        public bool TryPlayEvent(
            string eventType,
            bool interrupt,
            double volumeScale,
            out string clipLabel,
            out int durationMs,
            out string playedLang,
            out bool isSample,
            out bool isSynthetic)
        {
            clipLabel = "";
            durationMs = 0;
            playedLang = _activeLang;
            isSample = false;
            isSynthetic = false;
            lock (_sync)
            {
                LanguageAudioBank bank;
                if (!_banks.TryGetValue(_activeLang, out bank) && !_banks.TryGetValue("ja", out bank))
                {
                    return false;
                }
                playedLang = bank.Language;

                List<WavClip> clips;
                if (!bank.ClipsByEvent.TryGetValue(eventType, out clips) || clips.Count == 0)
                {
                    return false;
                }
                bank.EventIsSample.TryGetValue(eventType, out isSample);
                bank.EventIsSynthetic.TryGetValue(eventType, out isSynthetic);

                if (!interrupt && !_voiceSlot.IsDone())
                {
                    return false;
                }

                WavClip clip = PickClip(bank.Language + ":" + eventType, clips);
                clipLabel = clip.Label;

                WavClip pttIn = bank.PttIn;
                WavClip pttOut = bank.PttOut;
                int pttInGapMs = Math.Max(0, _cfg.App.PttInGapMs);
                int pttOutGapMs = Math.Max(0, _cfg.App.PttOutGapMs);
                int pttInWaitMs = pttIn != null ? (pttIn.DurationMs + pttInGapMs) : 0;
                bool usePttOut = (pttOut != null && _cfg.App.PttOutEnabled);
                int pttOutTailMs = usePttOut ? (pttOutGapMs + pttOut.DurationMs) : 0;
                durationMs = pttInWaitMs + clip.DurationMs + pttOutTailMs;

                if (_mute)
                {
                    return true;
                }

                int mySeq = ++_playSeq;
                ClearPttTimers();

                double master = _cfg.App.MasterVolume;
                double clampedScale = Math.Max(0.0, Math.Min(1.5, volumeScale));
                float voiceVol = (float)(master * clampedScale);
                double pttBase = _cfg.App.PttVolume * master;
                _currentPttVol = (float)(_cfg.App.DuckingPttFollows ? pttBase * clampedScale : pttBase);

                if (pttIn != null)
                {
                    PickSfxSlot().Play(pttIn, _currentPttVol);
                    if (interrupt && pttInWaitMs > 0)
                    {
                        _voiceSlot.StopAndReset();
                    }
                }

                if (pttInWaitMs > 0)
                {
                    _pttInTimer = new Timer(delegate
                    {
                        lock (_sync)
                        {
                            if (mySeq != _playSeq) return;
                            _pttInTimer = null;
                            if (_voiceSlot.PlayStream(clip, voiceVol) && usePttOut)
                            {
                                SchedulePttOutLocked(mySeq, pttOut, clip.DurationMs + pttOutGapMs);
                            }
                        }
                    }, null, pttInWaitMs, Timeout.Infinite);
                    return true;
                }

                bool started = _voiceSlot.PlayStream(clip, voiceVol);
                if (started && usePttOut)
                {
                    SchedulePttOutLocked(mySeq, pttOut, clip.DurationMs + pttOutGapMs);
                }
                return started;
            }
        }

        private void SchedulePttOutLocked(int mySeq, WavClip pttOut, int delayMs)
        {
            int safeDelay = Math.Max(0, delayMs);
            _pttOutTimer = new Timer(delegate
            {
                lock (_sync)
                {
                    if (mySeq != _playSeq) return;
                    _pttOutTimer = null;
                    if (pttOut != null)
                    {
                        PickSfxSlot().Play(pttOut, _currentPttVol);
                    }
                }
            }, null, safeDelay, Timeout.Infinite);
        }

        public bool LatchDuckVoice(double volumeMultiplier, int fadeDownMs)
        {
            lock (_sync)
            {
                if (_mute) return false;
                double clampedScale = Math.Max(0.0, Math.Min(1.0, volumeMultiplier));
                double targetVol = _cfg.App.MasterVolume * clampedScale;
                if (_cfg.App.DuckingPttFollows)
                {
                    _currentPttVol = (float)(_cfg.App.PttVolume * targetVol);
                }
                return _voiceSlot.LatchDuckDown(targetVol, fadeDownMs);
            }
        }

        public void StopAll()
        {
            lock (_sync)
            {
                _playSeq++;
                ClearPttTimers();
                _voiceSlot.StopAndReset();
                _sfxSlot1.StopAndReset();
                _sfxSlot2.StopAndReset();
            }
        }

        private WavClip PickClip(string eventType, List<WavClip> clips)
        {
            if (clips.Count == 1) return clips[0];
            string prevId = null;
            _lastClipId.TryGetValue(eventType, out prevId);

            List<WavClip> pool = clips;
            if (_cfg.App.AvoidImmediateRepeat && !string.IsNullOrEmpty(prevId))
            {
                List<WavClip> filtered = new List<WavClip>();
                for (int i = 0; i < clips.Count; i++)
                {
                    if (clips[i].Id != prevId) filtered.Add(clips[i]);
                }
                if (filtered.Count > 0) pool = filtered;
            }

            WavClip chosen = pool[_rng.Next(pool.Count)];
            _lastClipId[eventType] = chosen.Id;
            return chosen;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _playSeq++;
                ClearPttTimers();
            }
            _voiceSlot.Dispose();
            _sfxSlot1.Dispose();
            _sfxSlot2.Dispose();
        }
    }
}

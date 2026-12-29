// WAV 読込・航空無線 DSP・waveOut ストリーミング再生・PTT ビープ管理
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
    internal sealed class WavClip
    {
        public string Id;
        public string Label;
        public short AudioFormat;
        public short Channels;
        public int SampleRate;
        public short BitsPerSample;
        public byte[] PcmBytes;
        public int DurationMs;
    }

    internal static class WavDsp
    {
        public static WavClip LoadClip(string id, string label, string filePath, bool applyRadio, AppConfig cfg)
        {
            byte[] bytes = File.ReadAllBytes(filePath);
            if (bytes.Length < 44)
            {
                throw new InvalidDataException("WAV file is too small");
            }
            if (Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF" ||
                Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE")
            {
                throw new InvalidDataException("Not a RIFF/WAVE file");
            }

            short format = 0;
            short channels = 0;
            int sampleRate = 0;
            short bitsPerSample = 0;
            int dataStart = -1;
            int dataSize = 0;

            int offset = 12;
            while (offset + 8 <= bytes.Length)
            {
                string chunkId = Encoding.ASCII.GetString(bytes, offset, 4);
                int chunkSize = BitConverter.ToInt32(bytes, offset + 4);
                int body = offset + 8;
                if (chunkSize < 0 || body + chunkSize > bytes.Length) break;

                if (chunkId == "fmt " && chunkSize >= 16)
                {
                    format = BitConverter.ToInt16(bytes, body);
                    channels = BitConverter.ToInt16(bytes, body + 2);
                    sampleRate = BitConverter.ToInt32(bytes, body + 4);
                    bitsPerSample = BitConverter.ToInt16(bytes, body + 14);
                }
                else if (chunkId == "data")
                {
                    dataStart = body;
                    dataSize = chunkSize;
                }
                offset = body + chunkSize + (chunkSize & 1);
            }

            if (format != 1 || bitsPerSample != 16 || dataStart < 0 || channels <= 0 || sampleRate <= 0)
            {
                throw new InvalidDataException("Only PCM 16-bit WAV is supported");
            }

            int frameCount = dataSize / (channels * 2);
            byte[] pcmOut;
            short outChannels = channels;

            if (applyRadio)
            {
                float[] mono = new float[frameCount];
                for (int i = 0; i < frameCount; i++)
                {
                    float sum = 0f;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        int pos = dataStart + (i * channels + ch) * 2;
                        short sample = (short)(bytes[pos] | (bytes[pos + 1] << 8));
                        sum += sample / 32768f;
                    }
                    mono[i] = sum / channels;
                }

                float[] filtered = ApplyRadioFilter(mono, sampleRate, cfg.HighPassHz, cfg.LowPassHz, cfg.Drive, cfg.NoiseLevel);
                pcmOut = new byte[filtered.Length * 2];
                for (int i = 0; i < filtered.Length; i++)
                {
                    float s = filtered[i];
                    if (s > 1f) s = 1f;
                    if (s < -1f) s = -1f;
                    int val = s < 0f ? (int)Math.Round(s * 32768f) : (int)Math.Round(s * 32767f);
                    if (val > 32767) val = 32767;
                    if (val < -32768) val = -32768;
                    short s16 = (short)val;
                    pcmOut[i * 2] = (byte)(s16 & 0xFF);
                    pcmOut[i * 2 + 1] = (byte)((s16 >> 8) & 0xFF);
                }
                outChannels = 1;
            }
            else
            {
                pcmOut = new byte[dataSize];
                Buffer.BlockCopy(bytes, dataStart, pcmOut, 0, dataSize);
            }

            WavClip clip = new WavClip();
            clip.Id = id;
            clip.Label = label;
            clip.AudioFormat = 1;
            clip.Channels = outChannels;
            clip.SampleRate = sampleRate;
            clip.BitsPerSample = 16;
            clip.PcmBytes = pcmOut;
            clip.DurationMs = Math.Max(1, (int)Math.Round((double)frameCount / sampleRate * 1000.0));
            return clip;
        }

        private static float[] ApplyRadioFilter(float[] input, int sampleRate, double highPassHz, double lowPassHz, double drive, double noiseLevel)
        {
            float[] output = new float[input.Length];
            double dt = 1.0 / sampleRate;
            double rcHp = 1.0 / (2.0 * Math.PI * highPassHz);
            double alphaHp = rcHp / (rcHp + dt);
            double rcLp = 1.0 / (2.0 * Math.PI * lowPassHz);
            double alphaLp = dt / (rcLp + dt);
            double norm = Math.Tanh(Math.Max(0.5, drive));

            uint seed = 0x12345678u;
            double prevX = 0.0;
            double prevHp = 0.0;
            double prevLp = 0.0;
            int fadeLen = Math.Min((int)Math.Floor(sampleRate * 0.008), input.Length / 4);

            for (int i = 0; i < input.Length; i++)
            {
                double x = input[i];
                double hp = alphaHp * (prevHp + x - prevX);
                prevX = x;
                prevHp = hp;

                double lp = prevLp + alphaLp * (hp - prevLp);
                prevLp = lp;

                double sat = Math.Tanh(lp * drive) / norm;
                seed = unchecked(1664525u * seed + 1013904223u);
                double noise = ((double)seed / 4294967295.0 * 2.0 - 1.0) * noiseLevel;

                double env = 1.0;
                if (fadeLen > 0)
                {
                    if (i < fadeLen) env = (double)i / fadeLen;
                    else if (i >= input.Length - fadeLen) env = (double)(input.Length - 1 - i) / fadeLen;
                }

                double mixed = (sat + noise) * env;
                if (mixed > 1.0) mixed = 1.0;
                if (mixed < -1.0) mixed = -1.0;
                output[i] = (float)mixed;
            }
            return output;
        }
    }

    internal sealed class VoiceSlot : IDisposable
    {
        private const int StreamBufferCount = 3;

        private sealed class StreamBuf
        {
            public byte[] Data;
            public GCHandle DataHandle;
            public WaveHeader Header;
            public GCHandle HeaderHandle;
            public bool InFlight;
        }

        private IntPtr _hWaveOut = IntPtr.Zero;
        private int _sampleRate;
        private short _channels;
        private short _bitsPerSample;
        private readonly object _sync = new object();

        // ワンショット再生用
        private GCHandle _pcmHandle;
        private GCHandle _headerHandle;
        private WaveHeader _header;
        private bool _isPlaying;

        // ストリーミング再生（ラッチ式リアルタイム・フェードダウン）用
        private bool _isStreaming;
        private bool _disposed;
        private int _generation;
        private WavClip _streamClip;
        private int _streamBytePos;
        private int _streamChunkBytes;
        private double _currentGain;
        private double _targetGain;
        private double _fadeStepDownPerFrame;
        private StreamBuf[] _streamBufs;
        private Thread _streamThread;

        public bool IsDone()
        {
            lock (_sync)
            {
                if (_isStreaming)
                {
                    return false;
                }
                if (!_isPlaying || !_headerHandle.IsAllocated) return true;
                if ((_header.dwFlags & NativeMethods.WHDR_DONE) != 0)
                {
                    ReleaseOneShotHeader();
                    _isPlaying = false;
                    return true;
                }
                return false;
            }
        }

        /// <summary>
        /// 再生中の音声を、指定音量までなめらかにフェードダウンします。
        /// ラッチ式のため、現在の目標音量より高い値では上げません。
        /// </summary>
        public bool LatchDuckDown(double newVolume, int fadeDownMs)
        {
            lock (_sync)
            {
                if (!_isStreaming || _streamClip == null) return false;
                double clamped = ClampVolume(newVolume);
                if (clamped >= _targetGain - 0.0001) return false;
                _targetGain = clamped;
                if (fadeDownMs > 0 && _streamClip.SampleRate > 0)
                {
                    double delta = Math.Max(0.01, _currentGain - clamped);
                    double frames = Math.Max(1.0, _streamClip.SampleRate * (fadeDownMs / 1000.0));
                    _fadeStepDownPerFrame = delta / frames;
                }
                else
                {
                    _fadeStepDownPerFrame = 1.0;
                }
                return true;
            }
        }

        public bool Play(WavClip clip, float volume)
        {
            lock (_sync)
            {
                StopInternal();
                if (!EnsureOpen(clip)) return false;

                byte[] buffer = ApplyVolume16Bit(clip.PcmBytes, clip.BitsPerSample, volume);
                _pcmHandle = GCHandle.Alloc(buffer, GCHandleType.Pinned);

                _header = new WaveHeader();
                _header.lpData = _pcmHandle.AddrOfPinnedObject();
                _header.dwBufferLength = (uint)buffer.Length;
                _header.dwFlags = 0;
                _header.dwLoops = 0;

                _headerHandle = GCHandle.Alloc(_header, GCHandleType.Pinned);
                IntPtr pHdr = _headerHandle.AddrOfPinnedObject();
                uint hdrSize = (uint)Marshal.SizeOf(typeof(WaveHeader));

                if (NativeMethods.waveOutPrepareHeader(_hWaveOut, pHdr, hdrSize) != 0)
                {
                    ReleaseOneShotHeader();
                    return false;
                }
                if (NativeMethods.waveOutWrite(_hWaveOut, pHdr, hdrSize) != 0)
                {
                    ReleaseOneShotHeader();
                    return false;
                }

                _isPlaying = true;
                return true;
            }
        }

        public bool PlayStream(WavClip clip, double initialVolume)
        {
            lock (_sync)
            {
                if (_disposed || clip == null || clip.PcmBytes == null || clip.PcmBytes.Length == 0)
                {
                    return false;
                }
                if (clip.BitsPerSample != 16 || clip.Channels <= 0 || clip.SampleRate <= 0)
                {
                    return Play(clip, (float)initialVolume);
                }

                StopInternal();
                if (!EnsureOpen(clip)) return false;

                int blockAlign = clip.Channels * 2;
                int chunkFrames = Math.Max(256, clip.SampleRate / 40); // 約 25ms
                _streamChunkBytes = chunkFrames * blockAlign;
                _streamClip = clip;
                _streamBytePos = 0;
                _currentGain = ClampVolume(initialVolume);
                _targetGain = _currentGain;
                _fadeStepDownPerFrame = 0.0;
                _isStreaming = true;
                _generation++;
                int myGen = _generation;

                _streamBufs = new StreamBuf[StreamBufferCount];
                for (int i = 0; i < StreamBufferCount; i++)
                {
                    StreamBuf sb = new StreamBuf();
                    sb.Data = new byte[_streamChunkBytes];
                    sb.DataHandle = GCHandle.Alloc(sb.Data, GCHandleType.Pinned);
                    sb.Header = new WaveHeader();
                    sb.Header.lpData = sb.DataHandle.AddrOfPinnedObject();
                    sb.Header.dwBufferLength = 0;
                    sb.Header.dwFlags = 0;
                    sb.Header.dwLoops = 0;
                    sb.HeaderHandle = GCHandle.Alloc(sb.Header, GCHandleType.Pinned);
                    sb.InFlight = false;
                    _streamBufs[i] = sb;
                }

                // 初回チャンクを即時投入して低遅延スタート
                int submitted = 0;
                for (int i = 0; i < StreamBufferCount; i++)
                {
                    if (FillAndWriteChunk(_streamBufs[i])) submitted++;
                    else break;
                }

                if (submitted == 0)
                {
                    ReleaseStreamBuffers();
                    _isStreaming = false;
                    _streamClip = null;
                    return false;
                }

                _streamThread = new Thread(delegate () { StreamLoop(myGen); });
                _streamThread.IsBackground = true;
                _streamThread.Start();
                return true;
            }
        }

        private void StreamLoop(int myGen)
        {
            while (true)
            {
                Thread.Sleep(5);
                lock (_sync)
                {
                    if (_disposed || !_isStreaming || _generation != myGen || _streamBufs == null)
                    {
                        return;
                    }

                    bool anyInFlight = false;
                    for (int i = 0; i < _streamBufs.Length; i++)
                    {
                        StreamBuf sb = _streamBufs[i];
                        if (!sb.InFlight) continue;

                        if ((sb.Header.dwFlags & NativeMethods.WHDR_DONE) != 0)
                        {
                            UnprepareStreamBuf(sb);
                            sb.InFlight = false;
                            if (_streamBytePos < _streamClip.PcmBytes.Length)
                            {
                                if (FillAndWriteChunk(sb))
                                {
                                    anyInFlight = true;
                                }
                            }
                        }
                        else
                        {
                            anyInFlight = true;
                        }
                    }

                    if (!anyInFlight && _streamBytePos >= _streamClip.PcmBytes.Length)
                    {
                        ReleaseStreamBuffers();
                        _isStreaming = false;
                        _streamClip = null;
                        return;
                    }
                }
            }
        }

        private bool FillAndWriteChunk(StreamBuf sb)
        {
            if (_streamClip == null || _hWaveOut == IntPtr.Zero) return false;
            byte[] src = _streamClip.PcmBytes;
            int remaining = src.Length - _streamBytePos;
            if (remaining <= 0) return false;

            int blockAlign = _streamClip.Channels * 2;
            int bytesToCopy = Math.Min(_streamChunkBytes, remaining);
            bytesToCopy -= (bytesToCopy % blockAlign);
            if (bytesToCopy <= 0) return false;

            int frameCount = bytesToCopy / blockAlign;
            byte[] dst = sb.Data;
            int srcPos = _streamBytePos;
            int dstPos = 0;

            for (int f = 0; f < frameCount; f++)
            {
                // ラッチ式: 下げ方向のみなめらかにフェードダウン
                if (_currentGain > _targetGain)
                {
                    _currentGain -= _fadeStepDownPerFrame;
                    if (_currentGain < _targetGain)
                    {
                        _currentGain = _targetGain;
                    }
                }

                double g = _currentGain;
                for (int ch = 0; ch < _streamClip.Channels; ch++)
                {
                    short sample = (short)(src[srcPos] | (src[srcPos + 1] << 8));
                    int scaled = (int)(sample * g);
                    if (scaled > 32767) scaled = 32767;
                    if (scaled < -32768) scaled = -32768;
                    dst[dstPos] = (byte)(scaled & 0xFF);
                    dst[dstPos + 1] = (byte)((scaled >> 8) & 0xFF);
                    srcPos += 2;
                    dstPos += 2;
                }
            }

            _streamBytePos += bytesToCopy;
            sb.Header.dwBufferLength = (uint)bytesToCopy;
            sb.Header.dwFlags = 0;
            uint hdrSize = (uint)Marshal.SizeOf(typeof(WaveHeader));
            IntPtr pHdr = sb.HeaderHandle.AddrOfPinnedObject();

            if (NativeMethods.waveOutPrepareHeader(_hWaveOut, pHdr, hdrSize) != 0)
            {
                return false;
            }
            if (NativeMethods.waveOutWrite(_hWaveOut, pHdr, hdrSize) != 0)
            {
                NativeMethods.waveOutUnprepareHeader(_hWaveOut, pHdr, hdrSize);
                return false;
            }
            sb.InFlight = true;
            return true;
        }

        public void StopAndReset()
        {
            lock (_sync)
            {
                StopInternal();
            }
        }

        private void StopInternal()
        {
            _generation++;
            _isStreaming = false;
            _streamClip = null;
            if (_hWaveOut != IntPtr.Zero)
            {
                NativeMethods.waveOutReset(_hWaveOut);
            }
            ReleaseStreamBuffers();
            ReleaseOneShotHeader();
            _isPlaying = false;
        }

        private bool EnsureOpen(WavClip clip)
        {
            if (_hWaveOut != IntPtr.Zero &&
                _sampleRate == clip.SampleRate &&
                _channels == clip.Channels &&
                _bitsPerSample == clip.BitsPerSample)
            {
                return true;
            }

            CloseDevice();

            WaveFormatEx fmt = new WaveFormatEx();
            fmt.wFormatTag = (ushort)clip.AudioFormat;
            fmt.nChannels = (ushort)clip.Channels;
            fmt.nSamplesPerSec = (uint)clip.SampleRate;
            fmt.wBitsPerSample = (ushort)clip.BitsPerSample;
            fmt.nBlockAlign = (ushort)(fmt.nChannels * (fmt.wBitsPerSample / 8));
            fmt.nAvgBytesPerSec = fmt.nSamplesPerSec * fmt.nBlockAlign;
            fmt.cbSize = 0;

            IntPtr handle;
            if (NativeMethods.waveOutOpen(out handle, -1, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            {
                return false;
            }

            _hWaveOut = handle;
            _sampleRate = clip.SampleRate;
            _channels = clip.Channels;
            _bitsPerSample = clip.BitsPerSample;
            return true;
        }

        private static double ClampVolume(double v)
        {
            if (v < 0.0) return 0.0;
            if (v > 1.5) return 1.5;
            return v;
        }

        private static byte[] ApplyVolume16Bit(byte[] src, short bitsPerSample, float volume)
        {
            if (bitsPerSample != 16 || Math.Abs(volume - 1.0f) < 0.005f) return src;
            float clamped = (float)ClampVolume(volume);
            byte[] dst = new byte[src.Length];
            for (int i = 0; i + 1 < src.Length; i += 2)
            {
                short sample = (short)(src[i] | (src[i + 1] << 8));
                int scaled = (int)(sample * clamped);
                if (scaled > 32767) scaled = 32767;
                if (scaled < -32768) scaled = -32768;
                dst[i] = (byte)(scaled & 0xFF);
                dst[i + 1] = (byte)((scaled >> 8) & 0xFF);
            }
            return dst;
        }

        private void UnprepareStreamBuf(StreamBuf sb)
        {
            if (_hWaveOut != IntPtr.Zero && sb.HeaderHandle.IsAllocated)
            {
                NativeMethods.waveOutUnprepareHeader(_hWaveOut, sb.HeaderHandle.AddrOfPinnedObject(), (uint)Marshal.SizeOf(typeof(WaveHeader)));
            }
        }

        private void ReleaseStreamBuffers()
        {
            if (_streamBufs == null) return;
            for (int i = 0; i < _streamBufs.Length; i++)
            {
                StreamBuf sb = _streamBufs[i];
                if (sb == null) continue;
                if (sb.InFlight)
                {
                    UnprepareStreamBuf(sb);
                    sb.InFlight = false;
                }
                if (sb.HeaderHandle.IsAllocated) sb.HeaderHandle.Free();
                if (sb.DataHandle.IsAllocated) sb.DataHandle.Free();
            }
            _streamBufs = null;
        }

        private void ReleaseOneShotHeader()
        {
            if (_headerHandle.IsAllocated)
            {
                if (_hWaveOut != IntPtr.Zero)
                {
                    NativeMethods.waveOutUnprepareHeader(_hWaveOut, _headerHandle.AddrOfPinnedObject(), (uint)Marshal.SizeOf(typeof(WaveHeader)));
                }
                _headerHandle.Free();
            }
            if (_pcmHandle.IsAllocated)
            {
                _pcmHandle.Free();
            }
        }

        private void CloseDevice()
        {
            StopInternal();
            if (_hWaveOut != IntPtr.Zero)
            {
                NativeMethods.waveOutClose(_hWaveOut);
                _hWaveOut = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
                CloseDevice();
            }
        }
    }

    internal sealed class AudioEngine : IDisposable
    {
        private readonly FullConfig _cfg;
        private readonly bool _mute;
        private readonly Dictionary<string, List<WavClip>> _clipsByEvent = new Dictionary<string, List<WavClip>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _lastClipId = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Random _rng = new Random();
        private readonly VoiceSlot _voiceSlot = new VoiceSlot();
        private readonly VoiceSlot _sfxSlot1 = new VoiceSlot();
        private readonly VoiceSlot _sfxSlot2 = new VoiceSlot();
        private WavClip _pttIn;
        private WavClip _pttOut;
        private int _playSeq;
        private Timer _pttInTimer;
        private Timer _pttOutTimer;
        private float _currentPttVol;
        private readonly object _sync = new object();

        public AudioEngine(FullConfig cfg, bool mute)
        {
            _cfg = cfg;
            _mute = mute;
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
            string audioRoot = Path.Combine(_cfg.BaseDir, "audio", _cfg.App.Language);
            int loaded = 0;

            string pttInPath = Path.Combine(audioRoot, "sfx", "ptt_in.wav");
            if (_cfg.App.PttBeep && File.Exists(pttInPath))
            {
                try
                {
                    _pttIn = WavDsp.LoadClip("sfx:ptt_in", "sfx/ptt_in.wav", pttInPath, false, _cfg.App);
                }
                catch (Exception ex)
                {
                    Logger.Log("[Audio] Skipping PTT-in SFX: " + ex.Message);
                }
            }
            string pttOutPath = Path.Combine(audioRoot, "sfx", "ptt_out.wav");
            if (_cfg.App.PttBeep && _cfg.App.PttOutEnabled && File.Exists(pttOutPath))
            {
                try
                {
                    _pttOut = WavDsp.LoadClip("sfx:ptt_out", "sfx/ptt_out.wav", pttOutPath, false, _cfg.App);
                }
                catch (Exception ex)
                {
                    Logger.Log("[Audio] Skipping PTT-out SFX: " + ex.Message);
                }
            }

            foreach (KeyValuePair<string, EventRule> kv in _cfg.Events)
            {
                string folderName = string.IsNullOrEmpty(kv.Value.Folder) ? kv.Key : kv.Value.Folder;
                string folderPath = Path.Combine(audioRoot, folderName);
                if (!Directory.Exists(folderPath)) continue;

                string[] files = Directory.GetFiles(folderPath, "*.wav");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                List<WavClip> clips = new List<WavClip>();
                for (int i = 0; i < files.Length; i++)
                {
                    string fileName = Path.GetFileName(files[i]);
                    string clipId = kv.Key + ":" + fileName;
                    try
                    {
                        WavClip clip = WavDsp.LoadClip(clipId, folderName + "/" + fileName, files[i], _cfg.App.RadioEnabled, _cfg.App);
                        clips.Add(clip);
                        loaded++;
                    }
                    catch (Exception ex)
                    {
                        Logger.Log("[Audio] Skipping WAV: " + files[i] + " (" + ex.Message + ")");
                    }
                }

                if (clips.Count > 0)
                {
                    _clipsByEvent[kv.Key] = clips;
                }
            }

            Logger.Log(string.Format(
                CultureInfo.InvariantCulture,
                "[Audio] Preloaded {0} clips (lang={1}, radioEffect={2}, mute={3})",
                loaded,
                _cfg.App.Language,
                _cfg.App.RadioEnabled ? "ON" : "OFF",
                _mute ? "ON" : "OFF"));
            return loaded;
        }

        public bool TryPlayEvent(string eventType, bool interrupt, double volumeScale, out string clipLabel, out int durationMs)
        {
            clipLabel = "";
            durationMs = 0;
            lock (_sync)
            {
                List<WavClip> clips;
                if (!_clipsByEvent.TryGetValue(eventType, out clips) || clips.Count == 0)
                {
                    return false;
                }

                if (!interrupt && !_voiceSlot.IsDone())
                {
                    return false;
                }

                WavClip clip = PickClip(eventType, clips);
                clipLabel = clip.Label;

                int pttInGapMs = Math.Max(0, _cfg.App.PttInGapMs);
                int pttOutGapMs = Math.Max(0, _cfg.App.PttOutGapMs);
                int pttInWaitMs = _pttIn != null ? (_pttIn.DurationMs + pttInGapMs) : 0;
                bool usePttOut = (_pttOut != null && _cfg.App.PttOutEnabled);
                int pttOutTailMs = usePttOut ? (pttOutGapMs + _pttOut.DurationMs) : 0;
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

                if (_pttIn != null)
                {
                    PickSfxSlot().Play(_pttIn, _currentPttVol);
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
                                SchedulePttOutLocked(mySeq, clip.DurationMs + pttOutGapMs);
                            }
                        }
                    }, null, pttInWaitMs, Timeout.Infinite);
                    return true;
                }

                bool started = _voiceSlot.PlayStream(clip, voiceVol);
                if (started && usePttOut)
                {
                    SchedulePttOutLocked(mySeq, clip.DurationMs + pttOutGapMs);
                }
                return started;
            }
        }

        private void SchedulePttOutLocked(int mySeq, int delayMs)
        {
            int safeDelay = Math.Max(0, delayMs);
            _pttOutTimer = new Timer(delegate
            {
                lock (_sync)
                {
                    if (mySeq != _playSeq) return;
                    _pttOutTimer = null;
                    if (_pttOut != null)
                    {
                        PickSfxSlot().Play(_pttOut, _currentPttVol);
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

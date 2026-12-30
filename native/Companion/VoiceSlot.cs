// waveOut ワンショット／ストリーミング再生スロット（ラッチ式フェードダウン対応）
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AC8WsoCompanion
{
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
}

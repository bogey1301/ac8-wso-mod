// WAV 読込・航空無線 DSP フィルタ・サンプル合成ビープ生成
using System;
using System.IO;
using System.Text;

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
                pcmOut = FloatToPcm16(filtered);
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

        public static WavClip CreateSyntheticBeepClip(string eventType, bool applyRadio, AppConfig cfg)
        {
            const int sampleRate = 24000;
            double[][] pattern = GetBeepPattern(eventType);
            int totalFrames = 0;
            for (int i = 0; i < pattern.Length; i++)
            {
                totalFrames += Math.Max(1, (int)Math.Round(sampleRate * (pattern[i][1] / 1000.0)));
            }
            if (totalFrames <= 0) totalFrames = sampleRate / 10;

            float[] mono = new float[totalFrames];
            int cursor = 0;
            for (int i = 0; i < pattern.Length; i++)
            {
                double freq = pattern[i][0];
                int segFrames = Math.Max(1, (int)Math.Round(sampleRate * (pattern[i][1] / 1000.0)));
                double amp = pattern[i][2];
                int fadeFrames = Math.Min(segFrames / 4, (int)(sampleRate * 0.008));

                for (int j = 0; j < segFrames && cursor < totalFrames; j++, cursor++)
                {
                    if (freq <= 0.0 || amp <= 0.0)
                    {
                        mono[cursor] = 0f;
                        continue;
                    }
                    double env = 1.0;
                    if (fadeFrames > 0)
                    {
                        if (j < fadeFrames) env = (double)j / fadeFrames;
                        else if (j >= segFrames - fadeFrames) env = (double)(segFrames - 1 - j) / fadeFrames;
                    }
                    mono[cursor] = (float)(Math.Sin(2.0 * Math.PI * freq * j / sampleRate) * amp * env);
                }
            }

            float[] processed = applyRadio
                ? ApplyRadioFilter(mono, sampleRate, cfg.HighPassHz, cfg.LowPassHz, cfg.Drive, cfg.NoiseLevel)
                : mono;

            WavClip clip = new WavClip();
            clip.Id = eventType + ":synthetic_beep";
            clip.Label = eventType + "/" + eventType + "_01.wav";
            clip.AudioFormat = 1;
            clip.Channels = 1;
            clip.SampleRate = sampleRate;
            clip.BitsPerSample = 16;
            clip.PcmBytes = FloatToPcm16(processed);
            clip.DurationMs = Math.Max(1, (int)Math.Round((double)processed.Length / sampleRate * 1000.0));
            return clip;
        }

        private static byte[] FloatToPcm16(float[] samples)
        {
            byte[] pcmOut = new byte[samples.Length * 2];
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i];
                if (s > 1f) s = 1f;
                if (s < -1f) s = -1f;
                int val = s < 0f ? (int)Math.Round(s * 32768f) : (int)Math.Round(s * 32767f);
                if (val > 32767) val = 32767;
                if (val < -32768) val = -32768;
                short s16 = (short)val;
                pcmOut[i * 2] = (byte)(s16 & 0xFF);
                pcmOut[i * 2 + 1] = (byte)((s16 >> 8) & 0xFF);
            }
            return pcmOut;
        }

        // 各要素: { 周波数Hz(0=無音), 長さms, 振幅(0..1) }
        private static double[][] GetBeepPattern(string eventType)
        {
            switch (eventType)
            {
                case "missile_alert":
                    return new double[][] {
                        new double[] { 1040, 90, 0.55 }, new double[] { 0, 45, 0 },
                        new double[] { 1040, 90, 0.55 }, new double[] { 0, 45, 0 },
                        new double[] { 1040, 90, 0.55 }
                    };
                case "stall_warning":
                    return new double[][] {
                        new double[] { 880, 140, 0.5 }, new double[] { 0, 40, 0 },
                        new double[] { 720, 140, 0.5 }
                    };
                case "low_altitude":
                    return new double[][] {
                        new double[] { 960, 110, 0.55 }, new double[] { 0, 50, 0 },
                        new double[] { 960, 110, 0.55 }
                    };
                case "damage_taken":
                    return new double[][] {
                        new double[] { 340, 160, 0.55 }, new double[] { 0, 35, 0 },
                        new double[] { 260, 90, 0.45 }
                    };
                case "flare_empty":
                    return new double[][] {
                        new double[] { 520, 90, 0.48 }, new double[] { 0, 40, 0 },
                        new double[] { 440, 120, 0.48 }
                    };
                case "flare_reloading":
                    return new double[][] {
                        new double[] { 620, 65, 0.45 }, new double[] { 0, 60, 0 },
                        new double[] { 620, 65, 0.45 }
                    };
                case "flare_low":
                    return new double[][] {
                        new double[] { 680, 80, 0.45 }, new double[] { 0, 45, 0 },
                        new double[] { 580, 95, 0.45 }
                    };
                case "flare_deployed":
                    return new double[][] {
                        new double[] { 780, 110, 0.42 }
                    };
                case "high_g":
                    return new double[][] {
                        new double[] { 460, 220, 0.42 }
                    };
                case "low_ammo":
                    return new double[][] {
                        new double[] { 640, 140, 0.42 }
                    };
                case "enemy_destroyed":
                    return new double[][] {
                        new double[] { 660, 85, 0.45 }, new double[] { 0, 35, 0 },
                        new double[] { 880, 120, 0.48 }
                    };
                case "aircraft_changed":
                    return new double[][] {
                        new double[] { 523, 80, 0.42 }, new double[] { 0, 30, 0 },
                        new double[] { 659, 80, 0.42 }, new double[] { 0, 30, 0 },
                        new double[] { 784, 130, 0.45 }
                    };
                default:
                    return new double[][] {
                        new double[] { 700, 120, 0.45 }
                    };
            }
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
}

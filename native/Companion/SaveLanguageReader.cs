// System.sav（UE GVAS 形式）読み取り専用パーサーと ELanguages マッピング
using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace AC8WsoCompanion
{
    internal static class SaveLanguageReader
    {
        // System.sav を読み取り専用で解析し、ゲーム内音声言語・字幕言語を返す
        // 戻り値: 少なくとも一方の言語が読めた場合 true（各言語コードは判定不能時 null）
        public static bool TryReadGameLanguages(
            string savePath,
            ref DateTime lastWriteUtc,
            out string voiceLangCode,
            out string voiceRawEnumName,
            out string subtitleLangCode,
            out string subtitleRawEnumName)
        {
            voiceLangCode = null;
            voiceRawEnumName = null;
            subtitleLangCode = null;
            subtitleRawEnumName = null;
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
                bool hasVoice = TryExtractVoiceLanguageFromSaveText(txt, out voiceLangCode, out voiceRawEnumName);
                bool hasSub = TryExtractSubtitleLanguageFromSaveText(txt, out subtitleLangCode, out subtitleRawEnumName);
                return hasVoice || hasSub;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryExtractEnumNameFromSaveText(string txt, string key, out string rawValue, out string rawEnumName)
        {
            rawValue = null;
            rawEnumName = null;
            int idx = txt.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0) return false;
            int searchLen = Math.Min(220, txt.Length - idx);
            string slice = txt.Substring(idx, searchLen);
            Match m = Regex.Match(slice, @"ELanguages::([A-Za-z0-9_]+)");
            if (!m.Success) return false;
            rawValue = m.Groups[1].Value;
            rawEnumName = "ELanguages::" + rawValue;
            return true;
        }

        private static bool TryExtractVoiceLanguageFromSaveText(string txt, out string langCode, out string rawEnumName)
        {
            langCode = null;
            string rawValue;
            if (!TryExtractEnumNameFromSaveText(txt, "VoiceLanguage", out rawValue, out rawEnumName))
            {
                return false;
            }
            string name = rawValue.ToLowerInvariant();
            // AC8 公式音声は日本語・英語の 2 言語のみ
            langCode = name.Contains("japanese") ? "ja" : "en";
            return true;
        }

        private static bool TryExtractSubtitleLanguageFromSaveText(string txt, out string langCode, out string rawEnumName)
        {
            langCode = null;
            string rawValue;
            if (!TryExtractEnumNameFromSaveText(txt, "SubtitleLanguage", out rawValue, out rawEnumName))
            {
                return false;
            }
            langCode = MapSubtitleEnumToCode(rawValue);
            return true;
        }

        // AC8 実機 Enum /Script/Live.ELanguages の全 13 字幕言語を言語コードへマップ（未知・内部値は英語へフォールバック）
        public static string MapSubtitleEnumToCode(string enumValue)
        {
            if (string.IsNullOrWhiteSpace(enumValue)) return "en";
            string s = enumValue.Trim();
            if (s.StartsWith("ELanguages::", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring("ELanguages::".Length);
            }
            switch (s.ToLowerInvariant())
            {
                case "english": return "en";
                case "traditionalchinese": return "zh-TW";
                case "french": return "fr";
                case "german": return "de";
                case "italian": return "it";
                case "japanese": return "ja";
                case "korean": return "ko";
                case "spanish": return "es";
                case "neutralspanish": return "es-419";
                case "polish": return "pl";
                case "brazilianportuguese": return "pt-BR";
                case "russian": return "ru";
                case "simplifiedchinese": return "zh-CN";
                default: return "en";
            }
        }

        public static string GetDefaultSystemSavePath()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData)) return "";
            return Path.Combine(localAppData, "BANDAI NAMCO Entertainment", "ACE COMBAT 8", "Saved", "SaveGames", "System.sav");
        }
    }
}

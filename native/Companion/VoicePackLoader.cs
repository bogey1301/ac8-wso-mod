// 兄弟フォルダ型ボイスパック（ue4ss\Mods\AC8WsoVoicePack*\）の検出・優先順位解決
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace AC8WsoCompanion
{
    internal static class VoicePackLoader
    {
        private const string VoicePackDirPrefix = "AC8WsoVoicePack";
        private const string ManifestFileName = "voicepack.json";

        /// <summary>
        /// baseDir（...\AC8WsoModCore\companion）の 2 階層上（ue4ss\Mods\）を走査し、
        /// 有効なボイスパックを優先順（app.json voicePack 指定 → priority 降順 → フォルダ名昇順）で返します。
        /// </summary>
        public static List<VoicePackEntry> Discover(string baseDir, string preferredVoicePack, JavaScriptSerializer js)
        {
            List<VoicePackEntry> enabledPacks = new List<VoicePackEntry>();
            string modsDir = ResolveModsDir(baseDir);
            if (string.IsNullOrEmpty(modsDir) || !Directory.Exists(modsDir))
            {
                return enabledPacks;
            }

            HashSet<string> disabledInModsTxt = ReadDisabledModsFromModsTxt(Path.Combine(modsDir, "mods.txt"));

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(modsDir);
            }
            catch (Exception ex)
            {
                Logger.Log("[VoicePack] Failed to scan Mods directory: " + ex.Message);
                return enabledPacks;
            }

            Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < subDirs.Length; i++)
            {
                string dirPath = subDirs[i];
                string dirName = Path.GetFileName(dirPath);
                if (string.IsNullOrEmpty(dirName)) continue;
                if (dirName.Equals("AC8WsoModCore", StringComparison.OrdinalIgnoreCase) ||
                    dirName.Equals("AC8WsoModCompanion", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string manifestPath = Path.Combine(dirPath, ManifestFileName);
                bool hasManifest = File.Exists(manifestPath);
                bool isVoicePackCandidate =
                    hasManifest ||
                    dirName.StartsWith(VoicePackDirPrefix, StringComparison.OrdinalIgnoreCase);
                if (!isVoicePackCandidate)
                {
                    continue;
                }

                VoicePackEntry entry = new VoicePackEntry();
                entry.Id = dirName;
                entry.Name = dirName;
                entry.DirName = dirName;
                entry.RootPath = dirPath;
                entry.Priority = 0;

                if (hasManifest)
                {
                    LoadManifest(entry, manifestPath, js);
                }

                // ACE8 Mod Launcher / UE4SS 標準の有効・無効判定
                string enabledMarker = Path.Combine(dirPath, "enabled.txt");
                if (!File.Exists(enabledMarker))
                {
                    entry.Enabled = false;
                    entry.DisabledReason = "no enabled.txt";
                    Logger.Log("[VoicePack] Disabled/skipped: " + dirName + " (reason=" + entry.DisabledReason + ")");
                    continue;
                }
                if (disabledInModsTxt.Contains(dirName))
                {
                    entry.Enabled = false;
                    entry.DisabledReason = "disabled in mods.txt";
                    Logger.Log("[VoicePack] Disabled/skipped: " + dirName + " (reason=" + entry.DisabledReason + ")");
                    continue;
                }

                entry.Enabled = true;
                enabledPacks.Add(entry);
            }

            string preferred = string.IsNullOrWhiteSpace(preferredVoicePack) ? "" : preferredVoicePack.Trim();
            enabledPacks.Sort(delegate (VoicePackEntry a, VoicePackEntry b)
            {
                bool aPref = IsPreferred(a, preferred);
                bool bPref = IsPreferred(b, preferred);
                if (aPref != bPref) return aPref ? -1 : 1;

                int byPriority = b.Priority.CompareTo(a.Priority);
                if (byPriority != 0) return byPriority;

                return StringComparer.OrdinalIgnoreCase.Compare(a.DirName, b.DirName);
            });

            for (int i = 0; i < enabledPacks.Count; i++)
            {
                VoicePackEntry p = enabledPacks[i];
                string prefTag = IsPreferred(p, preferred) ? ", preferred=true" : "";
                Logger.Log(string.Format(
                    "[VoicePack] Enabled (#{0}): {1} (id={2}, priority={3}, dir={4}{5})",
                    i + 1,
                    p.Name,
                    p.Id,
                    p.Priority,
                    p.DirName,
                    prefTag));
            }

            return enabledPacks;
        }

        private static bool IsPreferred(VoicePackEntry entry, string preferred)
        {
            if (string.IsNullOrEmpty(preferred)) return false;
            return preferred.Equals(entry.Id, StringComparison.OrdinalIgnoreCase) ||
                   preferred.Equals(entry.DirName, StringComparison.OrdinalIgnoreCase);
        }

        private static string ResolveModsDir(string baseDir)
        {
            if (string.IsNullOrWhiteSpace(baseDir)) return null;
            try
            {
                string trimmed = Path.GetFullPath(baseDir).TrimEnd('\\', '/');
                DirectoryInfo companionDir = new DirectoryInfo(trimmed);
                DirectoryInfo coreModDir = companionDir.Parent;
                DirectoryInfo modsDir = coreModDir != null ? coreModDir.Parent : null;
                return modsDir != null ? modsDir.FullName : null;
            }
            catch
            {
                return null;
            }
        }

        private static void LoadManifest(VoicePackEntry entry, string manifestPath, JavaScriptSerializer js)
        {
            try
            {
                string text = File.ReadAllText(manifestPath, Encoding.UTF8);
                IDictionary<string, object> root = JsonHelper.AsDict(js.DeserializeObject(text));
                if (root == null) return;
                string id = JsonHelper.GetString(root, "id", "");
                if (!string.IsNullOrWhiteSpace(id)) entry.Id = id.Trim();
                string name = JsonHelper.GetString(root, "name", "");
                if (!string.IsNullOrWhiteSpace(name)) entry.Name = name.Trim();
                entry.Priority = JsonHelper.GetInt(root, "priority", entry.Priority);
            }
            catch (Exception ex)
            {
                Logger.Log("[VoicePack] Warning: failed to parse " + manifestPath + " (" + ex.Message + ")");
            }
        }

        private static HashSet<string> ReadDisabledModsFromModsTxt(string modsTxtPath)
        {
            HashSet<string> disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(modsTxtPath)) return disabled;
            try
            {
                string[] lines = File.ReadAllLines(modsTxtPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    int commentIdx = line.IndexOf(';');
                    if (commentIdx >= 0) line = line.Substring(0, commentIdx);
                    line = line.Trim();
                    if (line.Length == 0) continue;

                    int colonIdx = line.IndexOf(':');
                    if (colonIdx <= 0) continue;
                    string modName = line.Substring(0, colonIdx).Trim();
                    string value = line.Substring(colonIdx + 1).Trim();
                    if (modName.Length > 0 && value == "0")
                    {
                        disabled.Add(modName);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log("[VoicePack] Warning: failed to read mods.txt (" + ex.Message + ")");
            }
            return disabled;
        }
    }
}

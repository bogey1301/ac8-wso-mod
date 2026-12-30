// ファイル／コンソールロガー（2MB 超で自動ローテーション）
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AC8WsoCompanion
{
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
}

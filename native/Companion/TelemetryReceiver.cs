// events.jsonl 高速テール受信（ファイル監視専用）
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Timer = System.Threading.Timer;

namespace AC8WsoCompanion
{
    internal sealed class TelemetryReceiver : IDisposable
    {
        private readonly AppConfig _cfg;
        private readonly Action<IDictionary<string, object>, string> _onEvent;
        private readonly bool _startFromEnd;
        private readonly JavaScriptSerializer _js = new JavaScriptSerializer();

        private Timer _pollTimer;
        private volatile bool _running;
        private long _fileOffset;
        private string _partialLine = "";
        private readonly object _fileSync = new object();

        public TelemetryReceiver(AppConfig cfg, Action<IDictionary<string, object>, string> onEvent, bool startFromEnd)
        {
            _cfg = cfg;
            _onEvent = onEvent;
            _startFromEnd = startFromEnd;
        }

        public void Start()
        {
            _running = true;
            if (_cfg.FileEnabled)
            {
                StartFileTail();
            }
        }

        private void StartFileTail()
        {
            try
            {
                string dir = Path.GetDirectoryName(_cfg.EventFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                if (!File.Exists(_cfg.EventFilePath))
                {
                    using (File.Create(_cfg.EventFilePath)) { }
                }
                _fileOffset = _startFromEnd ? new FileInfo(_cfg.EventFilePath).Length : 0;
                _partialLine = "";
            }
            catch (Exception ex)
            {
                Logger.Log("[Telemetry] File initialization warning: " + ex.Message);
            }

            int interval = Math.Max(5, _cfg.FilePollIntervalMs);
            _pollTimer = new Timer(delegate { DrainFile(); }, null, interval, interval);
            Logger.Log("[Telemetry] Watching file: " + _cfg.EventFilePath + " (" + interval + "ms interval)");
        }

        private void DrainFile()
        {
            if (!_running) return;
            lock (_fileSync)
            {
                try
                {
                    // File.Exists / FileInfo での二重メタデータ参照を避け、1 回のオープンで長さ確認と読込を行う
                    byte[] buf;
                    using (FileStream fs = new FileStream(_cfg.EventFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        long len = fs.Length;
                        if (len < _fileOffset)
                        {
                            _fileOffset = 0;
                            _partialLine = "";
                        }
                        if (len == _fileOffset) return;

                        int toRead = (int)Math.Min(len - _fileOffset, 4 * 1024 * 1024);
                        fs.Seek(_fileOffset, SeekOrigin.Begin);
                        buf = new byte[toRead];
                        int read = fs.Read(buf, 0, toRead);
                        _fileOffset += read;
                        if (read != buf.Length)
                        {
                            Array.Resize(ref buf, read);
                        }
                    }

                    string chunk = _partialLine + Encoding.UTF8.GetString(buf);
                    string[] lines = chunk.Split(new string[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
                    _partialLine = lines[lines.Length - 1];
                    for (int i = 0; i < lines.Length - 1; i++)
                    {
                        HandleLine(lines[i], "file");
                    }
                }
                catch
                {
                    // ファイル未作成や一時的なロックは次サイクルで再試行
                }
            }
        }

        private void HandleLine(string raw, string source)
        {
            string trimmed = raw.Trim();
            if (trimmed.Length == 0) return;
            try
            {
                IDictionary<string, object> parsed = JsonHelper.AsDict(_js.DeserializeObject(trimmed));
                if (parsed != null && parsed.ContainsKey("type"))
                {
                    _onEvent(parsed, source);
                }
            }
            catch
            {
                Logger.Log("[Telemetry] Ignored malformed JSON (" + source + ")");
            }
        }

        public void Dispose()
        {
            _running = false;
            if (_pollTimer != null)
            {
                _pollTimer.Dispose();
                _pollTimer = null;
            }
        }
    }
}

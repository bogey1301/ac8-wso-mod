// events.jsonl 高速テール & UDP テレメトリ受信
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
    internal sealed class TelemetryReceiver : IDisposable
    {
        private readonly AppConfig _cfg;
        private readonly Action<IDictionary<string, object>, string> _onEvent;
        private readonly bool _startFromEnd;
        private readonly JavaScriptSerializer _js = new JavaScriptSerializer();

        private Timer _pollTimer;
        private UdpClient _udp;
        private Thread _udpThread;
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
            if (_cfg.UdpEnabled)
            {
                StartUdp();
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
                    if (!File.Exists(_cfg.EventFilePath)) return;
                    FileInfo fi = new FileInfo(_cfg.EventFilePath);
                    if (fi.Length < _fileOffset)
                    {
                        _fileOffset = 0;
                        _partialLine = "";
                    }
                    if (fi.Length == _fileOffset) return;

                    byte[] buf;
                    using (FileStream fs = new FileStream(_cfg.EventFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (fs.Length < _fileOffset)
                        {
                            _fileOffset = 0;
                            _partialLine = "";
                        }
                        if (fs.Length == _fileOffset) return;

                        int toRead = (int)Math.Min(fs.Length - _fileOffset, 4 * 1024 * 1024);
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
                    // 一時的なロックは次サイクルで再試行
                }
            }
        }

        private void StartUdp()
        {
            try
            {
                IPAddress ip = IPAddress.Parse(_cfg.UdpHost);
                _udp = new UdpClient(new IPEndPoint(ip, _cfg.UdpPort));
                _udpThread = new Thread(UdpLoop);
                _udpThread.IsBackground = true;
                _udpThread.Start();
                Logger.Log("[Telemetry] Listening on UDP: " + _cfg.UdpHost + ":" + _cfg.UdpPort);
            }
            catch (Exception ex)
            {
                Logger.Log("[Telemetry] Skipping UDP bind (continuing with file tail only): " + ex.Message);
            }
        }

        private void UdpLoop()
        {
            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                try
                {
                    byte[] data = _udp.Receive(ref remote);
                    string text = Encoding.UTF8.GetString(data).Trim();
                    string[] lines = text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        HandleLine(lines[i], "udp");
                    }
                }
                catch
                {
                    if (!_running) break;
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
            if (_udp != null)
            {
                try { _udp.Close(); } catch { }
                _udp = null;
            }
        }
    }
}

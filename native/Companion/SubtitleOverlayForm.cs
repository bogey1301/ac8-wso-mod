// 透過オーバーレイ字幕フォーム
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
    internal sealed class SubtitleOverlayForm : Form
    {
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private readonly AppConfig _cfg;
        private readonly Color _keyColor = Color.FromArgb(255, 12, 0, 12);
        private readonly Color _speakerColor;
        private readonly Color _textColor;
        private readonly Color _shadowColor = Color.FromArgb(255, 8, 14, 18);
        private readonly Font _speakerFont;
        private readonly Font _textFont;
        private readonly System.Windows.Forms.Timer _animTimer;

        private string _speaker = "";
        private string _message = "";
        private DateTime _shownAtUtc;
        private int _holdMs = 1500;
        private int _fadeInMs = 0;
        private int _fadeOutMs = 0;
        private int _topMostTickCount = 0;
        private bool _active;

        public SubtitleOverlayForm(AppConfig cfg)
        {
            _cfg = cfg;
            _speakerColor = ParseColor(cfg.OverlaySpeakerColor, Color.FromArgb(255, 99, 240, 168));
            _textColor = ParseColor(cfg.OverlayTextColor, Color.FromArgb(255, 242, 250, 255));

            string fontName = ResolveFontFamily(cfg.OverlayFontFamily);
            float baseSize = cfg.OverlayFontSize > 8f ? cfg.OverlayFontSize : 22f;
            _speakerFont = new Font(fontName, Math.Max(10f, baseSize * 0.72f), FontStyle.Bold);
            _textFont = new Font(fontName, baseSize, FontStyle.Bold);

            _fadeInMs = Math.Max(0, cfg.OverlayFadeInMs);
            _fadeOutMs = Math.Max(0, cfg.OverlayFadeOutMs);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = _keyColor;
            TransparencyKey = _keyColor;
            Opacity = 0.0;
            Width = 960;
            Height = 110;
            Location = new Point(-32000, -32000);

            _animTimer = new System.Windows.Forms.Timer();
            _animTimer.Interval = 20;
            _animTimer.Tick += OnAnimTick;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        public void ShowSubtitle(string speaker, string message, int durationMs)
        {
            if (IsDisposed || string.IsNullOrWhiteSpace(message)) return;
            Action act = delegate
            {
                if (IsDisposed) return;
                _speaker = speaker ?? "WSO";
                _message = message;
                _shownAtUtc = DateTime.UtcNow;
                _holdMs = Math.Max(600, durationMs + Math.Max(0, _cfg.OverlayLingerMs));
                _active = true;
                _topMostTickCount = 0;
                Rectangle bounds = PositionToGameWindow();
                Opacity = _fadeInMs == 0 ? 1.0 : 0.01;
                if (!Visible)
                {
                    Visible = true;
                }
                // WinForms の TopMost=true 再代入は既に true だと no-op になるため、毎回 Win32 で最前面 Z オーダーを強制する
                NativeMethods.SetWindowPos(
                    Handle,
                    NativeMethods.HWND_TOPMOST,
                    bounds.X,
                    bounds.Y,
                    bounds.Width,
                    bounds.Height,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
                Invalidate();
                Update();
                _animTimer.Start();
            };
            SafeInvoke(act);
        }

        public void HideImmediate()
        {
            if (IsDisposed) return;
            Action act = delegate
            {
                if (IsDisposed) return;
                _active = false;
                _animTimer.Stop();
                Opacity = 0.0;
                if (Visible)
                {
                    Visible = false;
                }
            };
            SafeInvoke(act);
        }

        public void CloseSafe()
        {
            if (IsDisposed) return;
            SafeInvoke(delegate
            {
                if (!IsDisposed)
                {
                    _animTimer.Stop();
                    Close();
                }
            });
        }

        private void SafeInvoke(Action act)
        {
            try
            {
                if (IsHandleCreated)
                {
                    if (InvokeRequired) BeginInvoke(act);
                    else act();
                }
            }
            catch (Exception ex)
            {
                Logger.Log("[Overlay] Error: " + ex.Message);
            }
        }

        private Rectangle PositionToGameWindow()
        {
            Rectangle target = Screen.PrimaryScreen.Bounds;
            try
            {
                Process[] procs = Process.GetProcessesByName("AceCombat8");
                for (int i = 0; i < procs.Length; i++)
                {
                    IntPtr hWnd = procs[i].MainWindowHandle;
                    if (hWnd == IntPtr.Zero) continue;
                    NativeMethods.RECT rc;
                    if (NativeMethods.GetWindowRect(hWnd, out rc))
                    {
                        int w = rc.Right - rc.Left;
                        int h = rc.Bottom - rc.Top;
                        if (w >= 640 && h >= 360 && rc.Left > -10000 && rc.Top > -10000)
                        {
                            target = new Rectangle(rc.Left, rc.Top, w, h);
                            break;
                        }
                    }
                }
            }
            catch
            {
                // プライマリモニターをフォールバック使用
            }

            double wRatio = Math.Max(0.3, Math.Min(0.95, _cfg.OverlayWidthRatio));
            double tRatio = Math.Max(0.02, Math.Min(0.90, _cfg.OverlayTopRatio));
            int formW = Math.Max(480, (int)Math.Round(target.Width * wRatio));
            int formH = Math.Max(92, (int)Math.Round(_textFont.Size * 5.0f));
            int x = target.Left + (target.Width - formW) / 2;
            int y = target.Top + (int)Math.Round(target.Height * tRatio);
            Rectangle bounds = new Rectangle(x, y, formW, formH);
            SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            return bounds;
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            if (!_active || IsDisposed)
            {
                _animTimer.Stop();
                return;
            }

            double elapsed = (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds;
            double total = _fadeInMs + _holdMs + _fadeOutMs;
            if (elapsed >= total)
            {
                _active = false;
                _animTimer.Stop();
                Opacity = 0.0;
                Visible = false;
                return;
            }

            double op = 1.0;
            if (_fadeInMs > 0 && elapsed < _fadeInMs)
            {
                op = elapsed / _fadeInMs;
            }
            else if (_fadeOutMs > 0 && elapsed > _fadeInMs + _holdMs)
            {
                double outElapsed = elapsed - (_fadeInMs + _holdMs);
                op = 1.0 - (outElapsed / _fadeOutMs);
            }
            Opacity = Math.Max(0.0, Math.Min(1.0, op));
            _topMostTickCount++;
            if (_topMostTickCount >= 10)
            {
                _topMostTickCount = 0;
                NativeMethods.SetWindowPos(
                    Handle,
                    NativeMethods.HWND_TOPMOST,
                    0,
                    0,
                    0,
                    0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(_keyColor);
            if (!_active || string.IsNullOrEmpty(_message)) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            float centerX = Width / 2.0f;
            StringFormat sf = new StringFormat();
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Near;

            // 1行目: 話者名 (WSO / RIO 等・部隊カラー)
            DrawCleanText(g, _speaker, _speakerFont, _speakerColor, centerX, 6f, sf);

            // 2行目: << セリフ本文 >>（括弧のみ部隊カラー、本文は白）
            float msgY = 6f + _speakerFont.GetHeight(g) + 4f;
            string leftBr = "<<";
            string rightBr = ">>";
            float gap = 8f;
            float wLeft = g.MeasureString(leftBr, _textFont, PointF.Empty, StringFormat.GenericTypographic).Width;
            float wMsg = g.MeasureString(_message, _textFont, PointF.Empty, StringFormat.GenericTypographic).Width;
            float wRight = g.MeasureString(rightBr, _textFont, PointF.Empty, StringFormat.GenericTypographic).Width;
            float totalW = wLeft + gap + wMsg + gap + wRight;
            float startX = centerX - totalW / 2.0f;

            StringFormat sfLeft = StringFormat.GenericTypographic;
            DrawCleanText(g, leftBr, _textFont, _speakerColor, startX, msgY, sfLeft);
            DrawCleanText(g, _message, _textFont, _textColor, startX + wLeft + gap, msgY, sfLeft);
            DrawCleanText(g, rightBr, _textFont, _speakerColor, startX + wLeft + gap + wMsg + gap, msgY, sfLeft);
            sf.Dispose();
        }

        private void DrawCleanText(Graphics g, string text, Font font, Color fillColor, float x, float y, StringFormat sf)
        {
            // 本編字幕に合わせたクリーンな描画（細い縁取りではなく控えめなドロップシャドウ）
            using (SolidBrush shadow = new SolidBrush(_shadowColor))
            {
                g.DrawString(text, font, shadow, new PointF(x + 1.0f, y + 1.5f), sf);
            }
            using (SolidBrush brush = new SolidBrush(fillColor))
            {
                g.DrawString(text, font, brush, new PointF(x, y), sf);
            }
        }

        private static string ResolveFontFamily(string preferred)
        {
            string[] candidates = new string[]
            {
                preferred,
                "Noto Sans JP",
                "BIZ UDPゴシック",
                "Yu Gothic UI",
                "Meiryo UI",
                "Arial"
            };
            try
            {
                using (InstalledFontCollection installed = new InstalledFontCollection())
                {
                    HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < installed.Families.Length; i++)
                    {
                        names.Add(installed.Families[i].Name);
                    }
                    for (int i = 0; i < candidates.Length; i++)
                    {
                        string c = candidates[i];
                        if (!string.IsNullOrWhiteSpace(c) && names.Contains(c.Trim()))
                        {
                            return c.Trim();
                        }
                    }
                }
            }
            catch
            {
                // フォールバック
            }
            return "Yu Gothic UI";
        }

        private static Color ParseColor(string hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            try
            {
                return ColorTranslator.FromHtml(hex.Trim());
            }
            catch
            {
                return fallback;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _animTimer.Stop();
                _animTimer.Dispose();
                _speakerFont.Dispose();
                _textFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

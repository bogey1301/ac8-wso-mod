// エントリポイント（Mutex 二重起動防止・自動終了監視・言語追従監視）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Threading.Timer;

namespace AC8WsoCompanion
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            bool mute = false;
            bool toConsole = false;
            bool fromStart = false;
            bool noAutoExit = false;
            bool noOverlay = false;
            bool? overrideTwoSeater = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--base-dir" && i + 1 < args.Length)
                {
                    baseDir = Path.GetFullPath(args[++i]);
                }
                else if (a == "--mute")
                {
                    mute = true;
                }
                else if (a == "--console")
                {
                    toConsole = true;
                }
                else if (a == "--from-start")
                {
                    fromStart = true;
                }
                else if (a == "--no-auto-exit")
                {
                    noAutoExit = true;
                }
                else if (a == "--no-overlay")
                {
                    noOverlay = true;
                }
                else if (a == "--no-two-seater")
                {
                    overrideTwoSeater = false;
                }
                else if (a == "--two-seater-only")
                {
                    overrideTwoSeater = true;
                }
            }

            bool createdNew;
            using (Mutex singleInstance = new Mutex(true, "Local\\AC8WsoCompanion_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                string logPath = Path.Combine(baseDir, "runtime", "companion.log");
                Logger.Init(logPath, toConsole);
                Logger.Log("=== ACE COMBAT 8 WSO Companion v" + BuildInfo.Version + " (Standalone) ===");
                Logger.Log("BaseDir: " + baseDir);

                try
                {
                    FullConfig cfg = ConfigLoader.Load(baseDir);
                    if (overrideTwoSeater.HasValue)
                    {
                        cfg.App.RequireTwoSeater = overrideTwoSeater.Value;
                    }
                    Logger.Log("Two-seater only: " + (cfg.App.RequireTwoSeater ? "ON" : "OFF") +
                               " / Exclusions: " + cfg.Exclusions.Missions.Count +
                               " / Intro suppressed: " + cfg.Exclusions.SuppressIntroMissions.Count);

                    bool useOverlay = cfg.App.OverlayEnabled && !noOverlay;
                    SubtitleOverlayForm overlay = null;
                    if (useOverlay)
                    {
                        Application.EnableVisualStyles();
                        overlay = new SubtitleOverlayForm(cfg.App);
                        // ハンドルを先に作成して別スレッドからの BeginInvoke を有効化
                        IntPtr _ = overlay.Handle;
                        Logger.Log("Subtitle overlay: ON (topRatio=" + cfg.App.OverlayTopRatio.ToString(CultureInfo.InvariantCulture) +
                                   ", voiceLang=" + cfg.App.Language +
                                   ", subtitleLang=" + cfg.App.SubtitleLanguage +
                                   ", loaded=" + string.Join(",", new List<string>(cfg.SubtitlesByLang.Keys).ToArray()) +
                                   ", sampleLoaded=" + string.Join(",", new List<string>(cfg.SampleSubtitlesByLang.Keys).ToArray()) + ")");
                    }
                    else
                    {
                        Logger.Log("Subtitle overlay: OFF");
                    }

                    using (AudioEngine audio = new AudioEngine(cfg, mute))
                    using (WsoEngine engine = new WsoEngine(cfg, audio, overlay))
                    using (TelemetryReceiver receiver = new TelemetryReceiver(cfg.App, engine.HandleEvent, !fromStart))
                    {
                        string systemSavePath = SaveLanguageReader.GetDefaultSystemSavePath();
                        DateTime lastSaveWriteUtc = DateTime.MinValue;
                        bool autoVoiceLang = ConfigLoader.IsAutoLanguage(cfg.App.Language);
                        bool autoSubtitleLang = ConfigLoader.IsAutoLanguage(cfg.App.SubtitleLanguage);

                        audio.LoadAll();

                        if (autoVoiceLang || autoSubtitleLang)
                        {
                            string initVoiceLang;
                            string initVoiceRaw;
                            string initSubLang;
                            string initSubRaw;
                            if (SaveLanguageReader.TryReadGameLanguages(
                                systemSavePath,
                                ref lastSaveWriteUtc,
                                out initVoiceLang,
                                out initVoiceRaw,
                                out initSubLang,
                                out initSubRaw))
                            {
                                if (autoVoiceLang && !string.IsNullOrEmpty(initVoiceLang))
                                {
                                    engine.SetDetectedVoiceLanguage(initVoiceLang, "System.sav VoiceLanguage=" + initVoiceRaw);
                                }
                                else if (autoVoiceLang)
                                {
                                    Logger.Log("[Audio] VoiceLanguage not found in System.sav; using default 'ja'");
                                }
                                if (autoSubtitleLang && !string.IsNullOrEmpty(initSubLang))
                                {
                                    engine.SetDetectedSubtitleLanguage(initSubLang, "System.sav SubtitleLanguage=" + initSubRaw);
                                }
                            }
                        }

                        receiver.Start();

                        ManualResetEvent exitEvent = new ManualResetEvent(false);
                        Action requestExit = delegate
                        {
                            exitEvent.Set();
                            if (overlay != null)
                            {
                                overlay.CloseSafe();
                            }
                        };
                        Console.CancelKeyPress += delegate (object sender, ConsoleCancelEventArgs e)
                        {
                            e.Cancel = true;
                            requestExit();
                        };

                        Timer padTimer = null;
                        bool lastPadDown = false;
                        if (cfg.App.FlareGamepadEnabled && !mute)
                        {
                            int padInterval = Math.Max(25, cfg.App.FlarePollIntervalMs);
                            padTimer = new Timer(delegate
                            {
                                if (!engine.ShouldPollFlareInput())
                                {
                                    lastPadDown = false;
                                    return;
                                }
                                bool down = NativeMethods.IsAnyGamepadL3R3Down();
                                if (down && !lastPadDown)
                                {
                                    engine.HandleFlareInputPress("gamepad_l3r3");
                                }
                                lastPadDown = down;
                            }, null, padInterval, padInterval);
                            Logger.Log("Flare input monitor: gamepad L3+R3 (" + padInterval + "ms interval)");
                        }

                        // ゲーム本体 (AceCombat8.exe) の終了監視および System.sav 言語設定変更への追従監視
                        bool gameSeen = false;
                        DateTime startedAt = DateTime.UtcNow;
                        Timer gameWatchTimer = null;
                        if (!noAutoExit || autoVoiceLang || autoSubtitleLang)
                        {
                            gameWatchTimer = new Timer(delegate
                            {
                                try
                                {
                                    // language="auto" / subtitleLanguage="auto" の場合はゲーム設定変更 (System.sav 更新) に追従
                                    if (autoVoiceLang || autoSubtitleLang)
                                    {
                                        string nextVoiceLang;
                                        string nextVoiceRaw;
                                        string nextSubLang;
                                        string nextSubRaw;
                                        if (SaveLanguageReader.TryReadGameLanguages(
                                            systemSavePath,
                                            ref lastSaveWriteUtc,
                                            out nextVoiceLang,
                                            out nextVoiceRaw,
                                            out nextSubLang,
                                            out nextSubRaw))
                                        {
                                            if (autoVoiceLang && !string.IsNullOrEmpty(nextVoiceLang))
                                            {
                                                engine.SetDetectedVoiceLanguage(nextVoiceLang, "System.sav VoiceLanguage=" + nextVoiceRaw);
                                            }
                                            if (autoSubtitleLang && !string.IsNullOrEmpty(nextSubLang))
                                            {
                                                engine.SetDetectedSubtitleLanguage(nextSubLang, "System.sav SubtitleLanguage=" + nextSubRaw);
                                            }
                                        }
                                    }

                                    if (noAutoExit)
                                    {
                                        return;
                                    }

                                    Process[] procs = Process.GetProcessesByName("AceCombat8");
                                    bool running = procs.Length > 0;
                                    for (int i = 0; i < procs.Length; i++)
                                    {
                                        procs[i].Dispose();
                                    }
                                    if (running)
                                    {
                                        gameSeen = true;
                                        return;
                                    }
                                    if (gameSeen)
                                    {
                                        Logger.Log("[WSO] AceCombat8.exe exited; shutting down.");
                                        requestExit();
                                        return;
                                    }
                                    if ((DateTime.UtcNow - startedAt).TotalSeconds > 60)
                                    {
                                        Logger.Log("[WSO] AceCombat8.exe not found; shutting down.");
                                        requestExit();
                                    }
                                }
                                catch
                                {
                                    // 一時エラーは無視
                                }
                            }, null, 2000, 2000);
                        }

                        Logger.Log("Ready. Companion will exit automatically when the game closes.");
                        if (overlay != null)
                        {
                            overlay.FormClosed += delegate { Application.ExitThread(); };
                            Application.Run();
                            overlay.Dispose();
                        }
                        else
                        {
                            exitEvent.WaitOne();
                        }

                        if (gameWatchTimer != null) gameWatchTimer.Dispose();
                        if (padTimer != null) padTimer.Dispose();
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Fatal error: " + ex);
                    Logger.Close();
                    return 1;
                }

                Logger.Log("Shutdown complete.");
                Logger.Close();
                return 0;
            }
        }
    }
}

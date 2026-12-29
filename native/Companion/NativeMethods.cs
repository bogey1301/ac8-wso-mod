// Win32 / winmm / user32 / XInput P/Invoke 定義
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
    [StructLayout(LayoutKind.Sequential)]
    internal struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal class WaveHeader
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    internal static class NativeMethods
    {
        public const uint WHDR_DONE = 0x00000001;

        [DllImport("winmm.dll")]
        public static extern int waveOutOpen(
            out IntPtr hWaveOut,
            int uDeviceID,
            ref WaveFormatEx lpFormat,
            IntPtr dwCallback,
            IntPtr dwInstance,
            int dwFlags);

        [DllImport("winmm.dll")]
        public static extern int waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll")]
        public static extern int waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll")]
        public static extern int waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);

        [DllImport("winmm.dll")]
        public static extern int waveOutReset(IntPtr hWaveOut);

        [DllImport("winmm.dll")]
        public static extern int waveOutClose(IntPtr hWaveOut);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags);

        public const ushort XINPUT_GAMEPAD_LEFT_THUMB = 0x0040;
        public const ushort XINPUT_GAMEPAD_RIGHT_THUMB = 0x0080;

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputGamepad
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct XInputState
        {
            public uint dwPacketNumber;
            public XInputGamepad Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState14(uint dwUserIndex, out XInputState pState);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState910(uint dwUserIndex, out XInputState pState);

        private static int _xinputMode = 0;

        public static bool IsAnyGamepadL3R3Down()
        {
            if (_xinputMode == -1) return false;
            const ushort bothMask = (ushort)(XINPUT_GAMEPAD_LEFT_THUMB | XINPUT_GAMEPAD_RIGHT_THUMB);

            for (uint i = 0; i < 4; i++)
            {
                XInputState st;
                uint rc;
                try
                {
                    if (_xinputMode == 0 || _xinputMode == 1)
                    {
                        rc = XInputGetState14(i, out st);
                        _xinputMode = 1;
                    }
                    else
                    {
                        rc = XInputGetState910(i, out st);
                    }
                }
                catch (DllNotFoundException)
                {
                    if (_xinputMode == 0 || _xinputMode == 1)
                    {
                        try
                        {
                            rc = XInputGetState910(i, out st);
                            _xinputMode = 2;
                        }
                        catch
                        {
                            _xinputMode = -1;
                            return false;
                        }
                    }
                    else
                    {
                        _xinputMode = -1;
                        return false;
                    }
                }
                catch
                {
                    _xinputMode = -1;
                    return false;
                }

                if (rc == 0 && (st.Gamepad.wButtons & bothMask) == bothMask)
                {
                    return true;
                }
            }
            return false;
        }
    }
}

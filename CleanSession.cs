using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace CleanMyKeyboard
{
    [Flags]
    internal enum Devices { Keyboard = 1, Mouse = 2 }

    internal enum FinishReason { None, TimedOut, Emergency, Cancelled, Busy, Error }

    internal sealed class CleanSession
    {
        private const int KeyboardHook = 13, MouseHook = 14;
        private const uint TimerMessage = 0x0113, HotkeyMessage = 0x0312, QuitMessage = 0x0012;
        private const int UnlockHotkey = 1;
        private const uint ControlAltNoRepeat = 0x4003;
        private readonly Devices devices;
        private readonly HookProc keyboardProc, mouseProc;
        private readonly UnlockGesture unlock = new UnlockGesture();
        private IntPtr keyboard, mouse;
        private int threadId, requested, result, finished;
        private long deadline;

        public int Duration { get; private set; }
        public string Error { get; private set; }
        public bool Active { get { return Volatile.Read(ref deadline) != 0 && Reason == FinishReason.None; } }
        public bool Finished { get { return Volatile.Read(ref finished) != 0; } }
        public FinishReason Reason { get { return (FinishReason)Volatile.Read(ref result); } }
        public double SecondsLeft
        {
            get
            {
                long end = Volatile.Read(ref deadline);
                return end == 0 ? Duration : Math.Max(0, (end - Stopwatch.GetTimestamp()) / (double)Stopwatch.Frequency);
            }
        }

        public CleanSession(Devices devices, int seconds)
        {
            if (devices == 0 || (devices & ~(Devices.Keyboard | Devices.Mouse)) != 0)
                throw new ArgumentOutOfRangeException("devices");
            if (seconds < 1 || seconds > 60) throw new ArgumentOutOfRangeException("seconds");
            this.devices = devices;
            Duration = seconds;
            keyboardProc = OnKeyboard;
            mouseProc = OnMouse;
        }

        public void Start()
        {
            new Thread(Run) { IsBackground = true, Name = "Temporary input pause" }.Start();
        }

        public void Cancel()
        {
            Interlocked.Exchange(ref requested, 1);
            int target = Volatile.Read(ref threadId);
            if (target != 0) PostThreadMessage((uint)target, QuitMessage, UIntPtr.Zero, IntPtr.Zero);
        }

        private void Run()
        {
            UIntPtr timer = UIntPtr.Zero;
            bool hotkey = false;
            try
            {
                Message message;
                PeekMessage(out message, IntPtr.Zero, 0, 0, 0);
                Volatile.Write(ref threadId, (int)GetCurrentThreadId());
                if (Volatile.Read(ref requested) != 0) return;

                timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 30, IntPtr.Zero);
                if (timer == UIntPtr.Zero) ThrowLastError();
                IntPtr module = GetModuleHandle(null);
                if (devices.HasFlag(Devices.Keyboard))
                {
                    keyboard = SetWindowsHookEx(KeyboardHook, keyboardProc, module, 0);
                    if (keyboard == IntPtr.Zero) ThrowLastError();
                }
                if (devices.HasFlag(Devices.Mouse))
                {
                    mouse = SetWindowsHookEx(MouseHook, mouseProc, module, 0);
                    if (mouse == IntPtr.Zero) ThrowLastError();
                }
                if (keyboard == IntPtr.Zero)
                {
                    hotkey = RegisterHotKey(IntPtr.Zero, UnlockHotkey, ControlAltNoRepeat, UnlockGesture.Key);
                    if (!hotkey) ThrowLastError();
                }

                if (KeysHeld())
                {
                    SetReason(FinishReason.Busy);
                    return;
                }
                Volatile.Write(ref deadline, Stopwatch.GetTimestamp() + Duration * Stopwatch.Frequency);

                int read;
                while ((read = GetMessage(out message, IntPtr.Zero, 0, 0)) > 0)
                {
                    if (message.Id == HotkeyMessage && message.WParam.ToUInt32() == UnlockHotkey)
                    {
                        SetReason(FinishReason.Emergency);
                        break;
                    }
                    if (message.Id == TimerMessage && ShouldRelease()) break;
                }
                if (read == -1) ThrowLastError();
            }
            catch (Win32Exception error)
            {
                Error = error.Message;
                SetReason(FinishReason.Error);
            }
            finally
            {
                if (mouse != IntPtr.Zero) UnhookWindowsHookEx(mouse);
                if (keyboard != IntPtr.Zero) UnhookWindowsHookEx(keyboard);
                if (hotkey) UnregisterHotKey(IntPtr.Zero, UnlockHotkey);
                if (timer != UIntPtr.Zero) KillTimer(IntPtr.Zero, timer);
                Volatile.Write(ref threadId, 0);
                SetReason(FinishReason.Cancelled);
                Volatile.Write(ref finished, 1);
            }
        }

        private static void ThrowLastError() { throw new Win32Exception(Marshal.GetLastWin32Error()); }

        private bool KeysHeld()
        {
            if (devices.HasFlag(Devices.Mouse))
            {
                for (int key = 1; key <= 6; key++)
                    if (key != 3 && GetAsyncKeyState(key) < 0) return true;
            }
            if (devices.HasFlag(Devices.Keyboard))
            {
                for (int key = 8; key < 255; key++)
                    if (GetAsyncKeyState(key) < 0) return true;
            }
            return false;
        }

        private void SetReason(FinishReason reason)
        {
            Interlocked.CompareExchange(ref result, (int)reason, (int)FinishReason.None);
        }

        private bool ShouldRelease()
        {
            if (Volatile.Read(ref requested) != 0 || Reason != FinishReason.None) return true;
            long end = Volatile.Read(ref deadline);
            if (end == 0 || Stopwatch.GetTimestamp() < end) return false;
            SetReason(FinishReason.TimedOut);
            return true;
        }

        private bool IsBlocking()
        {
            if (Volatile.Read(ref deadline) == 0) return false;
            if (!ShouldRelease()) return true;
            PostQuitMessage(0);
            return false;
        }

        private IntPtr OnKeyboard(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code < 0 || !IsBlocking())
                return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);

            int key = Marshal.ReadInt32(lParam);
            int flags = Marshal.ReadInt32(lParam, 8);
            if ((flags & 0x10) == 0 && unlock.KeyChanged(key, (flags & 0x80) == 0))
            {
                SetReason(FinishReason.Emergency);
                PostQuitMessage(0);
            }
            return new IntPtr(1);
        }

        private IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            return code >= 0 && IsBlocking()
                ? new IntPtr(1) : CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Message
        {
            public IntPtr Window;
            public uint Id;
            public UIntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public int X, Y;
            public uint Private;
        }

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int type, HookProc procedure, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PeekMessage(out Message message, IntPtr window, uint min, uint max, uint remove);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostThreadMessage(uint thread, uint msg, UIntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern void PostQuitMessage(int exitCode);
        [DllImport("user32.dll", SetLastError = true)] private static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint ms, IntPtr proc);
        [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr window, UIntPtr id);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, int key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    }

    internal sealed class UnlockGesture
    {
        public const int Key = 0x79; // F10
        private int modifiers;

        public bool KeyChanged(int key, bool down)
        {
            int bit;
            switch (key)
            {
                case 0x11:
                case 0xA2: bit = 1; break;
                case 0xA3: bit = 2; break;
                case 0x12:
                case 0xA4: bit = 4; break;
                case 0xA5: bit = 8; break;
                default: return key == Key && down && (modifiers & 3) != 0 && (modifiers & 12) != 0;
            }
            if (down) modifiers |= bit;
            else modifiers &= ~bit;
            return false;
        }
    }
}

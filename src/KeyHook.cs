using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Shade
{
    /// <summary>
    /// Low-level keyboard watcher for keys Windows can't register as hotkeys:
    ///   Left Alt + AltGr (either order)       → AltAltGr (open / close the bar, when AltAltGrEnabled)
    ///   AltGr held ≥ 380 ms, nothing else     → Hold        (when CaptureEnabled)
    ///   AltGr tapped twice quickly            → DoubleTap   (when CaptureEnabled)
    ///   AltGr + ComboVk                       → Combo       (the water card; the key is swallowed)
    /// AltGr + any other key is left alone, so typing special characters still works.
    /// </summary>
    sealed class KeyHook : IDisposable
    {
        const int VK_LMENU = 0xA4, VK_RMENU = 0xA5, VK_LCONTROL = 0xA2;
        readonly Native.HookProc _proc;
        IntPtr _h;
        readonly Timer _hold = new Timer { Interval = 380 };
        readonly Stopwatch _sw = Stopwatch.StartNew();
        bool _down, _other, _fired, _lalt;
        long _downAt, _lastTap;

        public bool CaptureEnabled, AltAltGrEnabled = true;
        /// <summary>Key that, pressed with AltGr held, raises <see cref="Combo"/>; 0 — none.</summary>
        public int ComboVk;
        bool _eatUp;
        long _downSeen;   // the last AltGr key-down; Windows repeats it while the key is held

        /// <summary>
        /// The release of AltGr can happen where the hook doesn't see it (a UAC prompt, the lock screen). Then _down is
        /// a leftover: the system says the key is up, or it stopped repeating long ago.
        /// </summary>
        void DropStaleAltGr(long now)
        {
            if (!_down || (now - _downSeen < 5000 && Native.GetAsyncKeyState(VK_RMENU) < 0)) return;
            _down = false;
            _hold.Stop();
        }

        // Test mode (SHADE_DEBUG=1) also accepts synthesized keys, so scripted demos can press AltGr.
        // Our own masking key (0xE8) is always ignored.
        static readonly bool AcceptInjected = Environment.GetEnvironmentVariable("SHADE_DEBUG") == "1";
        public event Action Hold, DoubleTap, AltAltGr, Combo;

        public KeyHook()
        {
            _proc = Callback;
            _hold.Tick += (s, e) =>
            {
                _hold.Stop();
                if (_down && !_other && !_fired && CaptureEnabled) { _fired = true; _lastTap = 0; Hold?.Invoke(); }
            };
            _h = Native.SetWindowsHookEx(13, _proc, Native.GetModuleHandle(null), 0);
        }

        public bool Installed => _h != IntPtr.Zero;

        static void Mask()
        {
            // A neutral key in between stops a lone Alt from opening app menus.
            Native.keybd_event(0xE8, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0xE8, 0, 2, UIntPtr.Zero);
        }

        IntPtr Callback(int code, IntPtr w, IntPtr l)
        {
            if (code >= 0)
            {
                var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(Native.KBDLLHOOKSTRUCT));
                bool injected = (k.flags & 0x10) != 0, up = (k.flags & 0x80) != 0;
                if (!injected || (AcceptInjected && k.vkCode != 0xE8))
                {
                    long now = _sw.ElapsedMilliseconds;
                    if (!up) DropStaleAltGr(now);
                    if (k.vkCode == VK_LMENU)
                    {
                        if (!up)
                        {
                            if (!_lalt)
                            {
                                _lalt = true;
                                if (_down) { _other = true; _hold.Stop(); _lastTap = 0; Mask(); if (AltAltGrEnabled) Post(AltAltGr); }
                            }
                        }
                        else _lalt = false;
                    }
                    else if (k.vkCode == VK_RMENU)
                    {
                        if (!up)
                        {
                            _downSeen = now;
                            if (!_down)
                            {
                                _down = true; _other = false; _fired = false; _downAt = now;
                                Mask();
                                if (_lalt) { _other = true; _lastTap = 0; if (AltAltGrEnabled) Post(AltAltGr); }
                                else if (CaptureEnabled) { _hold.Stop(); _hold.Start(); }
                            }
                        }
                        else if (_down)
                        {
                            _down = false;
                            _hold.Stop();
                            if (CaptureEnabled && !_other && !_fired && now - _downAt < 350)
                            {
                                if (_lastTap > 0 && now - _lastTap < 420) { _lastTap = 0; Post(DoubleTap); }
                                else _lastTap = now;
                            }
                            else _lastTap = 0;
                        }
                    }
                    else if (ComboVk != 0 && k.vkCode == ComboVk && (_down || (up && _eatUp)))
                    {
                        // AltGr + the combo key: ours, so the app underneath never sees it
                        if (!up) { _other = true; _hold.Stop(); _lastTap = 0; if (!_eatUp) Post(Combo); _eatUp = true; }   // auto-repeat fires once
                        else _eatUp = false;
                        return (IntPtr)1;
                    }
                    else if (!up && !(k.vkCode == VK_LCONTROL && (k.scanCode & 0x200) != 0))
                    {
                        // any real key (AltGr's synthetic Ctrl excluded)
                        if (_down) { _other = true; _hold.Stop(); }
                        _lastTap = 0;
                    }
                }
            }
            return Native.CallNextHookEx(_h, code, w, l);
        }

        static void Post(Action a)
        {
            if (a == null) return;
            // Leave the hook immediately; do the work on the next message-loop turn.
            var t = new Timer { Interval = 1 };
            t.Tick += (s, e) => { t.Stop(); t.Dispose(); a(); };
            t.Start();
        }

        public void Dispose()
        {
            if (_h != IntPtr.Zero) { Native.UnhookWindowsHookEx(_h); _h = IntPtr.Zero; }
            _hold.Dispose();
        }
    }
}

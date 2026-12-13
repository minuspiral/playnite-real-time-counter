using Playnite.SDK;
using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// 不可視のメッセージ専用ウィンドウを作って Win32 グローバルホットキーを受け取る。
    /// </summary>
    public class GlobalHotkey : IDisposable
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly int _id;
        private readonly uint _modifiers;
        private readonly uint _vk;
        private readonly Action _onPress;

        private HwndSource _source;
        private bool _registered;

        public GlobalHotkey(int id, uint modifiers, uint vk, Action onPress)
        {
            _id = id;
            _modifiers = modifiers | MOD_NOREPEAT;
            _vk = vk;
            _onPress = onPress;
        }

        /// <summary>
        /// "Shift+Alt+O" / "Ctrl+Shift+R" / "Win+Pause" / "F11" 等の文字列をパースする。
        /// 成功時 true。修飾キーは MOD_*, vk は仮想キーコード。
        /// </summary>
        public static bool TryParse(string text, out uint modifiers, out uint vk)
        {
            modifiers = 0; vk = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            foreach (var raw in text.Split('+'))
            {
                var part = raw.Trim().ToUpperInvariant();
                if (part.Length == 0) continue;

                switch (part)
                {
                    case "ALT": modifiers |= MOD_ALT; continue;
                    case "SHIFT": modifiers |= MOD_SHIFT; continue;
                    case "CTRL":
                    case "CONTROL": modifiers |= MOD_CONTROL; continue;
                    case "WIN":
                    case "WINDOWS": modifiers |= MOD_WIN; continue;
                    case "PAUSE":
                    case "BREAK": vk = 0x13; continue;
                    case "SCROLL":
                    case "SCROLLLOCK": vk = 0x91; continue;
                    case "INSERT":
                    case "INS": vk = 0x2D; continue;
                    case "DELETE":
                    case "DEL": vk = 0x2E; continue;
                    case "HOME": vk = 0x24; continue;
                    case "END": vk = 0x23; continue;
                    case "PAGEUP":
                    case "PGUP": vk = 0x21; continue;
                    case "PAGEDOWN":
                    case "PGDN": vk = 0x22; continue;
                    case "SPACE": vk = 0x20; continue;
                }

                // F1..F24
                if (part.Length >= 2 && part[0] == 'F' && int.TryParse(part.Substring(1), out var fn) && fn >= 1 && fn <= 24)
                {
                    vk = (uint)(0x6F + fn); // VK_F1 = 0x70 -> 0x6F + 1
                    continue;
                }
                // 単一文字 / 数字
                if (part.Length == 1)
                {
                    vk = part[0]; // 'A'..'Z' / '0'..'9' の VK は ASCII と同じ
                    continue;
                }
            }
            return vk != 0;
        }

        /// <summary>UI スレッドから呼ぶこと。</summary>
        public bool Register()
        {
            if (_registered) return true;
            try
            {
                var p = new HwndSourceParameters("RTC_Hotkey")
                {
                    WindowStyle = 0,
                    ExtendedWindowStyle = 0,
                    Width = 0, Height = 0,
                    PositionX = 0, PositionY = 0,
                    ParentWindow = new IntPtr(-3) // HWND_MESSAGE: message-only window
                };
                _source = new HwndSource(p);
                _source.AddHook(WndProc);

                _registered = RegisterHotKey(_source.Handle, _id, _modifiers, _vk);
                if (_registered)
                {
                    Logger.Info($"[RTC] Hotkey registered (id=0x{_id:X8} mod=0x{_modifiers:X} vk=0x{_vk:X})");
                }
                else
                {
                    var err = Marshal.GetLastWin32Error();
                    Logger.Warn($"[RTC] RegisterHotKey failed err={err} (mod=0x{_modifiers:X} vk=0x{_vk:X}). 他のアプリと衝突している可能性。");
                }
                return _registered;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] GlobalHotkey.Register failed");
                return false;
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == _id)
            {
                Logger.Info($"[RTC] Hotkey fired (id=0x{_id:X8})");
                try { _onPress?.Invoke(); } catch (Exception ex) { Logger.Error(ex, "[RTC] hotkey callback failed"); }
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            try
            {
                if (_registered && _source != null)
                {
                    UnregisterHotKey(_source.Handle, _id);
                }
                _registered = false;
                _source?.RemoveHook(WndProc);
                _source?.Dispose();
                _source = null;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] GlobalHotkey.Dispose failed");
            }
        }
    }
}

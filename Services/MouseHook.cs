using Playnite.SDK;
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// 低レベルマウスフック (WH_MOUSE_LL) で全てのマウスイベントを取得する。
    /// GetAsyncKeyState は他プロセスが「前回以降に押下」の低位ビットを消費することがあり
    /// ストリーミング下では信頼できないため、こちらをクリック検出の主軸にする。
    ///
    /// フックはメッセージポンプを持つスレッド (Playnite UI スレッド) で SetWindowsHookEx する。
    /// </summary>
    public static class MouseHook
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private const int WH_MOUSE_LL = 14;

        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_XBUTTONDOWN = 0x020B;
        private const int WM_MOUSEWHEEL  = 0x020A;
        private const int WM_MOUSEHWHEEL = 0x020E;

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        // ガベコレで延命させないと SetWindowsHookEx 後にコールバックが解放される
        private static LowLevelMouseProc _proc;
        private static IntPtr _hookHandle = IntPtr.Zero;

        private static long _lastClickTicks;

        /// <summary>最後にクリック/ホイール イベントが発生した UTC 時刻。</summary>
        public static DateTime LastClickUtc =>
            new DateTime(Interlocked.Read(ref _lastClickTicks), DateTimeKind.Utc);

        public static bool IsInstalled => _hookHandle != IntPtr.Zero;

        /// <summary>UI スレッド (メッセージポンプあり) から呼び出すこと。</summary>
        public static bool Install()
        {
            if (_hookHandle != IntPtr.Zero) return true;
            try
            {
                _proc = HookCallback;
                var hMod = GetModuleHandle(null);
                _hookHandle = SetWindowsHookEx(WH_MOUSE_LL, _proc, hMod, 0);
                if (_hookHandle == IntPtr.Zero)
                {
                    var err = Marshal.GetLastWin32Error();
                    Logger.Warn($"[RTC] SetWindowsHookEx(WH_MOUSE_LL) failed err={err}");
                    _proc = null;
                    return false;
                }
                Logger.Info("[RTC] Low-level mouse hook installed.");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] MouseHook.Install failed");
                return false;
            }
        }

        public static void Uninstall()
        {
            try
            {
                if (_hookHandle != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookHandle);
                    _hookHandle = IntPtr.Zero;
                }
                _proc = null;
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] MouseHook.Uninstall: {ex.Message}");
            }
        }

        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN ||
                    msg == WM_MBUTTONDOWN || msg == WM_XBUTTONDOWN ||
                    msg == WM_MOUSEWHEEL || msg == WM_MOUSEHWHEEL)
                {
                    Interlocked.Exchange(ref _lastClickTicks, DateTime.UtcNow.Ticks);
                }
            }
            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }
    }
}

using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// 1秒ごとに「ゲームがアクティブにプレイされているか」を判定し、
    /// アクティブ秒数を加算するバックグラウンドトラッカー。
    ///
    /// アクティブとみなす条件 (両方を満たすときのみ加算):
    ///   1. 直近 N 秒以内に入力がある
    ///      - 入力モード: キーボード/マウス (GetLastInputInfo) またはゲームパッド (XInput)
    ///      - カーソルモード: カーソル移動、クリック/ホイール、キーボード、ゲームパッド
    ///   2. ゲームのプロセスがフォアグラウンドにある (オプション、既定 ON。カーソルモードでは見ない)
    ///
    /// 1 によって「ゲームを起動したまま放置」してもカウントが止まる。
    /// </summary>
    public class ActivityTracker
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private readonly HashSet<int> _trackedPids;
        private readonly HashSet<string> _trackedProcessNames;
        private readonly int _idleThresholdSeconds;
        private readonly bool _requireForeground;
        private readonly bool _bypassIdleDuringStreaming;
        private readonly bool _alwaysUseCursorIdle;
        private readonly int _cursorJitterPx;
        private readonly bool _detectGamepad;
        private readonly bool _keyboardInCursorMode;
        private readonly string[] _extraStreamingProcesses;
        private DateTime _lastDiagLogUtc = DateTime.MinValue;

        private Timer _timer;
        private DateTime _lastTickUtc;
        private long _activeSeconds;
        private long _totalElapsedSeconds;
        private bool _wasActiveLastTick;
        private readonly object _lock = new object();

        // ストリーミング中のアイドル判定用 (カーソル位置)
        private POINT _lastCursorPos;
        private DateTime _lastCursorMoveUtc = DateTime.UtcNow;
        // 直近の位置サンプル (時刻, 位置)。スライディングウィンドウのバウンディングボックスで判定する
        private readonly LinkedList<Tuple<DateTime, POINT>> _recentCursorSamples = new LinkedList<Tuple<DateTime, POINT>>();
        private const double CursorWindowSeconds = 3.0;

        public DateTime StartedAtUtc { get; private set; }
        public ulong ActiveSeconds => (ulong)Interlocked.Read(ref _activeSeconds);
        public ulong TotalElapsedSeconds => (ulong)Interlocked.Read(ref _totalElapsedSeconds);
        public ulong IdleSeconds => TotalElapsedSeconds > ActiveSeconds
            ? TotalElapsedSeconds - ActiveSeconds : 0UL;
        public bool IsActive => _wasActiveLastTick;

        /// <summary>アクティブ/非アクティブの遷移を通知。UIスレッドではないので注意。</summary>
        public event Action<bool> ActiveStateChanged;

        public ActivityTracker(
            IEnumerable<int> trackedPids,
            int idleThresholdSeconds,
            bool requireForeground,
            bool bypassIdleDuringStreaming = false,
            IEnumerable<string> extraStreamingProcesses = null,
            bool alwaysUseCursorIdle = false,
            int cursorJitterPx = 3,
            bool detectGamepad = true,
            bool keyboardInCursorMode = true)
        {
            _trackedPids = new HashSet<int>();
            _trackedProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (trackedPids != null)
            {
                foreach (var pid in trackedPids)
                {
                    if (pid > 0)
                    {
                        _trackedPids.Add(pid);
                        try
                        {
                            var p = Process.GetProcessById(pid);
                            if (!string.IsNullOrEmpty(p.ProcessName))
                            {
                                _trackedProcessNames.Add(p.ProcessName);
                            }
                        }
                        catch
                        {
                            // プロセスがすでに終了している場合は名前を取れないが致命的ではない
                        }
                    }
                }
            }

            _idleThresholdSeconds = Math.Max(0, idleThresholdSeconds);
            _requireForeground = requireForeground;
            _bypassIdleDuringStreaming = bypassIdleDuringStreaming;
            _extraStreamingProcesses = extraStreamingProcesses?.ToArray() ?? Array.Empty<string>();
            _alwaysUseCursorIdle = alwaysUseCursorIdle;
            _cursorJitterPx = Math.Max(0, cursorJitterPx);
            _detectGamepad = detectGamepad;
            _keyboardInCursorMode = keyboardInCursorMode;
        }

        public void Start()
        {
            StartedAtUtc = DateTime.UtcNow;
            _lastTickUtc = StartedAtUtc;
            _wasActiveLastTick = true;
            InputActivity.Acquire();
            _timer = new Timer(Tick, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            Logger.Info($"[RTC] Tracker started. pids=[{string.Join(",", _trackedPids)}] " +
                        $"idleThreshold={_idleThresholdSeconds}s requireForeground={_requireForeground}");
        }

        public void Stop()
        {
            if (_timer != null) InputActivity.Release();
            _timer?.Dispose();
            _timer = null;
            Logger.Info($"[RTC] Tracker stopped. active={ActiveSeconds}s total={TotalElapsedSeconds}s");
        }

        private void Tick(object state)
        {
            // タイマーコールバックの再入を防ぐ
            if (!Monitor.TryEnter(_lock)) return;
            try
            {
                var now = DateTime.UtcNow;
                var deltaSec = (now - _lastTickUtc).TotalSeconds;
                _lastTickUtc = now;

                // スリープ復帰直後など、極端に大きな delta は信用しない
                if (deltaSec <= 0) return;
                if (deltaSec > 5) deltaSec = 1;

                Interlocked.Add(ref _totalElapsedSeconds, (long)Math.Round(deltaSec));

                var isActive = IsActiveNow();
                if (isActive)
                {
                    Interlocked.Add(ref _activeSeconds, (long)Math.Round(deltaSec));
                }

                if (isActive != _wasActiveLastTick)
                {
                    _wasActiveLastTick = isActive;
                    try { ActiveStateChanged?.Invoke(isActive); } catch { }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Tick error: {ex.Message}");
            }
            finally
            {
                Monitor.Exit(_lock);
            }
        }

        private DateTime _lastMoveLogUtc = DateTime.MinValue;
        private int _maxDxLastWindow;
        private int _maxDyLastWindow;
        private int _moveCountLastWindow;

        private bool IsActiveNow()
        {
            bool streaming = StreamingDetector.IsStreaming(_extraStreamingProcesses);
            bool useCursor = _alwaysUseCursorIdle || (_bypassIdleDuringStreaming && streaming);

            if (_idleThresholdSeconds > 0)
            {
                int idle;
                POINT pos = default;
                bool havePos = false;
                if (useCursor)
                {
                    havePos = GetCursorPos(out pos);
                    idle = GetCursorIdleSecondsWithStats(pos, havePos);
                }
                else
                {
                    idle = GetIdleSeconds();
                }

                // ゲームパッド (XInput) は GetLastInputInfo に反映されないので、どちらのモードでも別途見る
                var now = DateTime.UtcNow;
                int padIdle = SecondsSince(now, InputActivity.LastGamepadUtc);
                int keyIdle = SecondsSince(now, InputActivity.LastKeyboardUtc);
                if (_detectGamepad) idle = Math.Min(idle, padIdle);
                // カーソルモードは GetLastInputInfo を使わないため、キーボードも別途見る
                if (useCursor && _keyboardInCursorMode) idle = Math.Min(idle, keyIdle);

                // 30秒ごとに診断ログ
                if ((now - _lastDiagLogUtc).TotalSeconds >= 30)
                {
                    _lastDiagLogUtc = now;
                    string posStr = useCursor && havePos ? $"pos=({pos.X},{pos.Y})" : "pos=N/A";
                    string moveStats = useCursor
                        ? $"moves={_moveCountLastWindow} maxDx={_maxDxLastWindow} maxDy={_maxDyLastWindow}"
                        : "";
                    var hookAge = useCursor && MouseHook.IsInstalled
                        ? $" lastClick={Math.Round((now - MouseHook.LastClickUtc).TotalSeconds)}s"
                        : "";
                    var hookState = useCursor
                        ? $" hook={(MouseHook.IsInstalled ? "ON" : "OFF")}"
                        : "";
                    var padState = _detectGamepad
                        ? $" pad={(InputActivity.GamepadConnected ? FormatAge(padIdle) : "none")}"
                        : "";
                    var keyState = useCursor && _keyboardInCursorMode ? $" key={FormatAge(keyIdle)}" : "";
                    Logger.Info($"[RTC] mode={(useCursor ? "Cursor" : "Input")} streaming={streaming} {posStr} idle={idle}s threshold={_idleThresholdSeconds}s jitter={_cursorJitterPx}px {moveStats}{hookState}{hookAge}{padState}{keyState}".Trim());
                    _moveCountLastWindow = 0;
                    _maxDxLastWindow = 0;
                    _maxDyLastWindow = 0;
                }

                if (idle > _idleThresholdSeconds) return false;
            }

            // フォアグラウンド判定: カーソルモード中はスキップ
            // (ストリーミング中はホストの前面にゲームが来ないことが多く、
            //  カーソル/クリック検出自体がユーザー操作の証拠なので)
            if (_requireForeground && !useCursor)
            {
                if (!IsGameWindowFocused()) return false;
            }

            return true;
        }

        private static int SecondsSince(DateTime now, DateTime then)
        {
            var seconds = (now - then).TotalSeconds;
            if (seconds < 0) return 0;
            return seconds > int.MaxValue ? int.MaxValue : (int)seconds;
        }

        private static string FormatAge(int seconds)
        {
            // 一度も入力がないときは巨大な値になるので "never" と出す
            return seconds > 365 * 24 * 3600 ? "never" : seconds + "s";
        }

        /// <summary>
        /// マウスカーソルが最後に「ジッタを超える移動」または「ボタン操作」をしてからの秒数。
        ///
        /// 単純な「現在位置 vs 直前位置」比較だと、サブピクセル/秒レベルの単調ドリフトが
        /// 長時間で累積して誤発火する。これを避けるため、直近 N 秒間の位置サンプル群の
        /// バウンディングボックス幅が閾値を超えたかどうかで判定する。
        /// 加えて、マウスボタン (左/右/中/X1/X2) の押下状態を GetAsyncKeyState で確認し、
        /// カーソル移動なしのクリックでもアイドル解除する。
        /// </summary>
        private int GetCursorIdleSecondsWithStats(POINT current, bool havePos)
        {
            var now = DateTime.UtcNow;

            // 1. 低レベルマウスフックで検出したクリック (2秒以内) があれば即アクティブ
            //    フックが効かない環境のフォールバックとして GetAsyncKeyState も併用
            var sinceClick = (now - MouseHook.LastClickUtc).TotalSeconds;
            if ((MouseHook.IsInstalled && sinceClick < 2.0) || AnyMouseButtonActive())
            {
                _moveCountLastWindow++;
                if (havePos) _lastCursorPos = current;
                _lastCursorMoveUtc = now;
                return 0;
            }

            if (!havePos) return (int)(now - _lastCursorMoveUtc).TotalSeconds;

            // 2. 直近サンプルに追加し、ウィンドウ外を捨てる
            _recentCursorSamples.AddLast(Tuple.Create(now, current));
            while (_recentCursorSamples.First != null &&
                   (now - _recentCursorSamples.First.Value.Item1).TotalSeconds > CursorWindowSeconds)
            {
                _recentCursorSamples.RemoveFirst();
            }

            // 3. バウンディングボックス判定
            int minX = current.X, maxX = current.X, minY = current.Y, maxY = current.Y;
            foreach (var s in _recentCursorSamples)
            {
                var p = s.Item2;
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }
            var dx = maxX - minX;
            var dy = maxY - minY;

            if (dx > _maxDxLastWindow) _maxDxLastWindow = dx;
            if (dy > _maxDyLastWindow) _maxDyLastWindow = dy;

            if (dx > _cursorJitterPx || dy > _cursorJitterPx)
            {
                _moveCountLastWindow++;
                _lastCursorPos = current;
                _lastCursorMoveUtc = now;
                return 0;
            }
            return (int)(now - _lastCursorMoveUtc).TotalSeconds;
        }

        // VK_LBUTTON=0x01, VK_RBUTTON=0x02, VK_MBUTTON=0x04, VK_XBUTTON1=0x05, VK_XBUTTON2=0x06
        private static readonly int[] MouseButtonVKs = { 0x01, 0x02, 0x04, 0x05, 0x06 };

        /// <summary>
        /// マウスボタンが現在押されているか、もしくは前回呼び出しから押下があったかを返す。
        /// GetAsyncKeyState の high bit (現在押下中) と low bit (前回以降に押下) の両方を確認。
        /// </summary>
        private static bool AnyMouseButtonActive()
        {
            try
            {
                foreach (var vk in MouseButtonVKs)
                {
                    if (GetAsyncKeyState(vk) != 0) return true;
                }
            }
            catch { /* best-effort */ }
            return false;
        }

        private bool IsGameWindowFocused()
        {
            // トラッキング対象がまったく取れていない場合は前面チェックを諦め、入力検知のみに任せる
            if (_trackedPids.Count == 0 && _trackedProcessNames.Count == 0) return true;

            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return false;

            if (_trackedPids.Contains((int)pid)) return true;

            try
            {
                var p = Process.GetProcessById((int)pid);
                if (_trackedProcessNames.Contains(p.ProcessName)) return true;
            }
            catch
            {
                // プロセス取得失敗 → 一致しない扱い
            }

            return false;
        }

        private static int GetIdleSeconds()
        {
            var info = new LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref info)) return 0;

            // Environment.TickCount は32bit signed (約49.7日でラップ)
            // dwTime は uint なので unsigned 差で計算
            uint envTicks = (uint)Environment.TickCount;
            uint idleMs = envTicks - info.dwTime;
            return (int)(idleMs / 1000);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
    }
}

using Playnite.SDK;
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// ゲームパッド (XInput) とキーボードの入力を 50ms 間隔で監視し、最後に入力があった時刻を保持する。
    ///
    /// GetLastInputInfo は XInput の入力を拾わないため、パッドで遊ぶとアイドル扱いになってしまう。
    /// またカーソルモードではキーボードを見ていなかった。その両方を補う。
    /// 記録するのは「入力があった時刻」だけで、どのキーが押されたかは保持しない。
    /// </summary>
    public static class InputActivity
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private const int PollMs = 50;
        private const int ReprobeTicks = 40; // 未接続スロットは 2 秒に 1 回だけ確認する

        private static readonly object Gate = new object();
        private static readonly object PollLock = new object();
        private static Timer _timer;
        private static int _users;

        private static long _lastPadTicks;
        private static long _lastKeyTicks;
        private static int _xinputDll; // 0 = xinput1_4, 1 = xinput9_1_0, -1 = 利用不可
        private static readonly int[] SlotWait = new int[4];
        private static readonly ushort[] PrevButtons = new ushort[4];
        private static volatile bool _padConnected;

        public static volatile bool PollGamepad = true;
        public static volatile bool PollKeyboard = true;

        public static DateTime LastGamepadUtc => new DateTime(Interlocked.Read(ref _lastPadTicks), DateTimeKind.Utc);
        public static DateTime LastKeyboardUtc => new DateTime(Interlocked.Read(ref _lastKeyTicks), DateTimeKind.Utc);
        public static bool GamepadConnected => _padConnected;

        /// <summary>監視を開始する (参照カウント式)。</summary>
        public static void Acquire()
        {
            lock (Gate)
            {
                _users++;
                if (_timer == null)
                {
                    _timer = new Timer(Poll, null, PollMs, PollMs);
                    Logger.Info("[RTC] Input polling started.");
                }
            }
        }

        public static void Release()
        {
            lock (Gate)
            {
                if (_users > 0) _users--;
                if (_users == 0 && _timer != null)
                {
                    _timer.Dispose();
                    _timer = null;
                    Logger.Info("[RTC] Input polling stopped.");
                }
            }
        }

        private static void Poll(object state)
        {
            if (!Monitor.TryEnter(PollLock)) return;
            try
            {
                if (PollGamepad) PollPads();
                if (PollKeyboard) PollKeys();
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Input poll error: {ex.Message}");
            }
            finally
            {
                Monitor.Exit(PollLock);
            }
        }

        private static void PollPads()
        {
            if (_xinputDll < 0) return;

            bool anyConnected = false;
            for (uint i = 0; i < 4; i++)
            {
                if (SlotWait[i] > 0)
                {
                    // 再確認待ちのスロットは未接続のまま
                    SlotWait[i]--;
                    continue;
                }

                XINPUT_STATE st;
                if (GetState(i, out st) != 0)
                {
                    SlotWait[i] = ReprobeTicks;
                    PrevButtons[i] = 0;
                    continue;
                }
                anyConnected = true;

                var pad = st.Gamepad;
                bool active =
                    pad.wButtons != 0 ||
                    pad.wButtons != PrevButtons[i] ||
                    pad.bLeftTrigger > 30 || pad.bRightTrigger > 30 ||
                    Outside(pad.sThumbLX, pad.sThumbLY, 7849) ||
                    Outside(pad.sThumbRX, pad.sThumbRY, 8689);
                PrevButtons[i] = pad.wButtons;

                if (active) Interlocked.Exchange(ref _lastPadTicks, DateTime.UtcNow.Ticks);
            }
            _padConnected = anyConnected;
        }

        private static bool Outside(short x, short y, int deadzone)
        {
            return (long)x * x + (long)y * y > (long)deadzone * deadzone;
        }

        private static uint GetState(uint index, out XINPUT_STATE state)
        {
            while (true)
            {
                try
                {
                    return _xinputDll == 0
                        ? XInputGetState14(index, out state)
                        : XInputGetState910(index, out state);
                }
                catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
                {
                    if (_xinputDll == 0)
                    {
                        _xinputDll = 1;
                        continue;
                    }
                    _xinputDll = -1;
                    Logger.Warn("[RTC] XInput is not available; gamepad detection disabled.");
                    state = default(XINPUT_STATE);
                    return 1;
                }
            }
        }

        private static void PollKeys()
        {
            // 0x01-0x06 はマウスボタン (MouseHook 側で検出)。
            // 0x15-0x1F と 0xF0-0xF6 は IME 関連キーで、日本語キーボードでは
            // 「押されたまま」の状態を返し続けることがあるため除外する。
            for (int vk = 0x08; vk <= 0xFE; vk++)
            {
                if (vk >= 0x15 && vk <= 0x1F) continue;
                if (vk >= 0xF0 && vk <= 0xF6) continue;
                if ((GetAsyncKeyState(vk) & 0x8000) != 0)
                {
                    Interlocked.Exchange(ref _lastKeyTicks, DateTime.UtcNow.Ticks);
                    return;
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XINPUT_GAMEPAD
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
        private struct XINPUT_STATE
        {
            public uint dwPacketNumber;
            public XINPUT_GAMEPAD Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState14(uint dwUserIndex, out XINPUT_STATE pState);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState910(uint dwUserIndex, out XINPUT_STATE pState);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
    }
}

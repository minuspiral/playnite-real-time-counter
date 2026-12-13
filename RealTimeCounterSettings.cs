using Playnite.SDK;
using System;
using System.Collections.Generic;

namespace RealTimeCounter
{
    public class RealTimeCounterSettings : ObservableObject, ISettings
    {
        private readonly RealTimeCounterPlugin _plugin;

        private int _idleThresholdSeconds = 60;
        /// <summary>無操作とみなす秒数。0 で入力アイドル判定を無効化。</summary>
        public int IdleThresholdSeconds
        {
            get => _idleThresholdSeconds;
            set => SetValue(ref _idleThresholdSeconds, value);
        }

        private bool _requireForeground = true;
        /// <summary>ゲームウィンドウがフォアグラウンドにあるときのみ計測する。</summary>
        public bool RequireForeground
        {
            get => _requireForeground;
            set => SetValue(ref _requireForeground, value);
        }

        private bool _overridePlaytime = false;
        /// <summary>Playnite が記録するプレイ時間を、実アクティブ時間で上書きする。</summary>
        public bool OverridePlaytime
        {
            get => _overridePlaytime;
            set => SetValue(ref _overridePlaytime, value);
        }

private bool _integrateWithGameActivity = false;
        /// <summary>GameActivity プラグインのセッション ElapsedSeconds を実プレイ時間で上書きする。</summary>
        public bool IntegrateWithGameActivity
        {
            get => _integrateWithGameActivity;
            set => SetValue(ref _integrateWithGameActivity, value);
        }

        private int _gameActivityPatchDelaySeconds = 3;
        /// <summary>GameActivity 書き込み完了を待つ遅延秒数。</summary>
        public int GameActivityPatchDelaySeconds
        {
            get => _gameActivityPatchDelaySeconds;
            set => SetValue(ref _gameActivityPatchDelaySeconds, value);
        }

        private bool _showOverlay = true;
        /// <summary>ゲーム起動中にオーバーレイを表示する。</summary>
        public bool ShowOverlay
        {
            get => _showOverlay;
            set => SetValue(ref _showOverlay, value);
        }

        private bool _overlayStartHidden = true;
        /// <summary>ゲーム起動時はオーバーレイを隠した状態で始める (ホットキーで表示)。</summary>
        public bool OverlayStartHidden
        {
            get => _overlayStartHidden;
            set => SetValue(ref _overlayStartHidden, value);
        }

        private string _overlayCorner = "TopRight";
        /// <summary>オーバーレイの表示位置 (TopRight/TopLeft/BottomRight/BottomLeft)。</summary>
        public string OverlayCorner
        {
            get => _overlayCorner;
            set => SetValue(ref _overlayCorner, value);
        }

        private string _overlayHotkey = "Shift+Alt+O";
        /// <summary>オーバーレイ表示切替のグローバルホットキー。"Shift+Alt+O" 形式。</summary>
        public string OverlayHotkey
        {
            get => _overlayHotkey;
            set => SetValue(ref _overlayHotkey, value);
        }

        private bool _injectIntoGameActivity = true;
        /// <summary>GameActivity の "Games activities" ウィンドウに Real Time Counter タブを差し込む。</summary>
        public bool InjectIntoGameActivity
        {
            get => _injectIntoGameActivity;
            set => SetValue(ref _injectIntoGameActivity, value);
        }

        private bool _bypassIdleDuringStreaming = true;
        /// <summary>Moonlight/Sunshine 等のリモートストリーミング動作中はアイドル判定をバイパスする。</summary>
        public bool BypassIdleDuringStreaming
        {
            get => _bypassIdleDuringStreaming;
            set => SetValue(ref _bypassIdleDuringStreaming, value);
        }

        private string _extraStreamingProcesses = string.Empty;
        /// <summary>追加で監視するストリーミング系プロセス名 (カンマ区切り)。</summary>
        public string ExtraStreamingProcesses
        {
            get => _extraStreamingProcesses;
            set => SetValue(ref _extraStreamingProcesses, value);
        }

        private bool _alwaysUseCursorIdle = false;
        /// <summary>ストリーミング検出に関係なく、常にカーソル位置でアイドル判定する。</summary>
        public bool AlwaysUseCursorIdle
        {
            get => _alwaysUseCursorIdle;
            set => SetValue(ref _alwaysUseCursorIdle, value);
        }

        private int _cursorJitterPx = 3;
        /// <summary>このピクセル数以下のカーソル移動は無視 (微小なジッタ対策)。</summary>
        public int CursorJitterPx
        {
            get => _cursorJitterPx;
            set => SetValue(ref _cursorJitterPx, value);
        }

        private bool _detectGamepad = true;
        /// <summary>ゲームパッド (XInput) の入力を操作として扱う。</summary>
        public bool DetectGamepad
        {
            get => _detectGamepad;
            set => SetValue(ref _detectGamepad, value);
        }

        private bool _keyboardInCursorMode = true;
        /// <summary>カーソルモード中もキーボード入力を操作として扱う。</summary>
        public bool KeyboardInCursorMode
        {
            get => _keyboardInCursorMode;
            set => SetValue(ref _keyboardInCursorMode, value);
        }

        private int _minSessionSeconds = 0;
        /// <summary>この秒数未満のセッションは記録しない。0 で無効。</summary>
        public int MinSessionSeconds
        {
            get => _minSessionSeconds;
            set => SetValue(ref _minSessionSeconds, value);
        }

        // ISettings 用の編集前バックアップ
        private RealTimeCounterSettings _previous;

        public RealTimeCounterSettings() { }

        public RealTimeCounterSettings(RealTimeCounterPlugin plugin)
        {
            _plugin = plugin;
            try
            {
                var saved = plugin.LoadPluginSettings<RealTimeCounterSettings>();
                if (saved != null)
                {
                    IdleThresholdSeconds = saved.IdleThresholdSeconds;
                    RequireForeground = saved.RequireForeground;
                    OverridePlaytime = saved.OverridePlaytime;
                    IntegrateWithGameActivity = saved.IntegrateWithGameActivity;
                    GameActivityPatchDelaySeconds = saved.GameActivityPatchDelaySeconds;
                    ShowOverlay = saved.ShowOverlay;
                    OverlayStartHidden = saved.OverlayStartHidden;
                    OverlayCorner = saved.OverlayCorner ?? "TopRight";
                    OverlayHotkey = string.IsNullOrWhiteSpace(saved.OverlayHotkey) ? "Shift+Alt+O" : saved.OverlayHotkey;
                    InjectIntoGameActivity = saved.InjectIntoGameActivity;
                    BypassIdleDuringStreaming = saved.BypassIdleDuringStreaming;
                    ExtraStreamingProcesses = saved.ExtraStreamingProcesses ?? string.Empty;
                    AlwaysUseCursorIdle = saved.AlwaysUseCursorIdle;
                    CursorJitterPx = saved.CursorJitterPx;
                    DetectGamepad = saved.DetectGamepad;
                    KeyboardInCursorMode = saved.KeyboardInCursorMode;
                    MinSessionSeconds = saved.MinSessionSeconds;
                }
            }
            catch (Exception)
            {
                // 設定ファイル破損時はデフォルトで起動
            }
        }

        public void BeginEdit()
        {
            _previous = new RealTimeCounterSettings
            {
                IdleThresholdSeconds = IdleThresholdSeconds,
                RequireForeground = RequireForeground,
                OverridePlaytime = OverridePlaytime,
                IntegrateWithGameActivity = IntegrateWithGameActivity,
                GameActivityPatchDelaySeconds = GameActivityPatchDelaySeconds,
                ShowOverlay = ShowOverlay,
                OverlayStartHidden = OverlayStartHidden,
                OverlayCorner = OverlayCorner,
                OverlayHotkey = OverlayHotkey,
                InjectIntoGameActivity = InjectIntoGameActivity,
                BypassIdleDuringStreaming = BypassIdleDuringStreaming,
                ExtraStreamingProcesses = ExtraStreamingProcesses,
                AlwaysUseCursorIdle = AlwaysUseCursorIdle,
                CursorJitterPx = CursorJitterPx,
                DetectGamepad = DetectGamepad,
                KeyboardInCursorMode = KeyboardInCursorMode,
                MinSessionSeconds = MinSessionSeconds
            };
        }

        public void CancelEdit()
        {
            if (_previous == null) return;
            IdleThresholdSeconds = _previous.IdleThresholdSeconds;
            RequireForeground = _previous.RequireForeground;
            OverridePlaytime = _previous.OverridePlaytime;
            IntegrateWithGameActivity = _previous.IntegrateWithGameActivity;
            GameActivityPatchDelaySeconds = _previous.GameActivityPatchDelaySeconds;
            ShowOverlay = _previous.ShowOverlay;
            OverlayStartHidden = _previous.OverlayStartHidden;
            OverlayCorner = _previous.OverlayCorner;
            OverlayHotkey = _previous.OverlayHotkey;
            InjectIntoGameActivity = _previous.InjectIntoGameActivity;
            BypassIdleDuringStreaming = _previous.BypassIdleDuringStreaming;
            ExtraStreamingProcesses = _previous.ExtraStreamingProcesses;
            AlwaysUseCursorIdle = _previous.AlwaysUseCursorIdle;
            CursorJitterPx = _previous.CursorJitterPx;
            DetectGamepad = _previous.DetectGamepad;
            KeyboardInCursorMode = _previous.KeyboardInCursorMode;
            MinSessionSeconds = _previous.MinSessionSeconds;
        }

        public void EndEdit()
        {
            _plugin?.SavePluginSettings(this);
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            if (IdleThresholdSeconds < 0)
            {
                errors.Add("無操作判定の秒数は 0 以上にしてください。");
            }
            if (MinSessionSeconds < 0)
            {
                errors.Add("記録しないセッションの秒数は 0 以上にしてください。");
            }
            return errors.Count == 0;
        }

        public void Save()
        {
            _plugin?.SavePluginSettings(this);
        }
    }
}

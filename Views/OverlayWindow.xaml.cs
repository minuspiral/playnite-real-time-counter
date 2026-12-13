using Playnite.SDK;
using RealTimeCounter.Services;
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace RealTimeCounter.Views
{
    public enum OverlayCorner
    {
        TopRight,
        TopLeft,
        BottomRight,
        BottomLeft
    }

    public partial class OverlayWindow : Window, INotifyPropertyChanged
    {
        private readonly ActivityTracker _tracker;
        private DispatcherTimer _timer;

        public string GameName { get; }

        private string _sessionFormatted = "0s";
        public string SessionFormatted
        {
            get => _sessionFormatted;
            set { _sessionFormatted = value; OnPropertyChanged(); }
        }

        private string _idleFormatted = "0s";
        public string IdleFormatted
        {
            get => _idleFormatted;
            set { _idleFormatted = value; OnPropertyChanged(); }
        }

        private string _activeFormatted = "0s";
        public string ActiveFormatted
        {
            get => _activeFormatted;
            set { _activeFormatted = value; OnPropertyChanged(); }
        }

        private Brush _stateBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xC1, 0x07));
        public Brush StateBrush
        {
            get => _stateBrush;
            set { _stateBrush = value; OnPropertyChanged(); }
        }

        private string _stateLabel = "計測開始";
        public string StateLabel
        {
            get => _stateLabel;
            set { _stateLabel = value; OnPropertyChanged(); }
        }

        private DispatcherTimer _topmostTimer;

        public OverlayWindow(ActivityTracker tracker, string gameName, OverlayCorner corner, double margin = 16.0)
        {
            _tracker = tracker;
            GameName = gameName ?? string.Empty;

            InitializeComponent();
            DataContext = this;

            SourceInitialized += (s, e) =>
            {
                MakeClickThrough();
                PositionAtCorner(corner, margin);
                EnforceTopmost();
            };

            Loaded += (s, e) =>
            {
                Refresh();
                _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _timer.Tick += (_, __) => Refresh();
                _timer.Start();

                // ゲームが Topmost を後から要求した場合に備え、定期的に再要求する。
                // ボーダレス/仮想フルスクリーン対応 (排他フルスクリーンは不可)。
                _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
                _topmostTimer.Tick += (_, __) => EnforceTopmost();
                _topmostTimer.Start();
            };

            Closed += (s, e) =>
            {
                _timer?.Stop();
                _timer = null;
                _topmostTimer?.Stop();
                _topmostTimer = null;
            };
        }

        /// <summary>
        /// 自ウィンドウを HWND_TOPMOST に再昇格させる。アクティブ化・移動・サイズ変更は行わない。
        /// </summary>
        private void EnforceTopmost()
        {
            try
            {
                // Hide() 直後でも IsVisible はタイミング次第なので Visibility を直接見る
                if (Visibility != Visibility.Visible) return;
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                SetWindowPos(
                    hwnd,
                    HWND_TOPMOST,
                    0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            catch { /* best-effort */ }
        }

        private void Refresh()
        {
            if (_tracker == null) return;
            SessionFormatted = FormatHms(_tracker.TotalElapsedSeconds);
            IdleFormatted = FormatHms(_tracker.IdleSeconds);
            ActiveFormatted = FormatHms(_tracker.ActiveSeconds);

            if (_tracker.IsActive)
            {
                StateBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)); // green
                StateLabel = "アクティブ";
            }
            else
            {
                StateBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xA0, 0x40)); // amber
                StateLabel = "アイドル";
            }
        }

        private void PositionAtCorner(OverlayCorner corner, double margin)
        {
            // SizeToContent="WidthAndHeight" のため、Width/Height はレイアウト完了後でないと取れない
            // SourceInitialized 時点でも未計算なので、Loaded で再配置するか、Measure+Arrange を強制する
            this.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var width = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
            var height = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

            var screen = SystemParameters.WorkArea;
            switch (corner)
            {
                case OverlayCorner.TopLeft:
                    Left = screen.Left + margin;
                    Top = screen.Top + margin;
                    break;
                case OverlayCorner.BottomRight:
                    Left = screen.Right - width - margin;
                    Top = screen.Bottom - height - margin;
                    break;
                case OverlayCorner.BottomLeft:
                    Left = screen.Left + margin;
                    Top = screen.Bottom - height - margin;
                    break;
                case OverlayCorner.TopRight:
                default:
                    Left = screen.Right - width - margin;
                    Top = screen.Top + margin;
                    break;
            }

            // Loaded 後に再配置 (実寸が確定してから右下計算をやり直す)
            Loaded += (s, e) =>
            {
                switch (corner)
                {
                    case OverlayCorner.TopRight:
                        Left = screen.Right - ActualWidth - margin;
                        Top = screen.Top + margin;
                        break;
                    case OverlayCorner.BottomRight:
                        Left = screen.Right - ActualWidth - margin;
                        Top = screen.Bottom - ActualHeight - margin;
                        break;
                    case OverlayCorner.BottomLeft:
                        Top = screen.Bottom - ActualHeight - margin;
                        break;
                    case OverlayCorner.TopLeft:
                        break;
                }
            };
        }

        private void MakeClickThrough()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE,
                    ex | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            }
            catch { /* best-effort */ }
        }

        private static string FormatHms(ulong seconds)
        {
            var ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}";
            return $"{ts.Minutes:D2}:{ts.Seconds:D2}";
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_TOOLWINDOW = 0x80;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    }
}

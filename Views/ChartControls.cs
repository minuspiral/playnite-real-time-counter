using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RealTimeCounter.Views
{
    /// <summary>グラフで共通に使う色。バーは実プレイ時間だけを表し、アイドル時間は数字でのみ示す。</summary>
    public static class ChartPalette
    {
        public static readonly Brush Active = Frozen(Color.FromRgb(0x33, 0x8C, 0xED));

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }

    /// <summary>
    /// 実プレイ時間を表す細い横棒。長さは Max に対する Active の割合。
    /// </summary>
    public class StackBar : FrameworkElement
    {
        public static readonly DependencyProperty ActiveProperty = Register(nameof(Active));
        public static readonly DependencyProperty MaxProperty = Register(nameof(Max));

        private static DependencyProperty Register(string name) => DependencyProperty.Register(
            name, typeof(double), typeof(StackBar),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Active { get => (double)GetValue(ActiveProperty); set => SetValue(ActiveProperty, value); }
        public double Max { get => (double)GetValue(MaxProperty); set => SetValue(MaxProperty, value); }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0 || Active <= 0) return;

            double max = Max > 0 ? Max : Active;
            // 0 でなければ最低 2px は見えるようにする
            double width = Math.Max(2, Math.Min(w, w * Active / max));
            double r = Math.Min(2, h / 2);
            dc.DrawRoundedRectangle(ChartPalette.Active, null, new Rect(0, 0, width, h), r, r);
        }
    }

    /// <summary>
    /// 直近 N 日の実プレイ時間を日ごとの棒で表示する。
    /// </summary>
    public class DailyBarChart : Canvas
    {
        private const double AxisWidth = 34;
        private const double TopPad = 6;
        private const double PlotHeight = 92;
        private const double BarWidth = 14;
        private const double BarStep = 22;
        private const double BottomLabels = 18;

        public static readonly DependencyProperty DaysProperty = DependencyProperty.Register(
            nameof(Days), typeof(IEnumerable<DailyRow>), typeof(DailyBarChart),
            new PropertyMetadata(null, (d, e) => ((DailyBarChart)d).Rebuild()));

        /// <summary>日付昇順。プレイのない日も 0 の行として含めること。</summary>
        public IEnumerable<DailyRow> Days
        {
            get => (IEnumerable<DailyRow>)GetValue(DaysProperty);
            set => SetValue(DaysProperty, value);
        }

        public DailyBarChart()
        {
            SnapsToDevicePixels = true;
            HorizontalAlignment = HorizontalAlignment.Left;
        }

        private void Rebuild()
        {
            Children.Clear();
            var days = Days?.ToList();
            if (days == null || days.Count == 0)
            {
                Width = 0;
                Height = 0;
                return;
            }

            // 縦軸: 最大値を切りのよい時間数に切り上げる
            double maxSeconds = days.Max(d => (double)d.ActiveSeconds);
            double maxHours = NiceCeiling(Math.Max(1, maxSeconds / 3600.0));
            double plotWidth = days.Count * BarStep;
            double baseline = TopPad + PlotHeight;

            // 目盛線 (控えめ) と目盛ラベル
            foreach (var fraction in new[] { 0.0, 0.5, 1.0 })
            {
                double y = baseline - PlotHeight * fraction;
                var line = new Rectangle { Width = plotWidth, Height = 1, Opacity = fraction == 0 ? 0.35 : 0.12 };
                line.SetBinding(Shape.FillProperty, new Binding { Source = this, Path = new PropertyPath(TextElement.ForegroundProperty) });
                SetLeft(line, AxisWidth);
                SetTop(line, y);
                Children.Add(line);

                var label = new TextBlock { Text = FormatHours(maxHours * fraction), FontSize = 11, Opacity = 0.7, Width = AxisWidth - 6, TextAlignment = TextAlignment.Right };
                SetLeft(label, 0);
                SetTop(label, y - 8);
                Children.Add(label);
            }

            double scale = PlotHeight / (maxHours * 3600.0);
            for (int i = 0; i < days.Count; i++)
            {
                var d = days[i];
                double x = AxisWidth + i * BarStep + (BarStep - BarWidth) / 2;
                double active = d.ActiveSeconds;
                double ah = active * scale;
                if (active > 0 && ah < 2) ah = 2;
                if (ah > 0) AddBar(ChartPalette.Active, x, baseline - ah, ah);

                // 週の区切り (月曜) と先頭・末尾だけ日付を出す
                if (d.Date.DayOfWeek == DayOfWeek.Monday)
                {
                    var label = new TextBlock { Text = d.Date.ToString("M/d"), FontSize = 11, Opacity = 0.7, Width = 40, TextAlignment = TextAlignment.Center };
                    SetLeft(label, x + BarWidth / 2 - 20);
                    SetTop(label, baseline + 3);
                    Children.Add(label);
                }

                // 棒より広い当たり判定 (列全体) にツールチップを付ける
                var hit = new Rectangle
                {
                    Width = BarStep,
                    Height = PlotHeight + BottomLabels,
                    Fill = Brushes.Transparent,
                    ToolTip = BuildToolTip(d)
                };
                ToolTipService.SetInitialShowDelay(hit, 100);
                SetLeft(hit, AxisWidth + i * BarStep);
                SetTop(hit, TopPad);
                Children.Add(hit);
            }

            Width = AxisWidth + plotWidth;
            Height = baseline + BottomLabels;
        }

        private void AddBar(Brush fill, double x, double y, double height)
        {
            var rect = new Rectangle { Width = BarWidth, Height = height, RadiusX = 2, RadiusY = 2, Fill = fill, IsHitTestVisible = false };
            SetLeft(rect, x);
            SetTop(rect, y);
            Children.Add(rect);
        }

        private static string BuildToolTip(DailyRow d)
        {
            var date = d.Date.ToString("yyyy/MM/dd (ddd)");
            if (d.SessionCount == 0) return $"{date}\nプレイなし";
            return $"{date}\n実プレイ {Hms.Format(d.ActiveSeconds)}\nアイドル {Hms.Format(d.IdleSeconds)}\n{d.SessionCount} セッション";
        }

        private static double NiceCeiling(double hours)
        {
            foreach (var step in new[] { 1.0, 2, 4, 6, 8, 12, 16, 24 })
            {
                if (hours <= step) return step;
            }
            return Math.Ceiling(hours / 12) * 12;
        }

        private static string FormatHours(double hours)
        {
            if (hours <= 0) return "0";
            return hours.ToString("0.#", CultureInfo.InvariantCulture) + "h";
        }
    }
}

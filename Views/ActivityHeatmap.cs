using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RealTimeCounter.Views
{
    /// <summary>ヒートマップの 1 日分。</summary>
    public class HeatCell
    {
        public DateTime Date { get; set; }
        public ulong ActiveSeconds { get; set; }
        public ulong SessionSeconds { get; set; }
        public int SessionCount { get; set; }
        /// <summary>0 = プレイなし、1〜4 = 濃さ。</summary>
        public int Level { get; set; }
    }

    /// <summary>
    /// 直近 1 年の実プレイ時間を、週 = 列・曜日 = 行のマス目で表示する (GitHub の contribution グラフ形式)。
    /// </summary>
    public class ActivityHeatmap : Canvas
    {
        private const double Cell = 12;
        private const double Gap = 3;
        private const double Step = Cell + Gap;
        private const double LeftLabelWidth = 26;
        private const double TopLabelHeight = 18;
        private const double LegendHeight = 24;

        private static readonly Brush EmptyBrush = Frozen(Color.FromArgb(0x38, 0x80, 0x80, 0x80));
        private static readonly Brush[] LevelBrushes =
        {
            EmptyBrush,
            Frozen(Color.FromRgb(0x0E, 0x44, 0x29)),
            Frozen(Color.FromRgb(0x00, 0x6D, 0x32)),
            Frozen(Color.FromRgb(0x26, 0xA6, 0x41)),
            Frozen(Color.FromRgb(0x39, 0xD3, 0x53)),
        };

        public static readonly DependencyProperty CellsProperty = DependencyProperty.Register(
            nameof(Cells), typeof(IEnumerable<HeatCell>), typeof(ActivityHeatmap),
            new PropertyMetadata(null, (d, e) => ((ActivityHeatmap)d).Rebuild()));

        /// <summary>日付昇順。先頭は日曜日であること。</summary>
        public IEnumerable<HeatCell> Cells
        {
            get => (IEnumerable<HeatCell>)GetValue(CellsProperty);
            set => SetValue(CellsProperty, value);
        }

        public ActivityHeatmap()
        {
            SnapsToDevicePixels = true;
            HorizontalAlignment = HorizontalAlignment.Left;
        }

        private static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private void Rebuild()
        {
            Children.Clear();
            var cells = Cells?.ToList();
            if (cells == null || cells.Count == 0)
            {
                Width = 0;
                Height = 0;
                return;
            }

            var culture = CultureInfo.CurrentCulture;
            int columns = (cells.Count + 6) / 7;

            // 曜日ラベル (月・水・金)
            foreach (var row in new[] { 1, 3, 5 })
            {
                var day = cells[row].Date;
                AddLabel(culture.DateTimeFormat.GetAbbreviatedDayName(day.DayOfWeek),
                    0, TopLabelHeight + row * Step - 2);
            }

            // 月ラベル: 月が変わった列の上に出す
            int lastMonth = -1;
            double lastLabelX = double.NegativeInfinity;
            for (int col = 0; col < columns; col++)
            {
                var first = cells[col * 7].Date;
                if (first.Month == lastMonth) continue;
                lastMonth = first.Month;

                double x = LeftLabelWidth + col * Step;
                // 先頭列のラベルは、すぐ次の月ラベルと重なるなら出さない
                if (col == 0 && columns > 2 && cells[Math.Min(14, cells.Count - 1)].Date.Month != first.Month) continue;
                if (x - lastLabelX < 2 * Step) continue;
                // 日本語などでは省略名が数字だけ ("12") になるので、その場合は "12月" 形式を使う
                var monthName = culture.DateTimeFormat.GetAbbreviatedMonthName(first.Month);
                if (int.TryParse(monthName, out _)) monthName = culture.DateTimeFormat.GetMonthName(first.Month);
                AddLabel(monthName, x, 0);
                lastLabelX = x;
            }

            // マス
            for (int i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                var rect = new Rectangle
                {
                    Width = Cell,
                    Height = Cell,
                    RadiusX = 2,
                    RadiusY = 2,
                    Fill = LevelBrushes[Math.Max(0, Math.Min(4, c.Level))],
                    ToolTip = BuildToolTip(c)
                };
                ToolTipService.SetInitialShowDelay(rect, 100);
                SetLeft(rect, LeftLabelWidth + (i / 7) * Step);
                SetTop(rect, TopLabelHeight + (i % 7) * Step);
                Children.Add(rect);
            }

            // 凡例 (右下)
            double gridRight = LeftLabelWidth + columns * Step - Gap;
            double legendTop = TopLabelHeight + 7 * Step + 6;
            double x2 = gridRight;
            var more = AddLabel("多", 0, legendTop - 2);
            more.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            x2 -= more.DesiredSize.Width;
            SetLeft(more, x2);
            x2 -= 5;
            for (int level = 4; level >= 0; level--)
            {
                x2 -= Cell;
                var rect = new Rectangle { Width = Cell, Height = Cell, RadiusX = 2, RadiusY = 2, Fill = LevelBrushes[level] };
                SetLeft(rect, x2);
                SetTop(rect, legendTop);
                Children.Add(rect);
                x2 -= Gap;
            }
            var less = AddLabel("少", 0, legendTop - 2);
            less.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            SetLeft(less, x2 - 2 - less.DesiredSize.Width);

            Width = gridRight;
            Height = TopLabelHeight + 7 * Step + LegendHeight;
        }

        private TextBlock AddLabel(string text, double x, double y)
        {
            var tb = new TextBlock { Text = text, FontSize = 11, Opacity = 0.7 };
            SetLeft(tb, x);
            SetTop(tb, y);
            Children.Add(tb);
            return tb;
        }

        private static string BuildToolTip(HeatCell c)
        {
            var date = c.Date.ToString("yyyy/MM/dd (ddd)");
            if (c.SessionCount == 0) return $"{date}\nプレイなし";
            return $"{date}\n実プレイ {Hms.Format(c.ActiveSeconds)} / プレイ {Hms.Format(c.SessionSeconds)}\n{c.SessionCount} セッション";
        }
    }
}

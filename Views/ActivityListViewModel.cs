using Playnite.SDK;
using Playnite.SDK.Models;
using RealTimeCounter.Models;
using RealTimeCounter.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;

namespace RealTimeCounter.Views
{
    public class ActivityRow
    {
        public Guid GameId { get; set; }
        public string Name { get; set; }
        public string IconPath { get; set; }
        public ulong TotalSessionSeconds { get; set; }
        public ulong TotalActiveSeconds { get; set; }
        public ulong IdleSeconds => TotalSessionSeconds > TotalActiveSeconds
            ? TotalSessionSeconds - TotalActiveSeconds : 0UL;
        public int SessionCount { get; set; }
        public DateTime? LastSessionUtc { get; set; }

        public string SessionTimeFormatted => Hms.Format(TotalSessionSeconds);
        public string ActiveTimeFormatted => Hms.Format(TotalActiveSeconds);
        public string IdleTimeFormatted => Hms.Format(IdleSeconds);
        public string LastSessionFormatted => LastSessionUtc?.ToLocalTime().ToString("yyyy/MM/dd HH:mm") ?? "-";

        // 実プレイ時間バー用
        public double ActiveBar => TotalActiveSeconds;
        public double MaxBar { get; set; }
        public string BarToolTip => $"実プレイ {Hms.Format(TotalActiveSeconds)}\nアイドル {Hms.Format(IdleSeconds)}";
    }

    public class SessionRow
    {
        public Guid GameId { get; set; }
        public string GameName { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime EndedAt { get; set; }
        public ulong SessionSeconds { get; set; }
        public ulong ActiveSeconds { get; set; }
        public ulong IdleSeconds => SessionSeconds > ActiveSeconds ? SessionSeconds - ActiveSeconds : 0UL;

        public string StartedFormatted => StartedAt.ToLocalTime().ToString("yyyy/MM/dd HH:mm");
        public string SessionFormatted => Hms.Format(SessionSeconds);
        public string ActiveFormatted => Hms.Format(ActiveSeconds);
        public string IdleFormatted => Hms.Format(IdleSeconds);
        public string ActiveRatioFormatted => SessionSeconds == 0
            ? "-"
            : $"{(ActiveSeconds * 100.0 / SessionSeconds):F1}%";

        public bool Recovered { get; set; }
        public bool Edited { get; set; }
        public string Note => string.Join(" / ", new[] { Recovered ? "復元" : null, Edited ? "編集済み" : null }.Where(x => x != null));

        // 実プレイ時間バー用
        public double ActiveBar => ActiveSeconds;
        public double MaxBar { get; set; }
        public string BarToolTip => $"実プレイ {Hms.Format(ActiveSeconds)}\nアイドル {Hms.Format(IdleSeconds)}";
    }

    public class DailyRow
    {
        public DateTime Date { get; set; }
        public ulong SessionSeconds { get; set; }
        public ulong ActiveSeconds { get; set; }
        public int SessionCount { get; set; }
        public int GameCount { get; set; }

        public ulong IdleSeconds => SessionSeconds > ActiveSeconds ? SessionSeconds - ActiveSeconds : 0UL;
        public string DateFormatted => Date.ToString("yyyy/MM/dd (ddd)");
        public string SessionFormatted => Hms.Format(SessionSeconds);
        public string ActiveFormatted => Hms.Format(ActiveSeconds);
        public string IdleFormatted => Hms.Format(IdleSeconds);
    }

    internal static class Hms
    {
        public static string Format(ulong seconds)
        {
            var ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours}h {ts.Minutes}m";
            if (ts.TotalMinutes >= 1) return $"{ts.Minutes}m {ts.Seconds}s";
            return $"{ts.Seconds}s";
        }

        /// <summary>秒まで省略しない表記 (編集ダイアログの初期値用)。</summary>
        public static string FormatFull(ulong seconds)
        {
            var ts = TimeSpan.FromSeconds(seconds);
            return $"{(int)ts.TotalHours}h {ts.Minutes}m {ts.Seconds}s";
        }

        /// <summary>
        /// "1h 30m" / "90m" / "45s" / "1:30:00" / "1:30" (時:分) / "90" (分) を秒数にする。
        /// </summary>
        public static bool TryParse(string text, out ulong seconds)
        {
            seconds = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Trim().ToLowerInvariant();

            ulong h = 0, m = 0, s = 0;
            if (text.Contains(":"))
            {
                var parts = text.Split(':');
                if (parts.Length < 2 || parts.Length > 3) return false;
                if (!TryNumber(parts[0], out h) || !TryNumber(parts[1], out m)) return false;
                if (parts.Length == 3 && !TryNumber(parts[2], out s)) return false;
            }
            else if (TryNumber(text, out m))
            {
                // 数字だけなら分
            }
            else
            {
                // [0-9] に限定する (\d は全角数字なども拾い、後段の数値変換で失敗する)
                var match = Regex.Match(text, @"^(?:([0-9]+)\s*h)?\s*(?:([0-9]+)\s*m)?\s*(?:([0-9]+)\s*s)?$");
                if (!match.Success || match.Groups.Cast<Group>().Skip(1).All(g => !g.Success)) return false;
                if (match.Groups[1].Success && !TryNumber(match.Groups[1].Value, out h)) return false;
                if (match.Groups[2].Success && !TryNumber(match.Groups[2].Value, out m)) return false;
                if (match.Groups[3].Success && !TryNumber(match.Groups[3].Value, out s)) return false;
            }

            var total = h * 3600 + m * 60 + s;
            if (total > MaxSeconds) return false;
            seconds = total;
            return true;
        }

        // 1 セッションとして受け付ける上限 (10 万時間)。これを超える入力は誤入力として弾く
        private const ulong MaxSeconds = 100000UL * 3600;
        private const ulong MaxComponent = 100000000UL;

        /// <summary>半角数字だけの、桁あふれしない範囲の数値を読む。</summary>
        private static bool TryNumber(string text, out ulong value)
        {
            value = 0;
            text = text.Trim();
            if (text.Length == 0 || text.Length > 9) return false;
            foreach (var c in text)
            {
                if (c < '0' || c > '9') return false;
            }
            return ulong.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value)
                && value <= MaxComponent;
        }
    }

    public class ActivityListViewModel : ObservableObject
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private readonly IPlayniteAPI _api;
        private readonly string _pluginDataPath;
        private readonly RealTimeCounterSettings _settings;

        private List<ActivityRow> _rows = new List<ActivityRow>();
        private List<SessionRow> _sessions = new List<SessionRow>();
        private List<DailyRow> _daily = new List<DailyRow>();

        public ICollectionView RowsView { get; private set; }
        public ICollectionView SessionsView { get; private set; }
        public ICollectionView DailyView { get; private set; }

        /// <summary>日別集計タブのヒートマップ (直近 1 年、日曜始まり)。</summary>
        public List<HeatCell> HeatmapCells { get; private set; } = new List<HeatCell>();

        private string _heatmapTitle;
        public string HeatmapTitle
        {
            get => _heatmapTitle;
            set => SetValue(ref _heatmapTitle, value);
        }

        /// <summary>マイルストーンタブ用。</summary>
        public MilestonesViewModel Milestones { get; }

        private string _searchText = string.Empty;
        public string SearchText
        {
            get => _searchText;
            set
            {
                if (_searchText == value) return;
                _searchText = value;
                OnPropertyChanged();
                RowsView?.Refresh();
                SessionsView?.Refresh();
            }
        }

        private string _totalSessionFormatted;
        public string TotalSessionFormatted
        {
            get => _totalSessionFormatted;
            set => SetValue(ref _totalSessionFormatted, value);
        }

        private string _totalActiveFormatted;
        public string TotalActiveFormatted
        {
            get => _totalActiveFormatted;
            set => SetValue(ref _totalActiveFormatted, value);
        }

        private string _totalIdleFormatted;
        public string TotalIdleFormatted
        {
            get => _totalIdleFormatted;
            set => SetValue(ref _totalIdleFormatted, value);
        }

        /// <summary>日別集計タブの棒グラフ (直近 30 日、プレイのない日も含む)。</summary>
        public List<DailyRow> DailyChart { get; private set; } = new List<DailyRow>();

        private string _activeRatioFormatted;
        /// <summary>全体の実プレイ率。</summary>
        public string ActiveRatioFormatted
        {
            get => _activeRatioFormatted;
            set => SetValue(ref _activeRatioFormatted, value);
        }

        private SessionRow _selectedSession;
        public SessionRow SelectedSession
        {
            get => _selectedSession;
            set => SetValue(ref _selectedSession, value);
        }

        public RelayCommand EditSessionCommand { get; }
        public RelayCommand DeleteSessionCommand { get; }

        public ActivityListViewModel(IPlayniteAPI api, string pluginDataPath, RealTimeCounterSettings settings = null)
        {
            _api = api;
            _pluginDataPath = pluginDataPath;
            _settings = settings;
            EditSessionCommand = new RelayCommand(() => Guarded(EditSelectedSession));
            DeleteSessionCommand = new RelayCommand(() => Guarded(DeleteSelectedSession));
            Milestones = new MilestonesViewModel(api, pluginDataPath);
            Load();
        }

        private void Load()
        {
            try
            {
                _rows = LoadAllRows().ToList();
                _sessions = LoadAllSessions().ToList();
                _daily = AggregateByDay(_sessions).ToList();

                // バーは実プレイ時間だけを表す (アイドルは数字のみ)
                double maxGame = _rows.Count == 0 ? 0 : _rows.Max(r => (double)r.TotalActiveSeconds);
                foreach (var r in _rows) r.MaxBar = maxGame;
                double maxSession = _sessions.Count == 0 ? 0 : _sessions.Max(r => (double)r.ActiveSeconds);
                foreach (var r in _sessions) r.MaxBar = maxSession;

                DailyChart = BuildDailyChart(_daily, DateTime.Today, 30);
                OnPropertyChanged(nameof(DailyChart));

                HeatmapCells = BuildHeatmap(_daily, DateTime.Today);
                ulong yearActive = 0;
                foreach (var c in HeatmapCells) yearActive += c.ActiveSeconds;
                HeatmapTitle = $"過去 1 年の実プレイ時間: {Hms.Format(yearActive)}  (プレイした日: {HeatmapCells.Count(c => c.SessionCount > 0)} 日)";
                OnPropertyChanged(nameof(HeatmapCells));

                ulong sumSession = 0, sumActive = 0;
                foreach (var r in _rows)
                {
                    sumSession += r.TotalSessionSeconds;
                    sumActive += r.TotalActiveSeconds;
                }
                TotalSessionFormatted = Hms.Format(sumSession);
                TotalActiveFormatted = Hms.Format(sumActive);
                TotalIdleFormatted = Hms.Format(sumSession > sumActive ? sumSession - sumActive : 0UL);
                ActiveRatioFormatted = sumSession == 0 ? "-" : $"{sumActive * 100.0 / sumSession:F0}%";

                RowsView = CollectionViewSource.GetDefaultView(_rows);
                RowsView.Filter = o =>
                {
                    if (string.IsNullOrWhiteSpace(_searchText)) return true;
                    var row = (ActivityRow)o;
                    return row.Name != null && row.Name.IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) >= 0;
                };
                RowsView.SortDescriptions.Add(new SortDescription(nameof(ActivityRow.TotalActiveSeconds), ListSortDirection.Descending));

                SessionsView = CollectionViewSource.GetDefaultView(_sessions);
                SessionsView.Filter = o =>
                {
                    if (string.IsNullOrWhiteSpace(_searchText)) return true;
                    var row = (SessionRow)o;
                    return row.GameName != null && row.GameName.IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) >= 0;
                };
                SessionsView.SortDescriptions.Add(new SortDescription(nameof(SessionRow.StartedAt), ListSortDirection.Descending));

                DailyView = CollectionViewSource.GetDefaultView(_daily);
                DailyView.SortDescriptions.Add(new SortDescription(nameof(DailyRow.Date), ListSortDirection.Descending));

                OnPropertyChanged(nameof(RowsView));
                OnPropertyChanged(nameof(SessionsView));
                OnPropertyChanged(nameof(DailyView));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] ActivityListViewModel.Load failed");
            }
        }

        /// <summary>列ヘッダクリック対応 (現在のタブのビューに対して並べ替え)。</summary>
        public void Sort(string member, ListSortDirection direction, string targetView)
        {
            ICollectionView v;
            switch (targetView)
            {
                case "Games": v = RowsView; break;
                case "Sessions": v = SessionsView; break;
                case "Daily": v = DailyView; break;
                default: return;
            }
            if (v == null) return;
            v.SortDescriptions.Clear();
            v.SortDescriptions.Add(new SortDescription(member, direction));
        }

        private IEnumerable<ActivityRow> LoadAllRows()
        {
            if (!Directory.Exists(_pluginDataPath)) yield break;

            foreach (var file in Directory.EnumerateFiles(_pluginDataPath, "*.json"))
            {
                if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var gameId)) continue;

                var record = ActivityStore.Load(_pluginDataPath, gameId);
                if (record == null) continue;

                var game = _api.Database.Games.Get(gameId);
                yield return new ActivityRow
                {
                    GameId = gameId,
                    Name = game?.Name ?? $"<削除済み: {gameId}>",
                    IconPath = ResolveIconPath(game),
                    TotalSessionSeconds = record.TotalSessionSeconds,
                    TotalActiveSeconds = record.TotalActiveSeconds,
                    SessionCount = record.Sessions?.Count ?? 0,
                    LastSessionUtc = record.Sessions != null && record.Sessions.Count > 0
                        ? record.Sessions.Max(s => s.EndedAt)
                        : (DateTime?)null
                };
            }
        }

        private IEnumerable<SessionRow> LoadAllSessions()
        {
            if (!Directory.Exists(_pluginDataPath)) yield break;

            foreach (var file in Directory.EnumerateFiles(_pluginDataPath, "*.json"))
            {
                if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var gameId)) continue;

                var record = ActivityStore.Load(_pluginDataPath, gameId);
                if (record?.Sessions == null) continue;

                var game = _api.Database.Games.Get(gameId);
                var gameName = game?.Name ?? $"<削除済み: {gameId}>";

                foreach (var s in record.Sessions)
                {
                    yield return new SessionRow
                    {
                        GameId = gameId,
                        GameName = gameName,
                        StartedAt = s.StartedAt,
                        EndedAt = s.EndedAt,
                        SessionSeconds = s.SessionSeconds,
                        ActiveSeconds = s.ActiveSeconds,
                        Recovered = s.Recovered,
                        Edited = s.Edited
                    };
                }
            }
        }

        private static IEnumerable<DailyRow> AggregateByDay(IEnumerable<SessionRow> sessions)
        {
            return sessions
                .GroupBy(s => s.StartedAt.ToLocalTime().Date)
                .Select(g => new DailyRow
                {
                    Date = g.Key,
                    SessionSeconds = (ulong)g.Sum(s => (long)s.SessionSeconds),
                    ActiveSeconds = (ulong)g.Sum(s => (long)s.ActiveSeconds),
                    SessionCount = g.Count(),
                    GameCount = g.Select(s => s.GameId).Distinct().Count()
                });
        }

        /// <summary>today までの直近 days 日分を、プレイのない日も 0 で埋めて返す。</summary>
        internal static List<DailyRow> BuildDailyChart(IEnumerable<DailyRow> daily, DateTime today, int days)
        {
            today = today.Date;
            var byDate = new Dictionary<DateTime, DailyRow>();
            foreach (var d in daily) byDate[d.Date] = d;

            var result = new List<DailyRow>();
            for (int i = days - 1; i >= 0; i--)
            {
                var date = today.AddDays(-i);
                result.Add(byDate.TryGetValue(date, out var row) ? row : new DailyRow { Date = date });
            }
            return result;
        }

        /// <summary>ボタン操作中の想定外の例外で Playnite ごと落ちないようにする。</summary>
        private void Guarded(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] Session edit command failed");
                _api.Dialogs.ShowErrorMessage("処理中にエラーが発生しました: " + ex.Message, "Real Time Counter");
            }
        }

        private void EditSelectedSession()
        {
            var row = SelectedSession;
            if (row == null)
            {
                _api.Dialogs.ShowMessage("編集するセッションを一覧から選んでください。", "Real Time Counter");
                return;
            }

            var input = _api.Dialogs.SelectString(
                $"{row.GameName}\n{row.StartedFormatted} 開始 / プレイ時間 {Hms.FormatFull(row.SessionSeconds)}\n\n" +
                "実プレイ時間を入力してください。\n例: 1h 30m / 90m / 1:30:00 / 90 (分)",
                "実プレイ時間を編集",
                Hms.FormatFull(row.ActiveSeconds));
            if (!input.Result) return;

            if (!Hms.TryParse(input.SelectedString, out var newActive))
            {
                _api.Dialogs.ShowErrorMessage("時間として読み取れませんでした。例: 1h 30m / 90m / 1:30:00", "Real Time Counter");
                return;
            }
            if (newActive == row.ActiveSeconds) return;

            BackupService.BackupBeforeEdit(_pluginDataPath);
            if (!ActivityStore.UpdateSessionActive(_pluginDataPath, row.GameId, row.StartedAt, newActive, out var delta))
            {
                _api.Dialogs.ShowErrorMessage("セッションを更新できませんでした。", "Real Time Counter");
                return;
            }
            Logger.Info($"[RTC] Session edited: {row.GameName} {row.StartedAt:O} active {row.ActiveSeconds}s -> {newActive}s");

            ApplyPlaytimeDelta(row.GameId, delta, "edit");

            // GameActivity 側のセッション時間も、連携が ON なら合わせておく
            if (_settings != null && _settings.IntegrateWithGameActivity)
            {
                _ = GameActivityBridge.PatchSessionAsync(
                    _pluginDataPath, row.GameId, row.StartedAt.ToUniversalTime(),
                    newActive, Math.Max(row.SessionSeconds, newActive), TimeSpan.Zero);
            }

            Reload();
        }

        private void DeleteSelectedSession()
        {
            var row = SelectedSession;
            if (row == null)
            {
                _api.Dialogs.ShowMessage("削除するセッションを一覧から選んでください。", "Real Time Counter");
                return;
            }

            bool syncPlaytime = _settings != null && _settings.OverridePlaytime;
            var answer = _api.Dialogs.ShowMessage(
                $"{row.GameName}\n{row.StartedFormatted} 開始 / 実プレイ {Hms.FormatFull(row.ActiveSeconds)}\n\n" +
                "このセッションを履歴から削除しますか？\n" +
                (syncPlaytime
                    ? "Playnite のプレイ時間からも、この実プレイ時間を差し引きます。"
                    : "Playnite のプレイ時間は変更しません。") +
                "\nGameActivity 側の記録は変更しません。",
                "Real Time Counter",
                MessageBoxButton.YesNo);
            if (answer != MessageBoxResult.Yes) return;

            BackupService.BackupBeforeEdit(_pluginDataPath);
            if (!ActivityStore.DeleteSession(_pluginDataPath, row.GameId, row.StartedAt, out var removedActive))
            {
                _api.Dialogs.ShowErrorMessage("セッションを削除できませんでした。", "Real Time Counter");
                return;
            }
            Logger.Info($"[RTC] Session deleted: {row.GameName} {row.StartedAt:O} active {removedActive}s");

            ApplyPlaytimeDelta(row.GameId, -(long)removedActive, "delete");
            Reload();
        }

        /// <summary>
        /// 「Playnite のプレイ時間を実プレイ時間で上書き」が ON のときだけ、編集による増減を Playnite 側にも反映する。
        /// </summary>
        private void ApplyPlaytimeDelta(Guid gameId, long delta, string reason)
        {
            if (delta == 0 || _settings == null || !_settings.OverridePlaytime) return;
            try
            {
                var game = _api.Database.Games.Get(gameId);
                if (game == null) return;
                var before = game.Playtime;
                var updated = (long)before + delta;
                game.Playtime = updated < 0 ? 0UL : (ulong)updated;
                _api.Database.Games.Update(game);
                BackupService.LogPlaytimeChange(_pluginDataPath, game.Id, game.Name, before, game.Playtime, reason);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] ApplyPlaytimeDelta failed");
            }
        }

        private void Reload()
        {
            SelectedSession = null;
            Load();
        }

        /// <summary>
        /// today を含む週までの 53 週分のマスを作る。濃さは「プレイした日」の実プレイ時間の四分位で 4 段階に分ける。
        /// </summary>
        internal static List<HeatCell> BuildHeatmap(IEnumerable<DailyRow> daily, DateTime today)
        {
            today = today.Date;
            var start = today.AddDays(-(int)today.DayOfWeek).AddDays(-52 * 7);
            var byDate = new Dictionary<DateTime, DailyRow>();
            foreach (var d in daily)
            {
                if (d.Date >= start && d.Date <= today) byDate[d.Date] = d;
            }

            var sorted = byDate.Values.Where(d => d.ActiveSeconds > 0).Select(d => d.ActiveSeconds).OrderBy(v => v).ToList();
            Func<double, ulong> quantile = q => sorted.Count == 0 ? 0UL : sorted[(int)Math.Min(sorted.Count - 1, Math.Floor(q * sorted.Count))];
            ulong q1 = quantile(0.25), q2 = quantile(0.5), q3 = quantile(0.75);

            var cells = new List<HeatCell>();
            for (var date = start; date <= today; date = date.AddDays(1))
            {
                var cell = new HeatCell { Date = date };
                if (byDate.TryGetValue(date, out var row))
                {
                    cell.ActiveSeconds = row.ActiveSeconds;
                    cell.SessionSeconds = row.SessionSeconds;
                    cell.SessionCount = row.SessionCount;
                    if (row.SessionCount > 0)
                    {
                        var v = row.ActiveSeconds;
                        cell.Level = v > q3 ? 4 : v > q2 ? 3 : v > q1 ? 2 : 1;
                    }
                }
                cells.Add(cell);
            }
            return cells;
        }

        private string ResolveIconPath(Game game)
        {
            if (game == null || string.IsNullOrEmpty(game.Icon)) return null;
            try { return _api.Database.GetFullFilePath(game.Icon); }
            catch { return null; }
        }
    }
}

using Playnite.SDK;
using Playnite.SDK.Models;
using RealTimeCounter.Models;
using RealTimeCounter.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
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
    }

    public class ActivityListViewModel : ObservableObject
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private readonly IPlayniteAPI _api;
        private readonly string _pluginDataPath;

        private List<ActivityRow> _rows = new List<ActivityRow>();
        private List<SessionRow> _sessions = new List<SessionRow>();
        private List<DailyRow> _daily = new List<DailyRow>();

        public ICollectionView RowsView { get; private set; }
        public ICollectionView SessionsView { get; private set; }
        public ICollectionView DailyView { get; private set; }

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

        public ActivityListViewModel(IPlayniteAPI api, string pluginDataPath)
        {
            _api = api;
            _pluginDataPath = pluginDataPath;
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

                ulong sumSession = 0, sumActive = 0;
                foreach (var r in _rows)
                {
                    sumSession += r.TotalSessionSeconds;
                    sumActive += r.TotalActiveSeconds;
                }
                TotalSessionFormatted = Hms.Format(sumSession);
                TotalActiveFormatted = Hms.Format(sumActive);
                TotalIdleFormatted = Hms.Format(sumSession > sumActive ? sumSession - sumActive : 0UL);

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
                        ActiveSeconds = s.ActiveSeconds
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

        private string ResolveIconPath(Game game)
        {
            if (game == null || string.IsNullOrEmpty(game.Icon)) return null;
            try { return _api.Database.GetFullFilePath(game.Icon); }
            catch { return null; }
        }
    }
}

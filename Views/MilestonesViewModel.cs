using Playnite.SDK;
using RealTimeCounter.Models;
using RealTimeCounter.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Data;

namespace RealTimeCounter.Views
{
    /// <summary>マイルストーン内のゲーム 1 行。</summary>
    public class MilestoneGameRow : ObservableObject
    {
        private readonly Action _changed;

        public MilestoneItem Model { get; }
        public string Name { get; }
        public ulong ActiveSeconds { get; }
        public string ActiveFormatted => Hms.Format(ActiveSeconds);

        public MilestoneGameRow(MilestoneItem model, string name, ulong activeSeconds, Action changed)
        {
            Model = model;
            Name = name;
            ActiveSeconds = activeSeconds;
            _changed = changed;
        }

        public bool IsDone
        {
            get => Model.Done;
            set
            {
                if (Model.Done == value) return;
                Model.Done = value;
                Model.DoneAt = value ? DateTime.UtcNow : (DateTime?)null;
                OnPropertyChanged();
                _changed?.Invoke();
            }
        }
    }

    /// <summary>マイルストーン 1 件 (一覧のカードと右側の詳細の両方で使う)。</summary>
    public class MilestoneRow : ObservableObject
    {
        private readonly Action _changed;

        public Milestone Model { get; }
        public ObservableCollection<MilestoneGameRow> Games { get; } = new ObservableCollection<MilestoneGameRow>();

        public MilestoneRow(Milestone model, Action changed)
        {
            Model = model;
            _changed = changed;
        }

        public string Title
        {
            get => Model.Title;
            set
            {
                if (Model.Title == value) return;
                Model.Title = value ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayTitle));
                _changed?.Invoke();
            }
        }

        public string DisplayTitle => string.IsNullOrWhiteSpace(Model.Title) ? "(無題)" : Model.Title;

        public string Description
        {
            get => Model.Description;
            set
            {
                if (Model.Description == value) return;
                Model.Description = value ?? string.Empty;
                OnPropertyChanged();
                _changed?.Invoke();
            }
        }

        public DateTime? DueDate
        {
            get => Model.DueDate;
            set
            {
                var v = value?.Date;
                if (Model.DueDate == v) return;
                Model.DueDate = v;
                OnPropertyChanged();
                RaiseComputed();
                _changed?.Invoke();
            }
        }

        public bool IsClosed => Model.Closed;

        public void SetClosed(bool closed)
        {
            if (Model.Closed == closed) return;
            Model.Closed = closed;
            Model.ClosedAt = closed ? DateTime.UtcNow : (DateTime?)null;
            OnPropertyChanged(nameof(IsClosed));
            RaiseComputed();
            _changed?.Invoke();
        }

        public int TotalCount => Games.Count;
        public int DoneCount => Games.Count(g => g.IsDone);
        public int OpenCount => TotalCount - DoneCount;
        public double Percent => TotalCount == 0 ? 0 : DoneCount * 100.0 / TotalCount;

        public string SummaryText => $"{Percent:F0}% 完了  ·  未完了 {OpenCount}  ·  完了 {DoneCount}";

        public string ActiveTotalFormatted
        {
            get
            {
                ulong sum = 0;
                foreach (var g in Games) sum += g.ActiveSeconds;
                return Hms.Format(sum);
            }
        }

        public bool IsOverdue => !Model.Closed && Model.DueDate.HasValue && Model.DueDate.Value.Date < DateTime.Today;

        public string DueText
        {
            get
            {
                if (Model.Closed)
                {
                    return Model.ClosedAt.HasValue
                        ? $"クローズ: {Model.ClosedAt.Value.ToLocalTime():yyyy/MM/dd}"
                        : "クローズ済み";
                }
                if (!Model.DueDate.HasValue) return "期限なし";

                var due = Model.DueDate.Value.Date;
                var days = (due - DateTime.Today).Days;
                if (days < 0) return $"期限: {due:yyyy/MM/dd} ({-days}日超過)";
                if (days == 0) return $"期限: {due:yyyy/MM/dd} (今日)";
                return $"期限: {due:yyyy/MM/dd} (あと{days}日)";
            }
        }

        public string ToggleLabel => Model.Closed ? "再オープン" : "クローズ";

        /// <summary>ゲームの増減や完了チェックが変わったときに呼ぶ。</summary>
        public void OnGamesChanged()
        {
            RaiseComputed();
            _changed?.Invoke();
        }

        private void RaiseComputed()
        {
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(DoneCount));
            OnPropertyChanged(nameof(OpenCount));
            OnPropertyChanged(nameof(Percent));
            OnPropertyChanged(nameof(SummaryText));
            OnPropertyChanged(nameof(ActiveTotalFormatted));
            OnPropertyChanged(nameof(IsOverdue));
            OnPropertyChanged(nameof(DueText));
            OnPropertyChanged(nameof(ToggleLabel));
        }
    }

    /// <summary>ゲーム選択ダイアログ用。選ばれたゲームの Id を持ち回る。</summary>
    internal class GameOption : GenericItemOption
    {
        public Guid GameId { get; }

        public GameOption(Guid gameId, string name, string description) : base(name, description)
        {
            GameId = gameId;
        }
    }

    public class MilestonesViewModel : ObservableObject
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private readonly IPlayniteAPI _api;
        private readonly string _pluginDataPath;
        private bool _loading;

        public ObservableCollection<MilestoneRow> Rows { get; } = new ObservableCollection<MilestoneRow>();
        public ICollectionView View { get; }

        public RelayCommand NewCommand { get; }
        public RelayCommand ToggleClosedCommand { get; }
        public RelayCommand DeleteCommand { get; }
        public RelayCommand AddGameCommand { get; }
        public RelayCommand<MilestoneGameRow> RemoveGameCommand { get; }

        public MilestonesViewModel(IPlayniteAPI api, string pluginDataPath)
        {
            _api = api;
            _pluginDataPath = pluginDataPath;

            NewCommand = new RelayCommand(NewMilestone);
            ToggleClosedCommand = new RelayCommand(ToggleClosed);
            DeleteCommand = new RelayCommand(DeleteSelected);
            AddGameCommand = new RelayCommand(AddGame);
            RemoveGameCommand = new RelayCommand<MilestoneGameRow>(RemoveGame);

            _loading = true;
            try
            {
                foreach (var m in MilestoneStore.Load(_pluginDataPath))
                {
                    Rows.Add(BuildRow(m));
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] MilestonesViewModel load failed");
            }
            _loading = false;

            View = new ListCollectionView(Rows)
            {
                Filter = o => ((MilestoneRow)o).IsClosed == _showClosed
            };
        }

        private bool _showClosed;
        public bool ShowClosed
        {
            get => _showClosed;
            set
            {
                if (_showClosed == value) return;
                _showClosed = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ShowOpen));
                Selected = null;
                View.Refresh();
            }
        }

        public bool ShowOpen
        {
            get => !_showClosed;
            set { if (value) ShowClosed = false; }
        }

        public string OpenLabel => $"オープン {Rows.Count(r => !r.IsClosed)}";
        public string ClosedLabel => $"クローズ {Rows.Count(r => r.IsClosed)}";

        private MilestoneRow _selected;
        public MilestoneRow Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(NoSelection));
            }
        }

        public bool HasSelection => _selected != null;
        public bool NoSelection => _selected == null;

        private MilestoneRow BuildRow(Milestone m)
        {
            MilestoneRow row = null;
            row = new MilestoneRow(m, Save);
            foreach (var item in m.Items)
            {
                row.Games.Add(BuildGameRow(item, row));
            }
            return row;
        }

        private MilestoneGameRow BuildGameRow(MilestoneItem item, MilestoneRow owner)
        {
            var game = _api.Database.Games.Get(item.GameId);
            var name = game?.Name ?? $"<削除済み: {item.GameId}>";
            var active = ActivityStore.Load(_pluginDataPath, item.GameId).TotalActiveSeconds;
            return new MilestoneGameRow(item, name, active, owner.OnGamesChanged);
        }

        private void Save()
        {
            if (_loading) return;
            MilestoneStore.Save(_pluginDataPath, Rows.Select(r => r.Model).ToList());
            OnPropertyChanged(nameof(OpenLabel));
            OnPropertyChanged(nameof(ClosedLabel));
        }

        private void NewMilestone()
        {
            var row = BuildRow(new Milestone { Title = "新しいマイルストーン" });
            Rows.Add(row);
            Save();
            if (_showClosed) ShowClosed = false;
            Selected = row;
        }

        private void ToggleClosed()
        {
            var row = Selected;
            if (row == null) return;
            row.SetClosed(!row.IsClosed);
            // 表示中の一覧 (オープン/クローズ) から外れるので選択も解除する
            Selected = null;
            View.Refresh();
        }

        private void DeleteSelected()
        {
            var row = Selected;
            if (row == null) return;
            var answer = _api.Dialogs.ShowMessage(
                $"マイルストーン「{row.DisplayTitle}」を削除しますか？\n(ゲームのプレイ記録は消えません)",
                "Real Time Counter",
                MessageBoxButton.YesNo);
            if (answer != MessageBoxResult.Yes) return;

            Selected = null;
            Rows.Remove(row);
            Save();
        }

        private void AddGame()
        {
            var row = Selected;
            if (row == null) return;

            try
            {
                var existing = new HashSet<Guid>(row.Games.Select(g => g.Model.GameId));
                var candidates = _api.Database.Games
                    .Where(g => !existing.Contains(g.Id) && !string.IsNullOrEmpty(g.Name))
                    .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();

                Func<string, List<GenericItemOption>> search = query =>
                {
                    var q = (query ?? string.Empty).Trim();
                    return candidates
                        .Where(g => q.Length == 0 || g.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                        .Take(200)
                        .Select(g => (GenericItemOption)new GameOption(
                            g.Id, g.Name, "プレイ時間 " + Hms.Format(g.Playtime)))
                        .ToList();
                };

                var picked = _api.Dialogs.ChooseItemWithSearch(
                    search(string.Empty), search, string.Empty, "マイルストーンに追加するゲーム") as GameOption;
                if (picked == null) return;

                var item = new MilestoneItem { GameId = picked.GameId };
                row.Model.Items.Add(item);
                row.Games.Add(BuildGameRow(item, row));
                row.OnGamesChanged();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] AddGame failed");
            }
        }

        private void RemoveGame(MilestoneGameRow gameRow)
        {
            var row = Selected;
            if (row == null || gameRow == null) return;
            row.Model.Items.Remove(gameRow.Model);
            row.Games.Remove(gameRow);
            row.OnGamesChanged();
        }
    }
}

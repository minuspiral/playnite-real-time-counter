using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using RealTimeCounter.Models;
using RealTimeCounter.Services;
using RealTimeCounter.Views;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace RealTimeCounter
{
    public class RealTimeCounterPlugin : GenericPlugin
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        public override Guid Id { get; } = Guid.Parse("d5b8f3e1-7c2a-4f9b-9e0c-8a3b1d6e5f7c");

        private RealTimeCounterSettings Settings { get; }

        // 同時起動 (Playnite はゲームを並列起動できる) を考慮し、ゲーム単位でトラッカーを保持
        private readonly ConcurrentDictionary<Guid, ActivityTracker> _trackers = new ConcurrentDictionary<Guid, ActivityTracker>();

        // オーバーレイは同時に 1 つだけ表示。最新のゲームを優先。
        private OverlayWindow _overlay;
        private GlobalHotkey _toggleHotkey;
        private bool _overlayUserHidden; // ユーザーが手動で隠した状態

        public RealTimeCounterPlugin(IPlayniteAPI api) : base(api)
        {
            Settings = new RealTimeCounterSettings(this);
            Properties = new GenericPluginProperties { HasSettings = true };
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                RegisterToggleHotkey();

                if (Settings.InjectIntoGameActivity)
                {
                    var injector = new GameActivityTabInjector(PlayniteApi, GetPluginUserDataPath());
                    injector.Register();
                }

                // 低レベルマウスフック (クリック検出用)。メッセージポンプのある UI スレッドで設置
                MouseHook.Install();
            });
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                CloseOverlay();
                _toggleHotkey?.Dispose();
                _toggleHotkey = null;
                MouseHook.Uninstall();
            });
        }

        private void RegisterToggleHotkey()
        {
            // 設定値 → ダメなら一般的に空きやすい候補を順に試す
            var candidates = new List<string> { Settings.OverlayHotkey };
            foreach (var fallback in new[] { "Shift+Alt+O", "Ctrl+Shift+O", "Win+Alt+O", "Shift+Alt+T", "Pause" })
            {
                if (!candidates.Contains(fallback, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(fallback);
            }

            foreach (var combo in candidates)
            {
                if (!GlobalHotkey.TryParse(combo, out var mods, out var vk))
                {
                    Logger.Warn($"[RTC] Hotkey parse failed: '{combo}'");
                    continue;
                }
                var hk = new GlobalHotkey(0x52544300, mods, vk, ToggleOverlayVisibility);
                if (hk.Register())
                {
                    _toggleHotkey = hk;
                    Logger.Info($"[RTC] Overlay toggle hotkey: {combo}");
                    return;
                }
                hk.Dispose();
            }
            Logger.Warn("[RTC] All hotkey candidates failed; overlay toggle unavailable until conflict resolved.");
        }

        private void ToggleOverlayVisibility()
        {
            PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                if (_overlay == null)
                {
                    Logger.Info("[RTC] Toggle: no overlay to toggle (game not running?)");
                    return;
                }
                if (_overlay.Visibility == Visibility.Visible)
                {
                    _overlay.Hide();
                    _overlayUserHidden = true;
                    Logger.Info("[RTC] Toggle: overlay hidden");
                }
                else
                {
                    _overlay.Show();
                    _overlayUserHidden = false;
                    Logger.Info("[RTC] Toggle: overlay shown");
                }
            });
        }

        private void ShowOverlayFor(ActivityTracker tracker, string gameName)
        {
            if (!Settings.ShowOverlay) return;
            try
            {
                PlayniteApi.MainView.UIDispatcher.Invoke(() =>
                {
                    CloseOverlay();

                    // 既定ではゲーム起動のたびに隠した状態で始め、ホットキーで表示する
                    if (Settings.OverlayStartHidden) _overlayUserHidden = true;

                    var corner = OverlayCorner.TopRight;
                    Enum.TryParse(Settings.OverlayCorner, true, out corner);

                    _overlay = new OverlayWindow(tracker, gameName, corner);
                    _overlay.Closed += (s, e) => { if (_overlay == s) _overlay = null; };
                    if (!_overlayUserHidden) _overlay.Show();
                });
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] ShowOverlayFor failed");
            }
        }

        private void CloseOverlay()
        {
            try
            {
                if (_overlay != null)
                {
                    _overlay.Close();
                    _overlay = null;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] CloseOverlay: {ex.Message}");
            }
        }

        public override ISettings GetSettings(bool firstRunSettings) => Settings;
        public override UserControl GetSettingsView(bool firstRunView) => new RealTimeCounterSettingsView();

        public override void OnGameStarted(OnGameStartedEventArgs args)
        {
            var game = args?.Game;
            if (game == null) return;

            try
            {
                var pids = CollectPids(args);
                var tracker = new ActivityTracker(
                    pids,
                    Settings.IdleThresholdSeconds,
                    Settings.RequireForeground,
                    Settings.BypassIdleDuringStreaming,
                    StreamingDetector.ParseExtras(Settings.ExtraStreamingProcesses),
                    Settings.AlwaysUseCursorIdle,
                    Settings.CursorJitterPx);

                _trackers[game.Id] = tracker;
                tracker.Start();

                Logger.Info($"[RTC] OnGameStarted '{game.Name}' pids=[{string.Join(",", pids)}]");

                // オーバーレイ表示 (UI スレッドへディスパッチ)
                ShowOverlayFor(tracker, game.Name);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[RTC] Failed to start tracker for '{game.Name}'");
            }
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            var game = args?.Game;
            if (game == null) return;

            if (!_trackers.TryRemove(game.Id, out var tracker))
            {
                Logger.Warn($"[RTC] OnGameStopped: no tracker for '{game.Name}'");
                return;
            }

            try
            {
                tracker.Stop();
                var activeSeconds = tracker.ActiveSeconds;
                var sessionSeconds = (ulong)Math.Max(0, args.ElapsedSeconds);

                Logger.Info($"[RTC] OnGameStopped '{game.Name}' session={sessionSeconds}s active={activeSeconds}s");

                // オーバーレイ閉じる
                PlayniteApi.MainView.UIDispatcher.Invoke(CloseOverlay);

                // セッション履歴を保存
                ActivityStore.RecordSession(
                    GetPluginUserDataPath(),
                    game.Id,
                    tracker.StartedAtUtc,
                    activeSeconds,
                    sessionSeconds);

                // 設定に応じて Playnite 標準の Playtime を上書き
                if (Settings.OverridePlaytime)
                {
                    OverridePlaytime(game.Id, activeSeconds, sessionSeconds);
                }

                // 設定に応じて GameActivity のセッション ElapsedSeconds を上書き
                if (Settings.IntegrateWithGameActivity)
                {
                    var delay = TimeSpan.FromSeconds(Math.Max(0, Settings.GameActivityPatchDelaySeconds));
                    // fire-and-forget: GameActivity 側の書き込み完了を待ってから非同期で更新
                    _ = GameActivityBridge.PatchSessionAsync(
                        GetPluginUserDataPath(),
                        game.Id,
                        tracker.StartedAtUtc,
                        activeSeconds,
                        sessionSeconds,
                        delay);
                }

            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[RTC] Failed to finalize tracker for '{game.Name}'");
            }
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            yield return new GameMenuItem
            {
                Description = "実プレイ時間を表示",
                MenuSection = "Real Time Counter",
                Action = menuArgs => ShowGameActiveTime(menuArgs.Games)
            };

            // オープン中のマイルストーンごとに「追加」項目を出す
            var dataPath = GetPluginUserDataPath();
            foreach (var milestone in MilestoneStore.Load(dataPath).Where(m => !m.Closed))
            {
                var milestoneId = milestone.Id;
                var title = string.IsNullOrWhiteSpace(milestone.Title) ? "(無題)" : milestone.Title;
                yield return new GameMenuItem
                {
                    Description = title,
                    MenuSection = "Real Time Counter|マイルストーンに追加",
                    Action = menuArgs =>
                    {
                        var added = MilestoneStore.AddGames(dataPath, milestoneId, menuArgs.Games.Select(g => g.Id));
                        Logger.Info($"[RTC] Added {added} game(s) to milestone '{title}'");
                    }
                };
            }
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem
            {
                Description = "Games activities (実プレイ時間)",
                MenuSection = "@Real Time Counter",
                Action = _ => OpenActivityList()
            };

            yield return new MainMenuItem
            {
                Description = "設定を開く",
                MenuSection = "@Real Time Counter",
                Action = _ => PlayniteApi.MainView.OpenPluginSettings(Id)
            };

            yield return new MainMenuItem
            {
                Description = "選択中のゲームの実プレイ時間を表示",
                MenuSection = "@Real Time Counter",
                Action = _ =>
                {
                    var selected = PlayniteApi.MainView.SelectedGames?.ToList();
                    if (selected == null || selected.Count == 0)
                    {
                        PlayniteApi.Dialogs.ShowMessage("ゲームを選択してください。", "Real Time Counter");
                        return;
                    }
                    ShowGameActiveTime(selected);
                }
            };
        }

        private void OpenActivityList()
        {
            try
            {
                var vm = new ActivityListViewModel(PlayniteApi, GetPluginUserDataPath());
                var view = new ActivityListView { DataContext = vm };

                var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions
                {
                    ShowMinimizeButton = true,
                    ShowMaximizeButton = true
                });
                window.Title = "Games activities — Real Time Counter";
                window.Content = view;
                window.Width = 1000;
                window.Height = 650;
                window.Owner = Application.Current.MainWindow;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] OpenActivityList failed");
                PlayniteApi.Dialogs.ShowErrorMessage("ビューを開けませんでした: " + ex.Message, "Real Time Counter");
            }
        }

        private void ShowGameActiveTime(List<Game> games)
        {
            if (games == null || games.Count == 0) return;
            var path = GetPluginUserDataPath();

            var lines = new List<string>();
            foreach (var game in games)
            {
                var record = ActivityStore.Load(path, game.Id);
                var session = record.TotalSessionSeconds;
                var active = record.TotalActiveSeconds;
                var idle = session > active ? session - active : 0UL;
                lines.Add(
                    $"{game.Name}\n" +
                    $"  プレイ時間 (合計):   {FormatHms(session)}\n" +
                    $"  アイドル時間 (合計): {FormatHms(idle)}\n" +
                    $"  実時間 (プレイ − アイドル): {FormatHms(active)}\n" +
                    $"  セッション数: {record.Sessions?.Count ?? 0}");
            }
            PlayniteApi.Dialogs.ShowMessage(string.Join("\n\n", lines), "Real Time Counter");
        }

        private void OverridePlaytime(Guid gameId, ulong activeSeconds, ulong sessionSeconds)
        {
            try
            {
                // OnGameStopped 時点で Playnite はすでに今回のセッション時間を Game.Playtime に加算している
                // 「セッション秒数」を「実アクティブ秒数」に置き換えるため、差分を補正する
                var fresh = PlayniteApi.Database.Games.Get(gameId);
                if (fresh == null) return;

                long current = (long)fresh.Playtime;
                long adjustment = (long)activeSeconds - (long)sessionSeconds;
                long updated = current + adjustment;
                if (updated < 0) updated = 0;

                fresh.Playtime = (ulong)updated;
                PlayniteApi.Database.Games.Update(fresh);
                Logger.Info($"[RTC] Playtime overridden for '{fresh.Name}': {current}s -> {updated}s");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] OverridePlaytime failed");
            }
        }

        private static IEnumerable<int> CollectPids(OnGameStartedEventArgs args)
        {
            var pids = new List<int>();
            if (args.StartedProcessId > 0)
            {
                pids.Add(args.StartedProcessId);

                // 起動プロセスと同名の兄弟/子プロセスも前面判定対象に含めると
                // ランチャー → 本体起動のような構成でも正しく前面判定できる
                try
                {
                    var main = System.Diagnostics.Process.GetProcessById(args.StartedProcessId);
                    var name = main.ProcessName;
                    foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                    {
                        if (p.Id != args.StartedProcessId && !pids.Contains(p.Id))
                        {
                            pids.Add(p.Id);
                        }
                    }
                }
                catch { }
            }
            return pids;
        }

        private static string FormatHms(ulong seconds)
        {
            var ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1)
            {
                return $"{(int)ts.TotalHours}h {ts.Minutes}m {ts.Seconds}s";
            }
            if (ts.TotalMinutes >= 1)
            {
                return $"{ts.Minutes}m {ts.Seconds}s";
            }
            return $"{ts.Seconds}s";
        }
    }
}

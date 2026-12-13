using Playnite.SDK;
using RealTimeCounter.Views;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// GameActivity プラグイン (Lacro59) の "Games activities" ウィンドウに
    /// "Real Time Counter" タブを動的注入する。WPF クラスハンドラで TabControl の
    /// Loaded イベントをフックし、GameActivityView 配下の TabControl のみ識別する。
    ///
    /// フォーク・ビルド不要。GA がインストールされていない環境では何も起きない。
    /// </summary>
    public class GameActivityTabInjector
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private const string GameActivityViewTypeName = "GameActivity.Views.GameActivityView";
        private const string OurViewTypeName = "RealTimeCounter.Views.ActivityListView";
        private const string OurTabName = "RealTimeCounterTab";

        private readonly IPlayniteAPI _api;
        private readonly string _pluginDataPath;
        private readonly RealTimeCounterSettings _settings;
        private bool _registered;

        public GameActivityTabInjector(IPlayniteAPI api, string pluginDataPath, RealTimeCounterSettings settings = null)
        {
            _api = api;
            _pluginDataPath = pluginDataPath;
            _settings = settings;
        }

        public void Register()
        {
            if (_registered) return;
            try
            {
                EventManager.RegisterClassHandler(
                    typeof(TabControl),
                    FrameworkElement.LoadedEvent,
                    new RoutedEventHandler(OnTabControlLoaded));
                _registered = true;
                Logger.Info("[RTC] GameActivity tab injector registered.");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] Tab injector register failed");
            }
        }

        // WPF クラスハンドラは Unregister 不可。プラグイン寿命中ずっと有効。
        // 想定起動回数は多くないので問題にはならない。

        private void OnTabControlLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!(sender is TabControl tc)) return;
                if (!IsGameActivityTabControl(tc)) return;
                if (AlreadyInjected(tc)) return;

                InjectTab(tc);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] OnTabControlLoaded failed");
            }
        }

        /// <summary>
        /// この TabControl の祖先に GameActivityView があれば true。
        /// 自分自身 (ActivityListView 内の TabControl) は除外。
        /// </summary>
        private static bool IsGameActivityTabControl(DependencyObject element)
        {
            var cur = VisualTreeHelper.GetParent(element);
            while (cur != null)
            {
                var typeName = cur.GetType().FullName;
                if (typeName == OurViewTypeName) return false;
                if (typeName == GameActivityViewTypeName) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private static bool AlreadyInjected(TabControl tc)
        {
            foreach (var item in tc.Items)
            {
                if (item is TabItem ti && OurTabName.Equals(ti.Name, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private void InjectTab(TabControl tc)
        {
            try
            {
                var vm = new ActivityListViewModel(_api, _pluginDataPath, _settings);
                var content = new ActivityListView { DataContext = vm };

                var tab = new TabItem
                {
                    Name = OurTabName,
                    Header = "Real Time Counter",
                    Content = content
                };
                tc.Items.Add(tab);
                Logger.Info("[RTC] Real Time Counter tab injected into GameActivity window.");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] InjectTab failed");
            }
        }
    }
}

using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace RealTimeCounter.Views
{
    public partial class ActivityListView : UserControl
    {
        public ActivityListView()
        {
            InitializeComponent();
        }

        private GridViewColumnHeader _sortColumn;
        private ListSortDirection _sortDirection = ListSortDirection.Descending;

        protected override void OnInitialized(EventArgs e)
        {
            base.OnInitialized(e);
            AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(OnHeaderClick));
        }

        private void OnHeaderClick(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is GridViewColumnHeader header) || header.Column == null) return;
            if (!(header.Column.DisplayMemberBinding is Binding binding)) return;

            var displayPath = binding.Path?.Path;
            if (string.IsNullOrEmpty(displayPath)) return;

            var listView = FindAncestor<ListView>(header);
            if (listView == null) return;

            if (!MapSortMember(listView.Name, displayPath, out var target, out var sortBy)) return;

            if (_sortColumn == header)
            {
                _sortDirection = _sortDirection == ListSortDirection.Ascending
                    ? ListSortDirection.Descending
                    : ListSortDirection.Ascending;
            }
            else
            {
                _sortColumn = header;
                _sortDirection = ListSortDirection.Descending;
            }

            if (DataContext is ActivityListViewModel vm)
            {
                vm.Sort(sortBy, _sortDirection, target);
            }
        }

        private static bool MapSortMember(string listViewName, string displayPath, out string target, out string member)
        {
            target = null; member = null;
            switch (listViewName)
            {
                case "GamesList": target = "Games"; break;
                case "SessionsList": target = "Sessions"; break;
                case "DailyList": target = "Daily"; break;
                default: return false;
            }

            switch (displayPath)
            {
                // Games tab
                case "SessionTimeFormatted": member = "TotalSessionSeconds"; break;
                case "IdleTimeFormatted":    member = "IdleSeconds"; break;
                case "ActiveTimeFormatted":  member = "TotalActiveSeconds"; break;
                case "LastSessionFormatted": member = "LastSessionUtc"; break;

                // Sessions tab
                case "StartedFormatted":     member = "StartedAt"; break;
                case "SessionFormatted":     member = "SessionSeconds"; break;
                case "ActiveFormatted":      member = "ActiveSeconds"; break;
                case "IdleFormatted":        member = "IdleSeconds"; break;
                case "ActiveRatioFormatted": member = "ActiveSeconds"; break; // 比率 ≒ Active で代用
                case "Note":                 member = "Edited"; break;

                // Daily tab
                case "DateFormatted":        member = "Date"; break;

                default: member = displayPath; break;
            }
            return true;
        }

        private static T FindAncestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null && !(d is T))
            {
                d = VisualTreeHelper.GetParent(d);
            }
            return d as T;
        }
    }
}

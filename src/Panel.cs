using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ScreenTime
{
    public partial class Program
    {
        private static string Friendly(string app)
        {
            switch ((app ?? "").ToLowerInvariant())
            {
                case "chrome":
                    return "Google Chrome";
                case "msedge":
                    return "Microsoft Edge";
                case "code":
                    return "Visual Studio Code";
                case "firefox":
                    return "Firefox";
                case "explorer":
                    return "File Explorer";
                case "winword":
                    return "Word";
                case "powerpnt":
                    return "PowerPoint";
                default:
                    return app;
            }
        }

        private string CategoryColor(string category)
        {
            return colors.ContainsKey(category) ? colors[category] : colors["Other"];
        }

        private void MovePeriod(int direction)
        {
            selectedDate = CalendarPeriod.Move(
                selectedDate,
                Find<ComboBox>("RangeBox").SelectedIndex,
                direction
            );
            followToday = selectedDate == DateTime.Today;
            Refresh();
        }

        private void Refresh()
        {
            Find<Button>("InboxButton").Content =
                (state.Activities.Any(a => a.NeedsCategoryReview) ? "● " : "")
                + Local("Review", "İncele");
            int range = Find<ComboBox>("RangeBox").SelectedIndex;
            if (followToday)
                selectedDate = DateTime.Today;
            if (Find<DatePicker>("HistoryDate").SelectedDate != selectedDate)
                Find<DatePicker>("HistoryDate").SelectedDate = selectedDate;
            var rows = state.Activities.Where(a => InRange(a.Day)).ToList();
            double total = rows.Sum(a => a.Seconds);
            Find<TextBlock>("DateLabel").Text = RangeName();
            Find<Button>("CalendarReturnButton").Visibility = calendarReturnMonth.HasValue
                ? Visibility.Visible
                : Visibility.Collapsed;
            if (calendarReturnMonth.HasValue)
                Find<Button>("CalendarReturnButton").Content =
                    "‹  Calendar · " + calendarReturnMonth.Value.ToString("MMMM yyyy");
            Find<TextBlock>("TotalTime").Text = Logic.Duration(total);
            Find<TextBlock>("ChartCaption").Text =
                range == 0 ? Local("day's active time", "günlük süre")
                : range == 1 ? Local("week's active time", "haftalık süre")
                : Local("month's active time", "aylık süre");
            var legend = Find<StackPanel>("CategoryLegend");
            legend.Children.Clear();
            foreach (string category in Logic.Categories)
            {
                double amount = rows.Where(a => a.Category == category).Sum(a => a.Seconds);
                var item = new Grid
                {
                    Margin = new Thickness(0, 6, 0, 6),
                    ToolTip =
                        category
                        + ": "
                        + Logic.Duration(amount)
                        + (total > 0 ? " · " + Math.Round(100 * amount / total) + "%" : ""),
                };
                item.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(13) });
                item.ColumnDefinitions.Add(
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }
                );
                item.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                item.Children.Add(
                    new Border
                    {
                        Width = 7,
                        Height = 7,
                        CornerRadius = new CornerRadius(4),
                        Background = Brush(CategoryColor(category)),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                    }
                );
                var label = new TextBlock
                {
                    Text = CategoryName(category),
                    FontSize = 11,
                    Foreground = Brush("#C3C3C3"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(label, 1);
                item.Children.Add(label);
                var time = new TextBlock
                {
                    Text = Logic.Duration(amount),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(4, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(time, 2);
                item.Children.Add(time);
                legend.Children.Add(item);
            }
            string[] tabs = { "CategoriesButton", "AppsButton", "PagesButton" };
            for (int i = 0; i < tabs.Length; i++)
            {
                Find<Button>(tabs[i]).Background = Brush(i == viewMode ? "#414141" : "#202020");
                Find<Button>(tabs[i]).Foreground = Brush(i == viewMode ? "#74D0FF" : "#B5B5B5");
            }
            var slices = Chart.Summarize(rows, viewMode);
            DrawDonut(slices, total);
            var list = Find<ListBox>("ActivityList");
            var selected = list.SelectedItem as ActivityView;
            var views = slices
                .OrderByDescending(s => s.Seconds)
                .Select(s => new ActivityView
                {
                    Name =
                        viewMode == 1 ? Friendly(s.Name)
                        : viewMode == 0 ? CategoryName(s.Name)
                        : s.Name,
                    Category = s.Category,
                    Seconds = s.Seconds,
                    Time = Logic.Duration(s.Seconds),
                    Color = CategoryColor(s.Category),
                    Source = s.Source,
                    RecordCount = s.RecordCount,
                    ReviewVisibility =
                        viewMode == 2
                        && rows.Any(a =>
                            a.App == s.Source.App
                            && a.Domain == s.Source.Domain
                            && a.Title == s.Source.Title
                            && a.NeedsCategoryReview
                        )
                            ? Visibility.Visible
                            : Visibility.Collapsed,
                    Detail =
                        viewMode == 0
                            ? (
                                total > 0
                                    ? Math.Round(100 * s.Seconds / total)
                                        + Local("% of active time", "% etkin süre")
                                    : Local("No activity", "Etkinlik yok")
                            )
                        : viewMode == 1 ? s.Category
                        : s.Category + " · " + Friendly(s.Source.App),
                    Tooltip =
                        (viewMode == 1 ? Friendly(s.Name) : s.Name)
                        + "\n"
                        + s.Category
                        + " · "
                        + Logic.Duration(s.Seconds)
                        + (String.IsNullOrEmpty(s.Source.Domain) ? "" : "\n" + s.Source.Domain),
                })
                .ToList();
            if (viewMode == 1)
                views = rows.GroupBy(a => a.App)
                    .Select(g =>
                    {
                        var dominant = g.GroupBy(a => a.Category)
                            .OrderByDescending(c => c.Sum(a => a.Seconds))
                            .First()
                            .Key;
                        return new ActivityView
                        {
                            Name = Friendly(g.Key),
                            Category = dominant,
                            Source = g.First(),
                            Seconds = g.Sum(a => a.Seconds),
                            Time = Logic.Duration(g.Sum(a => a.Seconds)),
                            Color = CategoryColor(dominant),
                            Detail = Local(
                                "View activity & resources  ›",
                                "Etkinlik ve kaynaklar  ›"
                            ),
                            ReviewVisibility = g.Any(a => a.NeedsCategoryReview)
                                ? Visibility.Visible
                                : Visibility.Collapsed,
                            Tooltip = "Click to see " + Friendly(g.Key) + " details",
                        };
                    })
                    .OrderByDescending(v => v.Seconds)
                    .ToList();
            refreshing = true;
            list.ItemsSource = views;
            if (selected != null)
                list.SelectedItem = views.FirstOrDefault(v =>
                    v.Name == selected.Name
                    && v.Category == selected.Category
                    && v.Source.App == selected.Source.App
                    && (viewMode != 2 || v.Source.Domain == selected.Source.Domain)
                );
            refreshing = false;
            if (list.SelectedItem == null)
                Find<StackPanel>("CategoryEditor").Visibility = Visibility.Collapsed;
            else if (viewMode == 2)
                UpdateReviewStatus((ActivityView)list.SelectedItem);
            Find<TextBlock>("EmptyLabel").Visibility =
                views.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<TextBlock>("CurrentLabel").Text =
                paused ? Local("Only on this PC", "Yalnız bu bilgisayarda")
                : previous != null && previous.PrivacyBlocked
                    ? Local(
                        "Browser skipped · privacy setting",
                        "Tarayıcı atlandı · gizlilik ayarı"
                    )
                : previous != null && !previous.Idle ? Friendly(previous.App)
                : Local("Only on this PC", "Yalnız bu bilgisayarda");
            Find<TextBlock>("EmptyLabel").Text = Local(
                "No activity in this period.\nUse the arrows or calendar to view saved history.",
                "Bu dönemde etkinlik yok.\nGeçmiş için takvimi veya okları kullanın."
            );
            DrawRecentDays();
            if (showingBackground && detailApp == null)
                ShowBackground(true);
            if (detailApp != null)
                ShowAppDetails(detailApp, true);
            if (showingCalendar)
                RefreshCalendar();
        }

        private void DrawRecentDays()
        {
            DateTime end = selectedDate.Date,
                start = end < DateTime.MinValue.AddDays(6) ? DateTime.MinValue : end.AddDays(-6);
            string first = start.ToString(
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture
            );
            string last = end.ToString(
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture
            );
            var data = state
                .Activities.Where(a =>
                    String.CompareOrdinal(a.Day, first) >= 0
                    && String.CompareOrdinal(a.Day, last) <= 0
                )
                .GroupBy(a => a.Day)
                .ToDictionary(g => g.Key, g => g.Sum(a => a.Seconds));
            double max = Math.Max(1, data.Values.DefaultIfEmpty(0).Max());
            Find<TextBlock>("RecentRange").Text =
                start.ToString("d MMM") + " – " + end.ToString("d MMM");
            var grid = Find<Grid>("RecentDays");
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            for (int i = 0; i < 7; i++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                DateTime date = start.AddDays(i);
                string key = date.ToString(
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture
                );
                double seconds;
                data.TryGetValue(key, out seconds);
                var content = new StackPanel();
                content.Children.Add(
                    new TextBlock
                    {
                        Text = seconds > 0 ? (seconds / 3600).ToString("0.#") + "h" : "—",
                        FontSize = 10,
                        Foreground = Brush("#C6CDD1"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                    }
                );
                var track = new Grid { Height = 20, Margin = new Thickness(0, 6, 0, 7) };
                track.Children.Add(
                    new Border
                    {
                        Width = 22,
                        CornerRadius = new CornerRadius(4),
                        Background = Brush("#373B3E"),
                    }
                );
                track.Children.Add(
                    new Border
                    {
                        Width = 22,
                        Height = seconds > 0 ? Math.Max(3, 20 * seconds / max) : 0,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        CornerRadius = new CornerRadius(4),
                        Background = Brush(date == end ? "#4CC2FF" : "#58859A"),
                    }
                );
                content.Children.Add(track);
                content.Children.Add(
                    new TextBlock
                    {
                        Text = date.ToString("ddd"),
                        FontSize = 10,
                        Foreground = Brush(date == end ? "#8BDBFF" : "#9FA9AE"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                    }
                );
                var button = new Button
                {
                    Content = content,
                    Background = Brush("Transparent"),
                    Padding = new Thickness(2),
                    ToolTip =
                        date.ToString("D")
                        + " · "
                        + (
                            seconds > 0
                                ? Logic.Duration(seconds)
                                : Local("No recorded activity", "Kayıt yok")
                        ),
                };
                System.Windows.Automation.AutomationProperties.SetName(
                    button,
                    button.ToolTip.ToString()
                );
                button.Click += (s, e) =>
                {
                    selectedDate = date;
                    followToday = date == DateTime.Today;
                    Find<ComboBox>("RangeBox").SelectedIndex = 0;
                    Refresh();
                };
                Grid.SetColumn(button, i);
                grid.Children.Add(button);
            }
        }

        private void DrawDonut(List<ActivitySlice> slices, double total)
        {
            var canvas = Find<Canvas>("Donut");
            canvas.Children.Clear();
            canvas.Children.Add(
                new System.Windows.Shapes.Path
                {
                    Data = Chart.Arc(-90, 360),
                    Stroke = Brush("#3D3D3D"),
                    StrokeThickness = 20,
                }
            );
            double angle = -90;
            foreach (var slice in slices)
            {
                double sweep = 360 * slice.Seconds / total;
                double gap = slices.Count > 1 ? Math.Min(2.5, sweep * 0.12) : 0;
                var segment = new System.Windows.Shapes.Path
                {
                    Data = Chart.Arc(angle + gap / 2, sweep - gap),
                    Stroke = Brush(CategoryColor(slice.Category)),
                    StrokeThickness = 20,
                    ToolTip =
                        (viewMode == 1 ? Friendly(slice.Name) : slice.Name)
                        + "\n"
                        + slice.Category
                        + " · "
                        + Logic.Duration(slice.Seconds)
                        + " · "
                        + Math.Round(100 * slice.Seconds / total)
                        + "%",
                    Cursor = System.Windows.Input.Cursors.Hand,
                };
                var captured = slice;
                segment.MouseEnter += (s, e) =>
                {
                    segment.StrokeThickness = 24;
                };
                segment.MouseLeave += (s, e) =>
                {
                    segment.StrokeThickness = 20;
                };
                segment.MouseLeftButtonUp += (s, e) =>
                {
                    var list = Find<ListBox>("ActivityList");
                    var row = list
                        .Items.Cast<ActivityView>()
                        .FirstOrDefault(v =>
                            viewMode == 1
                                ? v.Source.App == captured.Source.App
                                : v.Source == captured.Source && v.Category == captured.Category
                        );
                    if (row != null)
                    {
                        list.SelectedItem = row;
                        list.ScrollIntoView(row);
                    }
                };
                canvas.Children.Add(segment);
                angle += sweep;
            }
        }

        private sealed class EditorLocation
        {
            public string Key;
            public Action Restore;
            public double Offset;
            public bool Background;
            public StackPanel Panel;
            public Button TrainingButton;
            public TextBlock TrainingStatus;
        }

        private readonly Stack<EditorLocation> editorHistory = new Stack<EditorLocation>();
        private EditorLocation editorLocation;
        private EditorLocation returningEditor;

        private void OpenEditor(StackPanel panel, string key, Action restore)
        {
            var scroll = Find<ScrollViewer>("EditorScroll");
            bool same = editorLocation != null && editorLocation.Key == key;
            double offset =
                returningEditor != null ? returningEditor.Offset
                : same ? scroll.VerticalOffset
                : 0;
            if (returningEditor == null && !same && editorLocation != null)
            {
                editorLocation.Offset = scroll.VerticalOffset;
                editorHistory.Push(editorLocation);
            }
            editorLocation = new EditorLocation
            {
                Key = key,
                Restore = restore,
                Background = showingBackground,
                Panel = key == "settings" || key == "category-words" ? panel : null,
                TrainingButton = trainCategoryButton,
                TrainingStatus = trainingStatus,
            };
            showingCalendar = false;
            Find<ContentControl>("EditorContent").Content = panel;
            Find<Grid>("EditorPanel").Visibility = Visibility.Visible;
            Find<ScrollViewer>("MainScroll").Visibility = Visibility.Collapsed;
            window.UpdateLayout();
            scroll.ScrollToVerticalOffset(offset);
        }

        private void CloseEditor()
        {
            if (editorHistory.Count > 0)
            {
                returningEditor = editorHistory.Pop();
                showingBackground = returningEditor.Background;
                try
                {
                    if (returningEditor.Panel == null)
                        returningEditor.Restore();
                    else
                    {
                        detailApp = null;
                        showingBackground = false;
                        trainCategoryButton = returningEditor.TrainingButton;
                        trainingStatus = returningEditor.TrainingStatus;
                        OpenEditor(
                            returningEditor.Panel,
                            returningEditor.Key,
                            returningEditor.Restore
                        );
                        UpdateTrainingStatus();
                    }
                }
                finally
                {
                    returningEditor = null;
                }
                return;
            }
            ReturnToDashboard();
        }

        private void ReturnToDashboard()
        {
            editorHistory.Clear();
            editorLocation = null;
            showingCalendar = false;
            detailApp = null;
            showingBackground = false;
            Find<ListBox>("ActivityList").SelectedItem = null;
            Find<Grid>("EditorPanel").Visibility = Visibility.Collapsed;
            Find<ContentControl>("EditorContent").Content = null;
            Find<ScrollViewer>("MainScroll").Visibility = Visibility.Visible;
            Refresh();
        }

        private MessageBoxResult Prompt(string text, string title, MessageBoxButton buttons)
        {
            keepOpen = true;
            try
            {
                return MessageBox.Show(window, text, title, buttons);
            }
            finally
            {
                keepOpen = false;
            }
        }
    }
}

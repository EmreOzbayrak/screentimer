using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ScreenTime
{
    public class ActivityView
    {
        public string Name { get; set; }
        public string Detail { get; set; }
        public string Category { get; set; }
        public string Time { get; set; }
        public string Color { get; set; }
        public string Tooltip { get; set; }
        public Visibility ReviewVisibility { get; set; }
        public Activity Source;
        public int RecordCount;
        public double Seconds;
    }

    public partial class Program
    {
        private Window window;
        private State state;
        private Store store;
        private Tracker tracker = new Tracker();
        private VisitRecorder visits = new VisitRecorder();
        private ResourceMonitor resources = new ResourceMonitor();
        private Task<ResourceSnapshot> resourceTask;
        private int resourceGeneration,
            taskGeneration;
        private DateTime nextResourceSample = DateTime.MinValue;
        private ResourceSnapshot latestResources;
        private List<ResourceInterval> liveResources = new List<ResourceInterval>();
        private string detailApp;
        private bool showingBackground;
        private int backgroundSort;
        private Forms.NotifyIcon tray;
        private DispatcherTimer timer;
        private bool paused,
            exiting;
        private TrackingAvailability availability = new TrackingAvailability();
        private bool locked
        {
            get { return availability.Blocked; }
        }
        private Snapshot previous;
        private Stopwatch elapsed = Stopwatch.StartNew();
        private Stopwatch saveClock = Stopwatch.StartNew();
        private string lastError;
        private int refreshTick;
        private int viewMode = 1;
        private DateTime selectedDate = DateTime.Today;
        private bool followToday = true;
        private bool refreshing,
            keepOpen,
            smokeMode;
        private static Mutex mutex;
        private static EventWaitHandle activate;
        private static EventWaitHandle stop;
        private readonly Dictionary<string, string> colors = new Dictionary<string, string>
        {
            { "Work", "#4CC2FF" },
            { "Education", "#80D5AA" },
            { "Fun", "#F4BA76" },
            { "Social", "#C5A2EF" },
            { "Other", "#A5ADB8" },
        };

        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Contains("--check-storage"))
            {
                try
                {
                    UserStorage.Verify();
                }
                catch
                {
                    Environment.ExitCode = 1;
                }
                return;
            }
            bool first;
            string scope = args.Contains("--smoke-test") ? ".Smoke" : "";
            mutex = new Mutex(true, "Local\\ScreenTime.Desktop.v1" + scope, out first);
            activate = new EventWaitHandle(
                false,
                EventResetMode.AutoReset,
                "Local\\ScreenTime.Desktop.Activate.v1" + scope
            );
            stop = new EventWaitHandle(
                false,
                EventResetMode.AutoReset,
                "Local\\ScreenTime.Desktop.Stop.v1" + scope
            );
            if (args.Contains("--quit"))
            {
                if (!first)
                    stop.Set();
                return;
            }
            if (!first)
            {
                activate.Set();
                return;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            try
            {
                new Program().Run(args);
                app.Run();
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                if (args.Contains("--smoke-test"))
                    File.WriteAllText(
                        Path.Combine(Path.GetTempPath(), "ScreenTime-smoke-error.txt"),
                        ex.ToString()
                    );
                else
                    MessageBox.Show("Timetrail could not start:\n" + ex.Message, "Timetrail");
            }
            finally
            {
                activate.Dispose();
                stop.Dispose();
                mutex.ReleaseMutex();
                mutex.Dispose();
            }
        }

        private T Find<T>(string name)
            where T : class
        {
            return window.FindName(name) as T;
        }

        private void Click(string name, RoutedEventHandler handler)
        {
            Find<Button>(name).Click += handler;
        }

        private static Brush Brush(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(Palette(hex));
        }

        private void Run(string[] args)
        {
            smokeMode = args.Contains("--smoke-test");
            if (!smokeMode)
                UserStorage.Verify();
            store = new HistoryStore(
                smokeMode
                    ? Path.Combine(
                        Path.GetTempPath(),
                        "ScreenTime-smoke",
                        Guid.NewGuid().ToString("N")
                    )
                    : UserStorage.DirectoryPath
            );
            state = store.Load();
            if (smokeMode && args.Contains("--light-preview"))
            {
                state.LightTheme = true;
                state.Language = "tr";
            }
            FocusRun.Trim(state, DateTime.Today);
            if (
                state.LastSavedAt != default(DateTime)
                && (DateTime.Now - state.LastSavedAt).TotalSeconds > 30
            )
                state.TrackEvent(
                    "Gap since last completed save",
                    (DateTime.Now - state.LastSavedAt).TotalSeconds
                );
            foreach (var row in state.Activities)
                Logic.CompareCategory(state, row);
            state.TrackEvent("App started", 0);
            string startupWarning = null;
            // Store builds start through their manifest's startup task instead.
            if (!smokeMode && !PackageInfo.IsPackaged)
                try
                {
                    if (args.Contains("--enable-startup"))
                    {
                        state.StartupEnabled = true;
                        state.StartupVersion = 1;
                        StartupManager.Set(true, true);
                    }
                    if (state.StartupVersion < 1)
                    {
                        state.StartupEnabled = StartupManager.Registered();
                        state.StartupVersion = 1;
                    }
                    if (state.StartupEnabled && !StartupManager.Healthy())
                        StartupManager.Set(true, false);
                    if (state.StartupEnabled && StartupManager.DisabledByWindows())
                        startupWarning =
                            "Windows has disabled startup. Enable Timetrail in Task Manager → Startup apps, or save the enabled setting here.";
                }
                catch (Exception ex)
                {
                    startupWarning = "Startup needs repair: " + ex.Message;
                }
            // One-time cleanup of old short page rows; later midnight fragments
            // from qualified visits must never be filtered by their row duration.
            bool migrateVisits =
                state.BrowserVisitFilterVersion < 1 || state.AppVisitFilterVersion < 1;
            VisitRecorder.CleanLegacyHistory(state);
            VisitRecorder.CleanLegacyApps(state);
            using (
                var stream = Assembly
                    .GetExecutingAssembly()
                    .GetManifestResourceStream("Dashboard.xaml")
            )
                window = Dashboard(stream, state);
            AccessibleDashboard();
            window.Closing += (s, e) =>
            {
                if (!exiting)
                {
                    e.Cancel = true;
                    window.Hide();
                }
            };
            window.Deactivated += (s, e) =>
            {
                if (!keepOpen && !smokeMode)
                    window.Hide();
            };
            window.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape)
                {
                    if (Find<Grid>("EditorPanel").Visibility == Visibility.Visible)
                        CloseEditor();
                    else
                        window.Hide();
                    e.Handled = true;
                }
            };
            Click("CloseButton", (s, e) => window.Hide());
            Click("PauseButton", (s, e) => TogglePause());
            Click("CategoriesButton", (s, e) => SetView(0));
            Click("AppsButton", (s, e) => SetView(1));
            Click("PagesButton", (s, e) => SetView(2));
            Click("SettingsButton", (s, e) => Settings());
            Click("InboxButton", (s, e) => Inbox());
            Click("InsightsButton", (s, e) => Insights(selectedDate));
            Click("BackgroundButton", (s, e) => ShowBackground());
            Click("CalendarButton", (s, e) => ShowCalendar(selectedDate));
            Click("CalendarReturnButton", (s, e) =>
                ShowCalendar(calendarReturnMonth ?? selectedDate)
            );
            Click("BackButton", (s, e) => CloseEditor());
            Click("ApplyCategory", (s, e) => ApplyCategory());
            Click("SaveReviewLabel", (s, e) => SaveReviewLabel());
            Click("CancelCategory", (s, e) =>
            {
                Find<ListBox>("ActivityList").SelectedItem = null;
            });
            Find<ComboBox>("CategoryChoice").ItemsSource = Logic.Categories;
            Find<ComboBox>("CategoryChoice").SelectedIndex = 0;
            Find<ComboBox>("RangeBox").SelectionChanged += (s, e) => Refresh();
            Find<DatePicker>("HistoryDate").SelectedDate = selectedDate;
            Find<DatePicker>("HistoryDate").SelectedDateChanged += (s, e) =>
            {
                if (!Find<DatePicker>("HistoryDate").SelectedDate.HasValue)
                    return;
                selectedDate = Find<DatePicker>("HistoryDate").SelectedDate.Value.Date;
                followToday = selectedDate == DateTime.Today;
                Refresh();
            };
            Click("PreviousPeriod", (s, e) => MovePeriod(-1));
            Click("NextPeriod", (s, e) => MovePeriod(1));
            Click("TodayButton", (s, e) =>
            {
                followToday = true;
                selectedDate = DateTime.Today;
                Refresh();
            });
            Find<ListBox>("ActivityList").SelectionChanged += (s, e) =>
            {
                if (refreshing)
                    return;
                var row = Find<ListBox>("ActivityList").SelectedItem as ActivityView;
                if (row != null && viewMode == 1)
                {
                    ShowAppDetails(row.Source.App);
                    return;
                }
                Find<StackPanel>("CategoryEditor").Visibility =
                    row != null && viewMode != 0 ? Visibility.Visible : Visibility.Collapsed;
                if (row != null && viewMode != 0)
                {
                    UpdateReviewStatus(row);
                    Find<ComboBox>("CategoryChoice").SelectedItem =
                        row.RecordCount == 1
                            ? row.Source.ReviewedCategory ?? row.Category
                            : row.Category;
                    Find<TextBlock>("CategoryTarget").Text =
                        "Category for "
                        + (
                            viewMode == 2 && !String.IsNullOrEmpty(row.Source.Domain)
                                ? row.Source.Domain
                                : Friendly(row.Source.App)
                        );
                }
            };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open Timetrail", null, (s, e) => Show());
            menu.Items.Add("Pause / resume tracking", null, (s, e) => TogglePause());
            menu.Items.Add("Settings", null, (s, e) =>
            {
                Show();
                Settings();
            });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit Timetrail", null, (s, e) => Quit());
            tray = new Forms.NotifyIcon
            {
                Text = "Timetrail • Tracking",
                Icon = CreateIcon(),
                ContextMenuStrip = menu,
                Visible = true,
            };
            tray.MouseClick += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    if (window.IsVisible)
                        window.Hide();
                    else
                        Show();
                }
            };
            SystemEvents.SessionSwitch += SessionSwitch;
            SystemEvents.PowerModeChanged += PowerChanged;
            Application.Current.SessionEnding += SessionEnding;
            Application.Current.Exit += ApplicationExit;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => Tick();
            timer.Start();
            if (store.Warning != null)
                Notice(store.Warning);
            if (startupWarning != null)
                Notice(startupWarning);
            Save();
            if (migrateVisits && lastError == null)
                Save();
            Refresh();
            if (PackageInfo.LaunchedByStartupTask)
                state.TrackEvent("Started by Windows sign-in", 0);
            else if (!args.Contains("--background"))
                Show();
            int shotsIndex = Array.IndexOf(args, "--screenshots");
            if (smokeMode && shotsIndex >= 0 && shotsIndex + 1 < args.Length)
            {
                string shotsFolder = Path.GetFullPath(args[shotsIndex + 1]);
                var shots = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                shots.Tick += (s, e) =>
                {
                    shots.Stop();
                    try
                    {
                        RenderScreenshots(shotsFolder);
                    }
                    catch (Exception ex)
                    {
                        Environment.ExitCode = 1;
                        File.WriteAllText(
                            Path.Combine(Path.GetTempPath(), "ScreenTime-smoke-error.txt"),
                            ex.ToString()
                        );
                    }
                    Quit();
                };
                shots.Start();
            }
            else if (args.Contains("--smoke-test"))
            {
                var smoke = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                smoke.Tick += (s, e) =>
                {
                    smoke.Stop();
                    try
                    {
                        state.Activities.Clear();
                        state.Resources.Clear();
                        state.Sessions.Clear();
                        previous = null;
                        paused = true;
                        UpdateStatus();
                        Refresh();
                        window.UpdateLayout();
                        RenderPreview("preview-empty.png");
                        string day = DateTime.Today.ToString("yyyy-MM-dd");
                        state.Activities.Add(
                            new Activity
                            {
                                Day = day,
                                App = "Code",
                                Title = "My personal project",
                                Domain = "",
                                Category = "Work",
                                Seconds = 5400,
                            }
                        );
                        state.Activities.Add(
                            new Activity
                            {
                                Day = day,
                                App = "msedge",
                                Title = "Introduction to design - Course",
                                Domain = "coursera.org",
                                Category = "Education",
                                Seconds = 2700,
                            }
                        );
                        state.Activities.Add(
                            new Activity
                            {
                                Day = day,
                                App = "chrome",
                                Title = "My favourite videos - YouTube",
                                Domain = "youtube.com",
                                Category = "Fun",
                                Seconds = 4800,
                            }
                        );
                        state.Activities.Add(
                            new Activity
                            {
                                Day = day,
                                App = "Discord",
                                Title = "Friends",
                                Domain = "",
                                Category = "Social",
                                Seconds = 1200,
                            }
                        );
                        state.Activities.Add(
                            new Activity
                            {
                                Day = day,
                                App = "chrome",
                                Title = "A JavaScript tutorial",
                                Domain = "learn.example.com",
                                Category = "Education",
                                Seconds = 600,
                            }
                        );
                        Refresh();
                        window.UpdateLayout();
                        RenderPreview("preview-sample.png");
                        var datePicker = Find<DatePicker>("HistoryDate");
                        (
                            (Button)datePicker.Template.FindName("PART_Button", datePicker)
                        ).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        window.Dispatcher.Invoke(
                            DispatcherPriority.ApplicationIdle,
                            new Action(() => { })
                        );
                        var calendarPopup = (System.Windows.Controls.Primitives.Popup)
                            datePicker.Template.FindName("PART_Popup", datePicker);
                        var calendar = (System.Windows.Controls.Calendar)calendarPopup.Child;
                        if (!datePicker.IsDropDownOpen || !calendarPopup.IsOpen)
                            throw new Exception("Date selector did not open.");
                        calendar.UpdateLayout();
                        RenderPreview("preview-calendar.png", calendar);
                        var calendarItem = (System.Windows.Controls.Primitives.CalendarItem)
                            calendar.Template.FindName("PART_CalendarItem", calendar);
                        (
                            (Button)
                                calendarItem.Template.FindName("PART_HeaderButton", calendarItem)
                        ).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        calendar.UpdateLayout();
                        RenderPreview("preview-calendar-months.png", calendar);
                        (
                            (Button)
                                calendarItem.Template.FindName("PART_HeaderButton", calendarItem)
                        ).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        calendar.UpdateLayout();
                        RenderPreview("preview-calendar-years.png", calendar);
                        calendar.DisplayMode = CalendarMode.Month;
                        calendar.SelectedDate = DateTime.Today.AddDays(-1);
                        if (selectedDate != DateTime.Today.AddDays(-1))
                            throw new Exception("Calendar selection did not update history.");
                        datePicker.IsDropDownOpen = false;
                        datePicker.SelectedDate = DateTime.Today;
                        SetView(0);
                        window.UpdateLayout();
                        RenderPreview("preview-categories.png");
                        string chartTotal = Find<TextBlock>("TotalTime").Text;
                        var chartSegment = Find<Canvas>("Donut")
                            .Children.OfType<System.Windows.Shapes.Path>()
                            .Skip(1)
                            .First();
                        chartSegment.RaiseEvent(
                            new System.Windows.Input.MouseEventArgs(
                                System.Windows.Input.Mouse.PrimaryDevice,
                                0
                            )
                            {
                                RoutedEvent = UIElement.MouseEnterEvent,
                            }
                        );
                        if (Find<TextBlock>("TotalTime").Text != chartTotal)
                            throw new Exception(
                                "Hovering a chart segment changed the period total."
                            );
                        SetView(2);
                        window.UpdateLayout();
                        RenderPreview("preview-pages.png");
                        Find<ListBox>("ActivityList").SelectedIndex = 0;
                        window.UpdateLayout();
                        RenderPreview("preview-edit-category.png");
                        Settings();
                        window.UpdateLayout();
                        RenderPreview("preview-settings.png");
                        var settingsPanel = (StackPanel)
                            Find<ContentControl>("EditorContent").Content;
                        settingsPanel
                            .Children.OfType<TextBox>()
                            .First(t => t.Name == "IdleTimeoutInput")
                            .Text = "0";
                        settingsPanel
                            .Children.OfType<TextBox>()
                            .First(t => t.Name == "MinimumLogInput")
                            .Text = "25";
                        settingsPanel
                            .Children.OfType<TextBox>()
                            .First(t => t.Name == "ExcludedAppsInput")
                            .Text = "Example.EXE";
                        settingsPanel
                            .Children.OfType<Button>()
                            .First(b =>
                                (string)b.Content == Local("Save preferences", "Tercihleri kaydet")
                            )
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (
                            state.IdleSeconds != 0
                            || !state.Excluded.Contains("Example")
                            || store.Load().IdleSeconds != 0
                        )
                            throw new Exception(
                                "Settings UI did not save zero timeout and uppercase exclusions."
                            );
                        if (state.MinimumLogSeconds != 25 || store.Load().MinimumLogSeconds != 25)
                            throw new Exception(
                                "Settings UI did not save the custom minimum logging time."
                            );
                        Settings();
                        window.UpdateLayout();
                        settingsPanel = (StackPanel)Find<ContentControl>("EditorContent").Content;
                        settingsPanel
                            .Children.OfType<TextBox>()
                            .First(t => t.Name == "MinimumLogInput")
                            .Text = "50";
                        using (
                            var lockedTemp = new FileStream(
                                store.Path,
                                FileMode.Open,
                                FileAccess.ReadWrite,
                                FileShare.None
                            )
                        )
                        {
                            settingsPanel
                                .Children.OfType<Button>()
                                .First(b =>
                                    (string)b.Content
                                    == Local("Save preferences", "Tercihleri kaydet")
                                )
                                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            if (
                                Find<Grid>("EditorPanel").Visibility != Visibility.Visible
                                || String.IsNullOrEmpty(
                                    settingsPanel
                                        .Children.OfType<TextBlock>()
                                        .First(t => t.Name == "PreferencesSaveStatus")
                                        .Text
                                )
                            )
                                throw new Exception("A failed settings save was hidden.");
                        }
                        if (store.Load().MinimumLogSeconds != 25)
                            throw new Exception("A failed save changed persisted preferences.");
                        settingsPanel
                            .Children.OfType<TextBox>()
                            .First(t => t.Name == "MinimumLogInput")
                            .Text = "25";
                        settingsPanel
                            .Children.OfType<Button>()
                            .First(b =>
                                (string)b.Content == Local("Save preferences", "Tercihleri kaydet")
                            )
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (
                            Find<Grid>("EditorPanel").Visibility != Visibility.Collapsed
                            || store.Load().MinimumLogSeconds != 25
                        )
                            throw new Exception("Preferences could not be saved after retry.");
                        Settings();
                        window.UpdateLayout();
                        settingsPanel = (StackPanel)Find<ContentControl>("EditorContent").Content;
                        if (
                            settingsPanel
                                .Children.OfType<TextBox>()
                                .First(t => t.Name == "MinimumLogInput")
                                .Text != "25"
                            || settingsPanel
                                .Children.OfType<TextBox>()
                                .First(t => t.Name == "IdleTimeoutInput")
                                .Text != "0"
                        )
                            throw new Exception("Reopened settings did not show saved values.");
                        Find<ScrollViewer>("EditorScroll").ScrollToBottom();
                        window.UpdateLayout();
                        CloseEditor();
                        Settings();
                        window.UpdateLayout();
                        if (Find<ScrollViewer>("EditorScroll").VerticalOffset != 0)
                            throw new Exception("Settings reopened below the timing controls.");
                        CloseEditor();
                        foreach (
                            var reason in new[]
                            {
                                ReasonSessionEnding.Logoff,
                                ReasonSessionEnding.Shutdown,
                            }
                        )
                        {
                            state.Activities[0].Seconds += 60;
                            var ending = (SessionEndingCancelEventArgs)
                                Activator.CreateInstance(
                                    typeof(SessionEndingCancelEventArgs),
                                    BindingFlags.Instance
                                        | BindingFlags.Public
                                        | BindingFlags.NonPublic,
                                    null,
                                    new object[] { reason },
                                    null
                                );
                            typeof(Application)
                                .GetMethod(
                                    "OnSessionEnding",
                                    BindingFlags.Instance | BindingFlags.NonPublic
                                )
                                .Invoke(Application.Current, new object[] { ending });
                            var saved = store.Load();
                            if (
                                saved.Activities[0].Seconds != state.Activities[0].Seconds
                                || saved.IdleSeconds != 0
                                || saved.MinimumLogSeconds != 25
                            )
                                throw new Exception(
                                    "Windows "
                                        + reason
                                        + " event did not save current history and preferences."
                                );
                        }
                        state.Activities[0].Seconds -= 120;
                        state.Excluded.Clear();
                        ResourceMonitor.Accumulate(
                            state,
                            new ResourceInterval
                            {
                                App = "chrome",
                                SessionId = "sample-session",
                                End = DateTime.Now,
                                Seconds = 3600,
                                CpuSeconds = 150,
                                CpuCapacitySeconds = 28800,
                                MemoryMb = 1450,
                                PrivateMemoryMb = 920,
                                Gpu = 7,
                                SystemCpu = 24,
                                SystemMemoryMb = 8900,
                                SystemGpu = 19,
                                RamClock = 3200,
                                Background = true,
                            }
                        );
                        ResourceMonitor.Accumulate(
                            state,
                            new ResourceInterval
                            {
                                App = "Discord",
                                End = DateTime.Now,
                                Seconds = 7200,
                                CpuSeconds = 90,
                                CpuCapacitySeconds = 57600,
                                MemoryMb = 340,
                                Background = true,
                            }
                        );
                        SetView(1);
                        Find<ListBox>("ActivityList").SelectedItem = Find<ListBox>("ActivityList")
                            .Items.Cast<ActivityView>()
                            .First(v => v.Source.App == "chrome");
                        if (detailApp != "chrome")
                            throw new Exception("Clicking an app did not open details.");
                        window.UpdateLayout();
                        RenderPreview("preview-app-details.png");
                        var detailPanel = (StackPanel)Find<ContentControl>("EditorContent").Content;
                        var sessionPanel = detailPanel.Children.OfType<Expander>().First();
                        sessionPanel.IsExpanded = true;
                        detailCategory.SelectedItem = "Education";
                        paused = false;
                        latestResources = new ResourceSnapshot { At = DateTime.Now };
                        liveResources.Add(
                            new ResourceInterval
                            {
                                App = "chrome",
                                End = DateTime.Now,
                                Seconds = 5,
                                CpuSeconds = 14,
                                CpuCapacitySeconds = 140,
                                PrivateMemoryMb = 6144,
                                Gpu = 42,
                            }
                        );
                        Refresh();
                        detailPanel = (StackPanel)Find<ContentControl>("EditorContent").Content;
                        sessionPanel = detailPanel.Children.OfType<Expander>().First();
                        if (
                            !sessionPanel.IsExpanded
                            || (string)detailCategory.SelectedItem != "Education"
                        )
                            throw new Exception(
                                "Auto-refresh lost expanded sessions or an unsaved category."
                            );
                        var liveCard = detailPanel.Children.OfType<Border>().First();
                        var livePanel = (StackPanel)liveCard.Child;
                        if (
                            !livePanel
                                .Children.OfType<Grid>()
                                .Any(g =>
                                    g.Children.OfType<TextBlock>()
                                        .Any(t => t.Text == 6.0.ToString("0.00") + " GiB")
                                )
                        )
                            throw new Exception(
                                "Live usage did not refresh independently of historical averages."
                            );
                        window.UpdateLayout();
                        RenderPreview("preview-live-resources.png");
                        ResetResources();
                        paused = true;
                        sessionPanel.BringIntoView();
                        window.UpdateLayout();
                        RenderPreview("preview-session.png");
                        CloseEditor();
                        ShowBackground();
                        window.UpdateLayout();
                        RenderPreview("preview-background.png");
                        var originalSort = backgroundSortBox;
                        originalSort.IsDropDownOpen = true;
                        Refresh();
                        if (backgroundSortBox != originalSort || !originalSort.IsDropDownOpen)
                            throw new Exception("Auto-refresh closed the background sort menu.");
                        originalSort.IsDropDownOpen = false;
                        ShowAppDetails("chrome");
                        CloseEditor();
                        if (!showingBackground || detailApp != null)
                            throw new Exception("Resource detail back navigation failed.");
                        CloseEditor();
                        state.Activities.Add(
                            new Activity
                            {
                                Day = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd"),
                                App = "overwatch",
                                Category = "Fun",
                                Seconds = 10800,
                                Title = "",
                                Domain = "",
                            }
                        );
                        MovePeriod(-1);
                        if (Find<TextBlock>("TotalTime").Text != "3h 0m")
                            throw new Exception("Previous-day history navigation failed.");
                        window.UpdateLayout();
                        RenderPreview("preview-history.png");
                        Find<ComboBox>("RangeBox").SelectedIndex = 2;
                        if (!InRange(DateTime.Today.ToString("yyyy-MM-dd")))
                            throw new Exception("Calendar month selection failed.");
                        Find<ComboBox>("RangeBox").SelectedIndex = 0;
                        followToday = true;
                        Refresh();
                        CalendarSmoke();
                        var recent = Find<Grid>("RecentDays");
                        if (recent.Children.Count != 7)
                            throw new Exception("Recent history must show seven days.");
                        ((Button)recent.Children[5]).RaiseEvent(
                            new RoutedEventArgs(Button.ClickEvent)
                        );
                        if (
                            selectedDate != DateTime.Today.AddDays(-1)
                            || Find<ComboBox>("RangeBox").SelectedIndex != 0
                        )
                            throw new Exception("Recent history did not open the clicked day.");
                        followToday = true;
                        Refresh();
                        ReviewSmoke();
                        ManualTrainingSmoke();
                        ReviewNavigationSmoke();
                        Autosave();
                        double trackedBeforeSave = state.Activities[0].Seconds;
                        state.Activities[0].Seconds += 1;
                        if (
                            !TrySave()
                            || store.Load().Activities[0].Seconds != trackedBeforeSave + 1
                        )
                            throw new Exception(
                                "Explicit save after autosave lost newly tracked time."
                            );
                        state.Activities.RemoveRange(1, state.Activities.Count - 1);
                        SetView(0);
                        window.UpdateLayout();
                        RenderPreview("preview-single.png");
                        window.Hide();
                        Show();
                        if (window.ShowInTaskbar || !window.Topmost || !window.IsVisible)
                            throw new Exception("Tray popup visibility contract failed.");
                        Find<Button>("PauseButton")
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (paused)
                            throw new Exception("Resume control failed.");
                        Find<Button>("PauseButton")
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (!paused)
                            throw new Exception("Pause control failed.");
                        SetView(2);
                        Find<ListBox>("ActivityList").SelectedIndex = 0;
                        Find<ComboBox>("CategoryChoice").SelectedItem = "Education";
                        Find<Button>("SaveReviewLabel")
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (
                            store.Load().Activities[0].ReviewedCategory != "Education"
                            || state.Activities[0].Category != "Education"
                        )
                            throw new Exception(
                                "Single activity correction did not update and persist."
                            );
                        Find<ListBox>("ActivityList").SelectedIndex = 0;
                        Find<ComboBox>("CategoryChoice").SelectedItem = "Education";
                        Find<Button>("ApplyCategory")
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (state.Activities[0].Category != "Education")
                            throw new Exception("Inline category editing failed.");
                        state.Activities.Add(
                            new Activity
                            {
                                App = "demo",
                                Day = day,
                                Category = "Work",
                                ModelCategory = "Fun",
                                ModelConfidence = .31,
                                Seconds = 1500,
                            }
                        );
                        FocusRun.Record(state, "demo", DateTime.Today.AddHours(11), 1500);
                        Insights(selectedDate);
                        RenderPreview("preview-insights.png");
                        Inbox(true);
                        RenderPreview("preview-inbox.png");
                        ModelDashboard();
                        var scorePanel = (StackPanel)Find<ContentControl>("EditorContent").Content;
                        var checkAccuracy = scorePanel.Children.OfType<Button>().First();
                        var savedModel = state.Model;
                        long trained = state.TrainedRevision;
                        checkAccuracy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var scoreDeadline = DateTime.UtcNow.AddSeconds(15);
                        while (accuracyCheck != null && DateTime.UtcNow < scoreDeadline)
                            window.Dispatcher.Invoke(
                                DispatcherPriority.ApplicationIdle,
                                new Action(() => { })
                            );
                        if (
                            accuracyCheck != null
                            || !checkAccuracy.IsEnabled
                            || state.Model != savedModel
                            || state.TrainedRevision != trained
                            || !scorePanel
                                .Children.OfType<StackPanel>()
                                .Any(p => p.Children.OfType<Border>().Any())
                        )
                            throw new Exception(
                                "On-demand model check failed or changed the saved model."
                            );
                        RenderPreview("preview-accuracy.png");
                        DeletionPage();
                        var deletion = (StackPanel)Find<ContentControl>("EditorContent").Content;
                        var options = deletion.Children.OfType<CheckBox>().ToList();
                        if (options.Count != 6 || options.Any(c => c.IsChecked == true))
                            throw new Exception("Deletion must start with six unselected groups.");
                        deletion
                            .Children.OfType<Button>()
                            .First()
                            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        if (options.Any(c => c.IsChecked != true))
                            throw new Exception("Select all missed a deletion group.");
                        RenderPreview("preview-deletion.png");
                        CloseEditor();
                        smokeMode = false;
                        var focusTest = new Window
                        {
                            Width = 1,
                            Height = 1,
                            Left = window.Left,
                            Top = window.Top,
                            ShowInTaskbar = false,
                            WindowStyle = WindowStyle.None,
                        };
                        focusTest.Show();
                        focusTest.Activate();
                        window.Dispatcher.Invoke(
                            DispatcherPriority.ApplicationIdle,
                            new Action(() => { })
                        );
                        if (window.IsVisible)
                            throw new Exception("Click-away dismissal failed.");
                        focusTest.Close();
                        smokeMode = true;
                    }
                    catch (Exception ex)
                    {
                        Environment.ExitCode = 1;
                        File.WriteAllText(
                            Path.Combine(Path.GetTempPath(), "ScreenTime-smoke-error.txt"),
                            ex.ToString()
                        );
                    }
                    Quit();
                };
                smoke.Start();
            }
        }

        private void RenderPreview(string filename, FrameworkElement target = null)
        {
            var visual = target ?? (FrameworkElement)window.Content;
            visual.InvalidateVisual();
            visual.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.Render, new Action(() => { }));
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)visual.ActualWidth,
                (int)visual.ActualHeight,
                96,
                96,
                PixelFormats.Pbgra32
            );
            bitmap.Render(visual);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using (
                var file = File.Create(
                    Path.Combine(
                        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                        filename
                    )
                )
            )
                encoder.Save(file);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        private System.Drawing.Icon CreateIcon()
        {
            using (var bitmap = new System.Drawing.Bitmap(32, 32))
            {
                using (var g = System.Drawing.Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(System.Drawing.Color.Transparent);
                    using (
                        var fill = new System.Drawing.SolidBrush(
                            System.Drawing.Color.FromArgb(168, 234, 203)
                        )
                    )
                        g.FillEllipse(fill, 2, 2, 28, 28);
                    using (
                        var pen = new System.Drawing.Pen(
                            System.Drawing.Color.FromArgb(21, 44, 50),
                            2.5f
                        )
                    )
                    {
                        g.DrawLine(pen, 16, 8, 16, 17);
                        g.DrawLine(pen, 16, 17, 22, 20);
                    }
                }
                var handle = bitmap.GetHicon();
                var icon = (System.Drawing.Icon)System.Drawing.Icon.FromHandle(handle).Clone();
                DestroyIcon(handle);
                return icon;
            }
        }

        private void Show()
        {
            // Use the tray/cursor monitor's working area, which excludes its taskbar.
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            var source = PresentationSource.FromVisual(window);
            var transform =
                source != null && source.CompositionTarget != null
                    ? source.CompositionTarget.TransformFromDevice
                    : Matrix.Identity;
            var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            Point origin = transform.Transform(new Point(area.Left, area.Top));
            Point corner = transform.Transform(new Point(area.Right, area.Bottom));
            window.Width = Math.Min(414, corner.X - origin.X - 20);
            window.Height = Math.Min(756, corner.Y - origin.Y - 20);
            window.Left = Math.Max(origin.X + 10, corner.X - window.Width - 12);
            window.Top = Math.Max(origin.Y + 10, corner.Y - window.Height - 12);
            window.Show();
            window.WindowState = WindowState.Normal;
            window.Activate();
            Refresh();
            if (!state.Welcomed && !smokeMode)
            {
                state.Welcomed = true;
                Welcome();
            }
        }

        private void SetView(int mode)
        {
            viewMode = mode;
            Find<ListBox>("ActivityList").SelectedItem = null;
            Find<StackPanel>("CategoryEditor").Visibility = Visibility.Collapsed;
            Refresh();
        }

        private void Notice(string message)
        {
            Find<TextBlock>("Notice").Text = message;
            Find<TextBlock>("Notice").Visibility = Visibility.Visible;
        }

        private void TogglePause()
        {
            paused = !paused;
            state.TrackEvent(paused ? "Paused by user" : "Resumed by user", 0);
            previous = null;
            visits.Reset();
            ResetResources();
            elapsed.Restart();
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            string status =
                lastError != null ? Local("Save failed", "Kayıt başarısız")
                : paused ? Local("Paused", "Duraklatıldı")
                : locked ? Local("Away", "Uzakta")
                : previous != null && previous.PrivacyBlocked
                    ? Local("Browser skipped", "Tarayıcı atlandı")
                : previous == null || previous.Idle ? Local("Ready", "Hazır")
                : Local("Tracking", "Kaydediliyor");
            Find<TextBlock>("TrackingStatus").Text = "● " + status;
            Find<Button>("PauseButton").Content = paused
                ? Local("Resume", "Sürdür")
                : Local("Pause", "Duraklat");
            tray.Text = "Timetrail • " + status;
        }

        private void Tick()
        {
            if (stop.WaitOne(0))
            {
                Quit();
                return;
            }
            if (activate.WaitOne(0))
                Show();
            double seconds = elapsed.Elapsed.TotalSeconds;
            elapsed.Restart();
            if (seconds > 10)
                state.TrackEvent("Tracking timer delayed; interval skipped", seconds);
            var current = paused || locked ? new Snapshot { Idle = true } : tracker.Sample(state);
            string reason = paused
                ? "Paused by user"
                : availability.Reason
                    ?? (
                        current.PrivacyBlocked ? "Browser privacy could not permit recording"
                        : current.Idle ? "Idle or no measurable foreground window"
                        : "Recording"
                    );
            if (reason != observationReason)
            {
                state.TrackEvent(reason, 0);
                observationReason = reason;
            }
            if (
                previous != null
                && !previous.Idle
                && !current.Idle
                && !previous.PrivacyBlocked
                && !current.PrivacyBlocked
                && !paused
                && !locked
            )
                visits.Add(state, DateTime.Now, seconds, previous);
            else
                visits.Reset();
            previous = current;
            PollResources();
            UpdateStatus();
            if (saveClock.Elapsed >= TimeSpan.FromSeconds(15))
                Autosave();
            if (window.IsVisible && ++refreshTick % 5 == 0)
                Refresh();
        }

        private void Save()
        {
            TrySave();
        }

        private bool TrySave()
        {
            FinishAutosave();
            var duration = Stopwatch.StartNew();
            try
            {
                string previousBackupError = store.CheckpointWarning;
                store.Save(state);
                if (duration.Elapsed.TotalSeconds > 2)
                    state.TrackEvent(
                        "Explicit save blocked interface",
                        duration.Elapsed.TotalSeconds
                    );
                saveClock.Restart();
                var notice = Find<TextBlock>("Notice");
                const string backupMessage = "Activity saved. Daily backup could not be created: ";
                if (store.CheckpointWarning != null)
                    Notice(backupMessage + store.CheckpointWarning);
                else if (
                    (
                        lastError != null
                        && notice.Text == "Activity could not be saved: " + lastError
                    )
                    || (
                        previousBackupError != null
                        && notice.Text == backupMessage + previousBackupError
                    )
                )
                    notice.Visibility = Visibility.Collapsed;
                lastError = null;
                return true;
            }
            catch (Exception ex)
            {
                if (lastError != ex.Message)
                    Notice("Activity could not be saved: " + ex.Message);
                lastError = ex.Message;
                saveClock.Restart();
                return false;
            }
        }

        private Task<Exception> autosave;
        private double autosaveSeconds;
        private string observationReason;

        private void Autosave()
        {
            if (autosave != null)
                return;
            FocusRun.Trim(state, DateTime.Today);
            var snapshot = store.Snapshot(state);
            // Reserve this revision before recording resumes on the dispatcher.
            state.StorageRevision++;
            saveClock.Restart();
            autosave = Task.Run(() =>
            {
                var duration = Stopwatch.StartNew();
                try
                {
                    store.Save(snapshot);
                    return (Exception)null;
                }
                catch (Exception error)
                {
                    return error;
                }
                finally
                {
                    autosaveSeconds = duration.Elapsed.TotalSeconds;
                }
            });
            var pending = autosave;
            pending.ContinueWith(task =>
                window.Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        if (autosave == pending)
                            FinishAutosave();
                    })
                )
            );
        }

        private void FinishAutosave()
        {
            if (autosave == null)
                return;
            var error = autosave.GetAwaiter().GetResult();
            autosave = null;
            if (autosaveSeconds > 10)
                state.TrackEvent("Background save took longer than 10 seconds", autosaveSeconds);
            if (error != null)
            {
                lastError = error.Message;
                Notice("Activity could not be saved: " + error.Message);
            }
            else
            {
                var notice = Find<TextBlock>("Notice");
                if (lastError != null && notice.Text == "Activity could not be saved: " + lastError)
                    notice.Visibility = Visibility.Collapsed;
                lastError = null;
                if (store.CheckpointWarning != null)
                    Notice(
                        "Activity saved. Daily backup could not be created: "
                            + store.CheckpointWarning
                    );
            }
        }

        private void ResetResources()
        {
            resourceGeneration++;
            resources.Reset();
            latestResources = null;
            liveResources.Clear();
            nextResourceSample = DateTime.MinValue;
        }

        private void PollResources()
        {
            if (resourceTask != null && resourceTask.IsCompleted)
            {
                if (
                    resourceTask.Status == TaskStatus.RanToCompletion
                    && taskGeneration == resourceGeneration
                    && !paused
                    && !locked
                )
                {
                    var sample = resourceTask.Result;
                    if (
                        latestResources != null
                        && sample.MonotonicSeconds - latestResources.MonotonicSeconds > 15
                    )
                        state.TrackEvent(
                            "Resource sampling delayed; interval skipped",
                            sample.MonotonicSeconds - latestResources.MonotonicSeconds
                        );
                    liveResources =
                        latestResources == null
                            ? new List<ResourceInterval>()
                            : ResourceMonitor.Compare(latestResources, sample);
                    latestResources = sample;
                    resources.Accept(state, latestResources);
                    if (previous != null && !previous.Idle && !previous.PrivacyBlocked)
                        Logic.RefreshResourceContext(state, previous.App, DateTime.Today);
                }
                resourceTask = null;
            }
            if (
                !smokeMode
                && !paused
                && !locked
                && resourceTask == null
                && DateTime.UtcNow >= nextResourceSample
            )
            {
                taskGeneration = resourceGeneration;
                nextResourceSample = DateTime.UtcNow.AddSeconds(5);
                bool browserResources = state.CollectBrowserResources;
                var excluded = state.Excluded.ToArray();
                resourceTask = Task.Run(() => ResourceMonitor.Capture(browserResources, excluded));
            }
        }

        private void SessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            window.Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (availability.Apply(e.Reason))
                    {
                        state.TrackEvent("Windows session event · " + e.Reason, 0);
                        ResetObservation();
                    }
                })
            );
        }

        private void PowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            window.Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (availability.Apply(e.Mode))
                    {
                        state.TrackEvent("Windows power event · " + e.Mode, 0);
                        ResetObservation();
                    }
                })
            );
        }

        private void ResetObservation()
        {
            previous = null;
            tracker.Reset();
            visits.Reset();
            ResetResources();
            elapsed.Restart();
            Save();
            UpdateStatus();
        }

        // WPF raises these on the UI thread, before its dispatcher shuts down.
        private void SessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            state.TrackEvent("Windows ending session · " + e.ReasonSessionEnding, 0);
            Save();
        }

        private void ApplicationExit(object sender, ExitEventArgs e)
        {
            Save();
        }

        private void Quit()
        {
            exiting = true;
            state.TrackEvent("App quit", 0);
            timer.Stop();
            Save();
            SystemEvents.SessionSwitch -= SessionSwitch;
            SystemEvents.PowerModeChanged -= PowerChanged;
            tray.Visible = false;
            var icon = tray.Icon;
            tray.Dispose();
            icon.Dispose();
            window.Close();
            Application.Current.Shutdown();
        }

        private void ExportReviewedLogs(bool reviewedOnly = true)
        {
            try
            {
                var destination = ReviewExport.Write(
                    Path.GetDirectoryName(store.Path),
                    state.Activities,
                    reviewedOnly
                );
                if (!reviewedOnly)
                    Prompt("Saved to " + destination, "Activity export", MessageBoxButton.OK);
            }
            catch (Exception ex)
            {
                Notice("CSV export failed. " + ex.Message);
            }
        }

        private void SaveReviewLabel()
        {
            var row = Find<ListBox>("ActivityList").SelectedItem as ActivityView;
            var label = Find<ComboBox>("CategoryChoice").SelectedItem as string;
            if (
                viewMode != 2
                || row == null
                || row.RecordCount != 1
                || !Logic.Categories.Contains(label)
            )
                return;
            ReviewActivity(row.Source, label);
            UpdateReviewStatus(row);
        }

        private void UpdateReviewStatus(ActivityView row)
        {
            Find<Button>("SaveReviewLabel").IsEnabled = row.RecordCount == 1;
            Find<TextBlock>("ReviewStatus").Text =
                row.RecordCount != 1
                    ? "This row combines multiple records. Choose a single entry in Day view."
                : row.Source.NeedsCategoryReview
                    ? "Review suggested · Saved as "
                        + row.Source.Category
                        + " · Model suggests "
                        + row.Source.ModelCategory
                : row.Source.ReviewedCategory == null ? "Unreviewed"
                : "Reviewed as " + row.Source.ReviewedCategory;
        }

        private void ApplyCategory()
        {
            var row = Find<ListBox>("ActivityList").SelectedItem as ActivityView;
            if (row == null)
            {
                Notice("Select an activity row first, then choose its category.");
                return;
            }
            string category = (string)Find<ComboBox>("CategoryChoice").SelectedItem;
            string domain = viewMode == 2 ? row.Source.Domain : "";
            string key = Logic.RuleKey(row.Source.App, domain);
            state.Rules[key] = category;
            foreach (
                var activity in state.Activities.Where(a =>
                    domain == ""
                        ? String.Equals(a.App, row.Source.App, StringComparison.OrdinalIgnoreCase)
                        : String.Equals(a.Domain, domain, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                activity.Category = activity.ReviewedCategory
                    ?? Logic.Classify(state, activity.App, activity.Title, activity.Domain);
                Logic.CompareCategory(state, activity);
            }
            Find<ListBox>("ActivityList").SelectedItem = null;
            Save();
            Refresh();
        }

        private TextBlock Label(string text)
        {
            return new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 12, 0, 7),
                Foreground = Brush("#BBBBBB"),
                FontSize = 11,
            };
        }

        private CheckBox Check(string text, bool selected)
        {
            return new CheckBox
            {
                Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                IsChecked = selected,
                Margin = new Thickness(0, 13, 8, 5),
            };
        }

        private void Settings()
        {
            showingBackground = false;
            detailApp = null;
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            panel.Children.Add(
                new TextBlock
                {
                    Text = Local("Settings", "Ayarlar"),
                    FontSize = 22,
                    FontWeight = FontWeights.SemiBold,
                }
            );
            panel.Children.Add(
                Label(
                    "Timetrail "
                        + Assembly.GetExecutingAssembly().GetName().Version.ToString(3)
                        + " · Changes apply when you save."
                )
            );
            var lightMode = Check(Local("Light theme", "Açık tema"), state.LightTheme);
            panel.Children.Add(lightMode);
            panel.Children.Add(
                Label(
                    Local(
                        "Dashboard language · Appearance changes after restart",
                        "Panel dili · Yeniden başlatınca uygulanır"
                    )
                )
            );
            var language = new ComboBox
            {
                ItemsSource = new[] { "English", "Türkçe" },
                SelectedIndex = state.Language == "tr" ? 1 : 0,
            };
            panel.Children.Add(language);
            panel.Children.Add(
                Label(
                    Local(
                        "Inactivity timeout in seconds · 0 = always count",
                        "Hareketsizlik süresi · 0 = her zaman say"
                    )
                )
            );
            var idle = new TextBox
            {
                Name = "IdleTimeoutInput",
                Text = state.IdleSeconds.ToString(),
            };
            panel.Children.Add(idle);
            panel.Children.Add(
                Label(
                    "Use 0 to keep counting without mouse or keyboard input. Manual pause, Windows lock and sleep still stop tracking."
                )
            );
            panel.Children.Add(
                Label(
                    Local(
                        "Minimum time before logging · seconds",
                        "Kayıt için en kısa süre · saniye"
                    )
                )
            );
            var minimum = new TextBox
            {
                Name = "MinimumLogInput",
                Text = state.MinimumLogSeconds.ToString(),
            };
            panel.Children.Add(minimum);
            panel.Children.Add(
                Label(
                    "Choose 0–3600 seconds. The default is 10. Use 0 for no minimum. Apps, pages and resource sessions count from the start once they qualify. Switching tabs keeps the browser timer running. Short pages contribute only to the browser total."
                )
            );
            var save = new Button
            {
                Content = Local("Save preferences", "Tercihleri kaydet"),
                Background = Brush("#4CC2FF"),
                Foreground = Brush("#10242E"),
                Margin = new Thickness(0, 12, 0, 8),
            };
            panel.Children.Add(save);
            var saveStatus = new TextBlock
            {
                Name = "PreferencesSaveStatus",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("#F0C786"),
                FontSize = 11,
            };
            panel.Children.Add(saveStatus);
            panel.Children.Add(
                Label(
                    "History is encrypted for your Windows account. Set a retention period below or keep all recorded days."
                )
            );
            var titles = Check(
                Local(
                    "Record browser page titles and website names",
                    "Sayfa başlıklarını ve site adlarını kaydet"
                ),
                state.CaptureTitles
            );
            panel.Children.Add(titles);
            var privateWindows = Check(
                Local(
                    "Record incognito / private browser windows",
                    "Gizli tarayıcı pencerelerini kaydet"
                ),
                state.IncludePrivateWindows
            );
            panel.Children.Add(privateWindows);
            panel.Children.Add(
                Label(
                    "Both are off by default. Unverified windows are skipped with private recording off. Firefox and LibreWolf need the optional pinned window status add-on. Titles may contain personal information. Full URLs are never saved."
                )
            );
            var browserResources = Check(
                "Collect browser CPU, RAM and GPU (includes private processes)",
                state.CollectBrowserResources
            );
            panel.Children.Add(browserResources);
            panel.Children.Add(
                Label(
                    "Browser resource totals cannot separate private and normal windows. This separate option is off by default."
                )
            );
            var startup = Check(
                Local(
                    "Start in the tray when I sign in to Windows",
                    "Windows açılınca sistem tepsisinde başlat"
                ),
                state.StartupEnabled
            );
            if (PackageInfo.IsPackaged)
            {
                panel.Children.Add(
                    Label(
                        Local(
                            "Windows controls whether the Microsoft Store version starts in the tray when you sign in. Turn Timetrail on or off in Settings → Apps → Startup.",
                            "Microsoft Store sürümünün oturum açılınca sistem tepsisinde başlayıp başlamayacağını Windows yönetir. Timetrail'i Ayarlar → Uygulamalar → Başlangıç bölümünden açıp kapatın."
                        )
                    )
                );
                ActionButton(
                    panel,
                    Local("Open Windows startup settings", "Windows başlangıç ayarlarını aç"),
                    StartupManager.OpenPackagedSettings
                );
            }
            else
                panel.Children.Add(startup);
            var autoExport = Check(
                Local(
                    "Automatically export reviewed logs",
                    "İncelenen kayıtları otomatik dışa aktar"
                ),
                state.AutoExportReviewedLogs
            );

            panel.Children.Add(autoExport);
            panel.Children.Add(
                Label(
                    "Automatic export writes confirmed rows to exports\\reviewed-activities.csv in plain text. Older exports may contain unreviewed activity. Remove them under Delete recorded history."
                )
            );
            if (!PackageInfo.IsPackaged)
                panel.Children.Add(
                    Label("Startup uses a stable installed copy in your Windows user folder.")
                );
            panel.Children.Add(
                Label(
                    "Excluded app process names, separated by commas (for example: chrome, msedge)"
                )
            );
            var exclusions = new TextBox
            {
                Name = "ExcludedAppsInput",
                Text = String.Join(", ", state.Excluded),
            };
            panel.Children.Add(exclusions);
            panel.Children.Add(Label("Data file: " + store.Path));
            panel.Children.Add(
                Label(
                    "Keep activity for this many calendar days · 0 keeps all. Reviews and recovery copies are separate."
                )
            );
            var retention = new TextBox { Text = state.RetentionDays.ToString() };
            panel.Children.Add(retention);
            ActionButton(
                panel,
                Local("Encrypted backups & recovery", "Şifreli yedekler ve kurtarma"),
                RecoveryPage
            );
            ActionButton(
                panel,
                Local("Model performance & versions", "Model performansı ve sürümleri"),
                ModelDashboard
            );
            var export = new Button
            {
                Content = Local("Export all activity logs", "Tüm etkinlikleri dışa aktar"),
                Margin = new Thickness(0, 10, 0, 8),
            };

            panel.Children.Add(export);
            var diagnostics = new Button
            {
                Content = Local("Tracking diagnostics", "Kayıt tanılama"),
                Margin = new Thickness(0, 8, 0, 8),
            };
            diagnostics.Click += (s, e) => ShowTrackingDiagnostics();
            panel.Children.Add(diagnostics);
            var import = new Button
            {
                Content = Local(
                    "Import reviewed categories from CSV",
                    "İncelenen kategorileri CSV’den al"
                ),
            };
            import.Click += (s, e) => ImportReviews();
            panel.Children.Add(import);
            AddTrainingControls(panel);
            panel.Children.Add(
                Label(
                    "Categories are assigned automatically using your saved model. "
                        + "Train here to learn from your latest confirmed and corrected activities."
                )
            );

            export.Click += (s, e) =>
            {
                if (
                    Prompt(
                        "Write all recorded activities, including unreviewed titles and domains, to exports\\all-activities.csv in plain text? This replaces the previous full export.",
                        "Export all activity",
                        MessageBoxButton.YesNo
                    ) == MessageBoxResult.Yes
                )
                    ExportReviewedLogs(false);
            };
            var saveBottom = new Button
            {
                Content = Local("Save preferences", "Tercihleri kaydet"),
                Background = Brush("#4CC2FF"),
                Foreground = Brush("#10242E"),
                Margin = new Thickness(0, 17, 0, 8),
            };
            panel.Children.Add(saveBottom);
            saveBottom.Click += (s, e) => save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var clear = new Button
            {
                Content = Local("Delete recorded history", "Kayıt geçmişini sil"),
                Foreground = Brush("#F1A0A0"),
                Margin = new Thickness(0, 3, 0, 0),
            };
            panel.Children.Add(clear);
            save.Click += (s, e) =>
            {
                int seconds,
                    minimumSeconds;
                int days;
                if (!Int32.TryParse(retention.Text, out days) || days < 0 || days > 3650)
                {
                    Prompt("Choose 0–3650 days.", "Retention", MessageBoxButton.OK);
                    return;
                }
                if (
                    !Int32.TryParse(minimum.Text, out minimumSeconds)
                    || minimumSeconds < 0
                    || minimumSeconds > 3600
                )
                {
                    Prompt(
                        "Choose a minimum logging time from 0 to 3600 seconds. Use 0 for no minimum.",
                        "Settings",
                        MessageBoxButton.OK
                    );
                    return;
                }
                if (
                    !Int32.TryParse(idle.Text, out seconds)
                    || (seconds != 0 && seconds < 30)
                    || seconds > 3600
                )
                {
                    Prompt(
                        "Use 0 to always count, or 30–3600 seconds for an inactivity timeout.",
                        "Settings",
                        MessageBoxButton.OK
                    );
                    return;
                }
                if (
                    days > 0
                    && (state.RetentionDays == 0 || days < state.RetentionDays)
                    && Prompt(
                        "Remove activity older than "
                            + days
                            + " calendar days from active history? Reviews and backup files are retained.",
                        "Retention",
                        MessageBoxButton.YesNo
                    ) != MessageBoxResult.Yes
                )
                    return;
                try
                {
                    if (!smokeMode && !PackageInfo.IsPackaged)
                        StartupManager.Set(startup.IsChecked == true, true);
                }
                catch (Exception ex)
                {
                    Prompt(
                        "Could not update Windows startup: " + ex.Message,
                        "Settings",
                        MessageBoxButton.OK
                    );
                    return;
                }
                bool allowedTitles = state.CaptureTitles,
                    allowedPrivate = state.IncludePrivateWindows,
                    allowedMetrics = state.CollectBrowserResources,
                    allowedExport = state.AutoExportReviewedLogs;
                var previousExclusions = state.Excluded;
                state.StartupEnabled = startup.IsChecked == true;
                state.RetentionDays = days;
                state.Language = language.SelectedIndex == 1 ? "tr" : "en";
                state.LightTheme = lightMode.IsChecked == true;
                state.AutoExportReviewedLogs = autoExport.IsChecked == true;
                state.StartupVersion = 1;
                state.IdleSeconds = seconds;
                state.MinimumLogSeconds = minimumSeconds;
                state.CaptureTitles = titles.IsChecked == true;
                state.IncludePrivateWindows = privateWindows.IsChecked == true;
                state.CollectBrowserResources = browserResources.IsChecked == true;
                state.PrivacyVersion = 1;
                state.Excluded = Logic.ParseExclusions(exclusions.Text);
                previous = null;
                tracker.Reset();
                visits.Reset();
                ResetResources();
                if (!TrySave())
                {
                    // A failed save must never turn on collection or lift a previous exclusion.
                    state.CaptureTitles &= allowedTitles;
                    state.IncludePrivateWindows &= allowedPrivate;
                    state.CollectBrowserResources &= allowedMetrics;
                    state.AutoExportReviewedLogs &= allowedExport;
                    state.Excluded = state
                        .Excluded.Union(previousExclusions, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    saveStatus.Text = "Preferences could not be saved. Please retry. " + lastError;
                    saveStatus.BringIntoView();
                    return;
                }
                CloseEditor();
                Notice(
                    Local(
                        "Preferences saved · inactivity: ",
                        "Tercihler kaydedildi · hareketsizlik: "
                    )
                        + (seconds == 0 ? Local("always count", "daima say") : seconds + "s")
                        + Local(" · minimum: ", " · en az: ")
                        + minimumSeconds
                        + "s."
                );
            };
            clear.Click += (s, e) => DeletionPage();
            OpenEditor(panel, "settings", Settings);
        }
    }
}

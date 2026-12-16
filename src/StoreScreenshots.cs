using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ScreenTime
{
    public partial class Program
    {
        // Renders README and Store images from fictional sample data in the smoke-test store.
        // It never reads or writes real history.
        private void RenderScreenshots(string folder)
        {
            Directory.CreateDirectory(folder);
            var random = new Random(42);
            var today = DateTime.Today;
            state.Activities.Clear();
            state.Resources.Clear();
            state.Sessions.Clear();
            state.Timeline.Clear();
            var plan = new[]
            {
                new { App = "code", Title = "Timetrail", Domain = "", Category = "Work", Minutes = 140 },
                new { App = "winword", Title = "Project report", Domain = "", Category = "Work", Minutes = 45 },
                new { App = "msedge", Title = "Learn C# - Microsoft Learn", Domain = "learn.microsoft.com", Category = "Education", Minutes = 55 },
                new { App = "chrome", Title = "Design course", Domain = "learn.example.com", Category = "Education", Minutes = 35 },
                new { App = "chrome", Title = "Music videos", Domain = "video.example.com", Category = "Fun", Minutes = 70 },
                new { App = "Spotify", Title = "", Domain = "", Category = "Fun", Minutes = 25 },
                new { App = "Discord", Title = "", Domain = "", Category = "Social", Minutes = 30 },
                new { App = "explorer", Title = "", Domain = "", Category = "Other", Minutes = 15 },
            };
            for (var day = today.AddDays(-75); day <= today; day = day.AddDays(1))
            {
                bool weekend = day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday;
                if (day < CalendarPeriod.Start(today, 1) && random.NextDouble() < 0.08)
                    continue;
                string key = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                foreach (var item in plan)
                {
                    double factor = 0.55 + random.NextDouble() * 0.8;
                    if (weekend)
                        factor *= item.Category == "Work" ? 0.25 : 1.4;
                    if (day == today)
                        factor *= 0.8;
                    state.Activities.Add(
                        new Activity
                        {
                            Day = key,
                            App = item.App,
                            Title = item.Title,
                            Domain = item.Domain,
                            Category = item.Category,
                            Seconds = Math.Round(item.Minutes * factor) * 60,
                        }
                    );
                }
            }
            var weekStart = CalendarPeriod.Start(today, 1);
            for (var day = weekStart; day <= today; day = day.AddDays(1))
            {
                double shift = random.NextDouble() * 2 - 1;
                FocusRun.Record(state, "code", day.AddHours(10.5 + shift), 4800);
                FocusRun.Record(state, "msedge", day.AddHours(11.4 + shift), 1500);
                FocusRun.Record(state, "code", day.AddHours(15.5 - shift), 3600 + random.Next(1800));
                FocusRun.Record(state, "chrome", day.AddHours(20.5 + shift), 2400);
                FocusRun.Record(state, "Discord", day.AddHours(22), 1300);
            }
            for (int i = 0; i < 3; i++)
                ResourceMonitor.Accumulate(
                    state,
                    new ResourceInterval
                    {
                        App = "chrome",
                        SessionId = "sample-" + i,
                        End = today.AddHours(12 + i * 3),
                        Seconds = 3600 + i * 900,
                        CpuSeconds = 180 + i * 40,
                        CpuCapacitySeconds = 28800 + i * 7200,
                        MemoryMb = 1450,
                        PrivateMemoryMb = 880 + i * 60,
                        Gpu = 6 + i,
                        SystemCpu = 22,
                        SystemMemoryMb = 9200,
                        SystemGpu = 18,
                        RamClock = 3200,
                        Background = i == 2,
                    }
                );
            ResourceMonitor.Accumulate(
                state,
                new ResourceInterval
                {
                    App = "Discord",
                    SessionId = "sample-discord",
                    End = today.AddHours(18),
                    Seconds = 7200,
                    CpuSeconds = 90,
                    CpuCapacitySeconds = 57600,
                    MemoryMb = 340,
                    PrivateMemoryMb = 310,
                    Background = true,
                }
            );
            paused = false;
            previous = null;
            selectedDate = today;
            followToday = true;
            UpdateStatus();
            Find<ComboBox>("RangeBox").SelectedIndex = 0;
            SetView(1);
            Refresh();
            RenderScaled(folder, "dashboard-apps.png");
            SetView(0);
            Refresh();
            RenderScaled(folder, "dashboard-categories.png");
            ShowCalendar(new DateTime(today.Year, today.Month, 1));
            RenderScaled(folder, "calendar.png");
            CloseEditor();
            Insights(today);
            RenderScaled(folder, "insights.png");
            CloseEditor();
            ShowAppDetails("chrome");
            RenderScaled(folder, "app-details.png");
            CloseEditor();
            ShowBackground();
            RenderScaled(folder, "background-apps.png");
            CloseEditor();
            Settings();
            RenderScaled(folder, "settings.png");
            CloseEditor();
        }

        private void RenderScaled(string folder, string filename)
        {
            var visual = (FrameworkElement)window.Content;
            visual.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            const double scale = 2;
            var bitmap = new RenderTargetBitmap(
                (int)(visual.ActualWidth * scale),
                (int)(visual.ActualHeight * scale),
                96 * scale,
                96 * scale,
                PixelFormats.Pbgra32
            );
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(folder, filename)))
                encoder.Save(file);
        }
    }
}

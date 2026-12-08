using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ScreenTime
{
    public partial class Program
    {
        private Button ActionButton(StackPanel panel, string title, Action action)
        {
            var button = new Button { Content = title, Margin = new Thickness(0, 6, 0, 2) };
            button.Click += (s, e) => action();
            panel.Children.Add(button);
            return button;
        }

        private StackPanel Page(string title)
        {
            detailApp = null;
            showingBackground = false;
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            panel.Children.Add(Heading(title));
            return panel;
        }

        private void Inbox(bool all = false, int offset = 0)
        {
            var panel = Page(Local("Review inbox", "İnceleme kutusu"));
            var queue = state
                .Activities.Where(a =>
                    !a.FromForegroundSamples
                    && a.ReviewedCategory == null
                    && (all || a.NeedsCategoryReview)
                )
                .GroupBy(a => TrainingReview.From(a.App, a.Domain, a.Title, null).Key)
                .Where(g => !state.Reviews.ContainsKey(g.Key))
                .Select(g => g.OrderByDescending(a => a.Day).First())
                .OrderByDescending(a => a.NeedsCategoryReview)
                .ThenBy(a => a.ModelConfidence)
                .ThenByDescending(a => a.Seconds)
                .ToList();
            panel.Children.Add(
                Label(
                    queue.Count
                        + Local(
                            " unique activities · Least confident first. Confirming a label updates the shown day and teaches future matches.",
                            " etkinlik · Düşük güvenli tahminler önce gelir. Onay, seçili günü ve gelecekteki eşleşmeleri günceller."
                        )
                )
            );
            ActionButton(
                panel,
                all
                    ? Local("Show flagged only", "Yalnız işaretlenenler")
                    : Local("Browse all unreviewed", "İncelenmeyenleri göster"),
                () => Inbox(!all)
            );
            ActionButton(
                panel,
                Local("Model performance & versions", "Model performansı ve sürümleri"),
                ModelDashboard
            );
            ActionButton(panel, Local("Recently reviewed", "Son incelenenler"), () =>
                RecentReviews()
            );
            ActionButton(
                panel,
                Local("Category word hints", "Kategori kelime ipuçları"),
                CategoryWordsPage
            );
            AddTrainingControls(panel, () => Inbox(all));
            if (queue.Count == 0)
                panel.Children.Add(
                    Label(
                        all
                            ? Local("All activities reviewed.", "Tüm etkinlikler incelendi.")
                            : Local(
                                "No flags. Browse unreviewed activities to teach your model.",
                                "İşaretli etkinlik yok. Modeli eğitmek için diğer etkinlikleri inceleyin."
                            )
                    )
                );
            if (offset >= queue.Count)
                offset = Math.Max(0, offset - 12);
            if (offset > 0)
                ActionButton(panel, Local("‹ Previous", "‹ Önceki"), () => Inbox(all, offset - 12));
            foreach (var row in queue.Skip(offset).Take(12))
            {
                var body = new StackPanel();
                body.Children.Add(
                    Metric(Friendly(row.App), row.Day + " · " + Logic.Duration(row.Seconds))
                );
                if (!String.IsNullOrEmpty(row.Domain))
                    body.Children.Add(Label(row.Domain));
                if (!String.IsNullOrEmpty(row.Title))
                    body.Children.Add(Label(row.Title));
                var model = Label(
                    Local("Saved as ", "Kayıtlı kategori · ")
                        + row.Category
                        + (
                            row.ModelCategory == null
                                ? ""
                                : " · Model "
                                    + row.ModelCategory
                                    + " "
                                    + row.ModelConfidence.ToString("P0")
                        )
                );
                if (row.NeedsCategoryReview)
                    model.Foreground = Brush("#F0C078");
                body.Children.Add(model);
                var choice = new ComboBox
                {
                    ItemsSource = Logic.Categories,
                    SelectedItem = row.Category,
                };
                AutomationProperties.SetName(choice, "Category for " + row.App);
                body.Children.Add(choice);
                ActionButton(body, Local("Confirm category", "Kategoriyi onayla"), () =>
                {
                    if (!state.Activities.Contains(row))
                    {
                        Inbox(all);
                        return;
                    }
                    if (ReviewActivity(row, (string)choice.SelectedItem))
                    {
                        model.Text = Local("Reviewed · ", "İncelendi · ") + row.ReviewedCategory;
                        model.Foreground = Brush("#80D5AA");
                        UpdateTrainingStatus();
                    }
                    else
                        Prompt(
                            "Could not save your review. " + lastError,
                            "Review",
                            MessageBoxButton.OK
                        );
                });
                panel.Children.Add(Card(body));
            }
            if (offset + 12 < queue.Count)
                ActionButton(panel, Local("Next ›", "Sonraki ›"), () => Inbox(all, offset + 12));
            OpenEditor(panel, "inbox", () => Inbox(all, offset));
        }

        private void SwapModel()
        {
            var model = state.Model;
            var revision = state.TrainedRevision;
            var report = state.Report;
            state.Model = state.PreviousModel;
            state.Report = state.PreviousReport;
            state.TrainedRevision = state.PreviousRevision;
            state.PreviousModel = model;
            state.PreviousReport = report;
            state.PreviousRevision = revision;
            foreach (var row in state.Activities)
                Logic.CompareCategory(state, row);
        }

        private Task<ModelReport> accuracyCheck;

        private void AccuracyCard(StackPanel panel, string title, ModelReport report, string empty)
        {
            var body = new StackPanel();
            body.Children.Add(Heading(title));
            if (report.Tested == 0)
                body.Children.Add(Label(empty));
            else
            {
                body.Children.Add(
                    Metric(
                        "Accuracy",
                        ((double)report.Correct / report.Tested).ToString("P1")
                            + " · "
                            + report.Correct
                            + " / "
                            + report.Tested
                    )
                );
                body.Children.Add(Label("Correct predictions / reviewed examples"));
                for (int i = 0; i < Logic.Categories.Length; i++)
                    if (report.Actual[i] > 0)
                        body.Children.Add(
                            Metric(
                                CategoryName(Logic.Categories[i]),
                                report.Hits[i] + " / " + report.Actual[i]
                            )
                        );
                int missing = report.Tested - report.Predicted.Sum();
                if (missing > 0)
                    body.Children.Add(Label(missing + " had no prediction and count as misses."));
            }
            panel.Children.Add(Card(body));
        }

        private async void CheckAccuracy(StackPanel results, Button button)
        {
            if (accuracyCheck != null)
                return;
            var source = state.Reviews;
            var revision = state.ReviewRevision;
            var examples = source.Values.ToArray();
            var hints = state.CategoryWords;
            results.Children.Clear();
            button.IsEnabled = false;
            button.Content = "Checking five splits…";
            try
            {
                accuracyCheck = Task.Run(() => ModelReport.CrossValidate(examples, hints));
                var report = await accuracyCheck;
                if (
                    source == state.Reviews
                    && revision == state.ReviewRevision
                    && hints == state.CategoryWords
                )
                    AccuracyCard(
                        results,
                        "Five-fold accuracy",
                        report,
                        "Review at least five distinct activities first."
                    );
                else
                    results.Children.Add(Label("Reviews changed. Run the check again."));
            }
            catch (Exception)
            {
                results.Children.Add(
                    Label("Accuracy check failed. Your saved model is unchanged.")
                );
            }
            finally
            {
                accuracyCheck = null;
                button.IsEnabled = true;
                button.Content = Local("Check accuracy", "Doğruluğu ölç");
            }
        }

        private void ModelDashboard()
        {
            var panel = Page(Local("Model performance", "Model performansı"));
            if (state.Model != null)
                AccuracyCard(
                    panel,
                    "Since last training",
                    ModelReport.CheckPending(
                        state.Reviews.Values,
                        state.Model,
                        state.TrainedRevision
                    ),
                    "Confirm new activities to test the saved model before training again."
                );
            panel.Children.Add(
                Label(
                    "Check accuracy trains five temporary models locally. Each distinct review is tested once while held out. Scores exclude rules and built-in fallback categories."
                )
            );
            var results = new StackPanel();
            var check = new Button { Content = Local("Check accuracy", "Doğruluğu ölç") };
            check.Click += (s, e) =>
            {
                if (accuracyCheck != null)
                {
                    Prompt("An accuracy check is already running.", "Model", MessageBoxButton.OK);
                    return;
                }
                CheckAccuracy(results, check);
            };
            panel.Children.Add(check);
            panel.Children.Add(results);
            panel.Children.Add(
                Label(
                    "Training history uses the newest eligible reviews for validation before fitting on all reviews. Small samples and flagged reviews can skew scores."
                )
            );
            foreach (bool previousModel in new[] { false, true })
            {
                if (previousModel && state.PreviousModel == null)
                    continue;
                var report = previousModel ? state.PreviousReport : state.Report;
                var body = new StackPanel();
                body.Children.Add(Heading(previousModel ? "Previous" : "Active"));
                if (report == null)
                    body.Children.Add(
                        Label(
                            state.Model == null
                                ? "Train your first model in the review inbox."
                                : "No validation report for this version."
                        )
                    );
                else
                {
                    body.Children.Add(
                        Label(
                            report.At.ToString("g") + " · " + report.Examples + " personal examples"
                        )
                    );
                    body.Children.Add(Label(report.Summary()));
                    if (report.Tested > 0)
                    {
                        body.Children.Add(Label("Precision / Recall / F1 · Examples"));
                        for (int i = 0; i < Logic.Categories.Length; i++)
                            body.Children.Add(
                                Metric(
                                    Logic.Categories[i],
                                    report.Actual[i] + report.Predicted[i] == 0
                                        ? "—"
                                        : report.Metrics(i)
                                )
                            );
                    }
                }
                panel.Children.Add(Card(body));
            }
            if (state.PreviousModel != null)
                ActionButton(panel, "Switch to previous model", () =>
                {
                    if (training)
                    {
                        Prompt("Wait for training to finish.", "Model", MessageBoxButton.OK);
                        return;
                    }
                    SwapModel();
                    if (!TrySave())
                    {
                        SwapModel();
                        Prompt(lastError, "Model", MessageBoxButton.OK);
                    }
                    trainingMessage = null;
                    Refresh();
                    ModelDashboard();
                });
            ActionButton(panel, Local("Review activities", "Etkinlikleri incele"), () => Inbox());
            OpenEditor(panel, "model", ModelDashboard);
        }

        private void Insights(DateTime date)
        {
            var panel = Page(Local("Activity insights", "Etkinlik analizi"));
            panel.Children.Add(Label(date.ToString("dddd, d MMMM yyyy")));
            var today = state
                .Timeline.Where(r => r.Start.Date == date)
                .OrderBy(r => r.Start)
                .ToList();
            var summary = new StackPanel();
            foreach (int mode in new[] { 1, 2 })
            {
                var previousDate = CalendarPeriod.Move(date, mode, -1);
                var current = state
                    .Activities.Where(a => CalendarPeriod.Contains(a.Day, date, mode))
                    .ToList();
                var prior = state
                    .Activities.Where(a => CalendarPeriod.Contains(a.Day, previousDate, mode))
                    .ToList();
                summary.Children.Add(
                    Metric(
                        mode == 1
                            ? "Week · " + CalendarPeriod.Label(date, mode)
                            : CalendarPeriod.Label(date, mode),
                        current.Count == 0 ? "—" : Logic.Duration(current.Sum(a => a.Seconds))
                    )
                );
                summary.Children.Add(
                    Metric(
                        "Previous " + (mode == 1 ? "week" : "month"),
                        prior.Count == 0 ? "—" : Logic.Duration(prior.Sum(a => a.Seconds))
                    )
                );
                if (mode == 1 && current.Count > 0)
                {
                    var top = current
                        .GroupBy(a => a.Category)
                        .OrderByDescending(g => g.Sum(a => a.Seconds))
                        .First();
                    summary.Children.Add(
                        Label(
                            top.Key
                                + " led this week with "
                                + Logic.Duration(top.Sum(a => a.Seconds))
                                + " across "
                                + current.Select(a => a.Day).Distinct().Count()
                                + " recorded days."
                        )
                    );
                    var productive = current
                        .Where(a =>
                            a.Hourly != null && (a.Category == "Work" || a.Category == "Education")
                        )
                        .ToArray();
                    var peak = Enumerable
                        .Range(0, 24)
                        .Select(h => new { Hour = h, Time = productive.Sum(a => a.Hourly[h]) })
                        .OrderByDescending(x => x.Time)
                        .First();
                    if (peak.Time > 0)
                        summary.Children.Add(
                            Label(
                                "Peak Work + Education hour · "
                                    + peak.Hour
                                    + ":00 · "
                                    + Logic.Duration(peak.Time)
                                    + " this week"
                            )
                        );
                }
            }
            panel.Children.Add(Card(summary));
            panel.Children.Add(
                Label(
                    Local(
                        "Recorded totals · Current periods may be incomplete.",
                        "Kayıtlı toplamlar · Devam eden dönemler eksik olabilir."
                    )
                )
            );
            var history = state
                .Activities.Where(a => CalendarPeriod.Contains(a.Day, date, 0))
                .Sum(a => a.Seconds);
            var baseline = state
                .Activities.GroupBy(a => a.Day)
                .Where(g =>
                    String.CompareOrdinal(
                        g.Key,
                        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    ) < 0
                )
                .OrderByDescending(g => g.Key)
                .Take(28)
                .Select(g => g.Sum(a => a.Seconds))
                .ToArray();
            if (
                baseline.Length >= 7
                && baseline.Average() > 0
                && history > baseline.Average() * 1.5
            )
                panel.Children.Add(
                    Label(
                        "Unusually active day · "
                            + (history / baseline.Average() - 1).ToString("P0")
                            + " above your last "
                            + baseline.Length
                            + " recorded days."
                    )
                );
            var weekStart = CalendarPeriod.Start(date, 1);
            var week = state
                .Timeline.Where(r => r.Start >= weekStart && r.Start < CalendarPeriod.End(date, 1))
                .ToList();
            if (week.Count == 0)
            {
                panel.Children.Add(
                    Label(
                        "Hourly tracking starts with this update. Earlier totals have no foreground timestamps."
                    )
                );
            }
            else
            {
                panel.Children.Add(Heading(Local("Hourly activity", "Saatlik etkinlik")));
                panel.Children.Add(
                    Label(
                        Local(
                            "Darker cells mean less time. Select a day to inspect it.",
                            "Bir günü incelemek için satırını seçin."
                        )
                    )
                );
                var hours = new double[24];
                for (int d = 0; d < 7 && (DateTime.MaxValue.Date - weekStart).Days >= d; d++)
                {
                    var day = weekStart.AddDays(d);
                    var line = new StackPanel { Orientation = Orientation.Horizontal };
                    var runs = week.Where(r => r.Start.Date == day).ToList();
                    line.Children.Add(
                        new TextBlock
                        {
                            Text = day.ToString("ddd"),
                            Width = 42,
                            FontSize = 11,
                        }
                    );
                    for (int h = 0; h < 24; h++)
                    {
                        var at = day.AddHours(h);
                        double value = runs.Sum(r => r.Overlap(at));
                        hours[h] += runs.Where(r => r.Seconds >= 1200).Sum(r => r.Overlap(at));
                        line.Children.Add(
                            new Border
                            {
                                Width = 10,
                                Height = 15,
                                Margin = new Thickness(1, 0, 1, 0),
                                CornerRadius = new CornerRadius(2),
                                ToolTip = h + ":00 · " + Logic.Duration(value),
                                Background = Brush(
                                    value <= 0 ? "#414141"
                                    : value < 900 ? "#285671"
                                    : value < 1800 ? "#308CC0"
                                    : value < 2700 ? "#4CC2FF"
                                    : "#A7E4FF"
                                ),
                            }
                        );
                    }
                    var button = new Button
                    {
                        Content = line,
                        Padding = new Thickness(2, 4, 2, 4),
                        Background = Brush(day == date ? "#293D47" : "Transparent"),
                    };
                    AutomationProperties.SetName(
                        button,
                        day.ToString("D") + " " + Logic.Duration(runs.Sum(r => r.Seconds))
                    );
                    button.Click += (s, e) => Insights(day);
                    panel.Children.Add(button);
                }
                var axis = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(44, 3, 0, 4),
                };
                foreach (string tick in new[] { "00", "06", "12", "18" })
                    axis.Children.Add(
                        new TextBlock
                        {
                            Text = tick,
                            Width = 72,
                            FontSize = 10,
                        }
                    );
                panel.Children.Add(axis);
                if (hours.Max() > 0)
                    panel.Children.Add(
                        Label(
                            "Most sustained activity this week · "
                                + Array.IndexOf(hours, hours.Max())
                                + ":00. Based on single-app runs of 20+ minutes."
                        )
                    );
            }
            if (today.Count > 0)
            {
                var stats = new StackPanel();
                var changes = today
                    .Zip(today.Skip(1), (a, b) =>
                        a.App != b.App && Math.Abs((b.Start - a.End).TotalSeconds) < 2
                    )
                    .Count(x => x);
                var longest = today.OrderByDescending(r => r.Seconds).First();
                stats.Children.Add(
                    Metric(Local("App switches", "Uygulama değişimleri"), changes.ToString())
                );
                stats.Children.Add(
                    Metric(
                        Local("Short visits under 1 min", "Bir dakikadan kısa ziyaretler"),
                        today.Count(r => r.Seconds < 60).ToString()
                    )
                );
                var interruptions = today
                    .Where(r => r.Seconds < 60)
                    .GroupBy(r => r.App)
                    .OrderByDescending(g => g.Count())
                    .FirstOrDefault();
                if (interruptions != null && interruptions.Count() >= 3)
                    stats.Children.Add(
                        Label(
                            "Most frequent short visits · "
                                + Friendly(interruptions.Key)
                                + " · "
                                + interruptions.Count()
                                + " times"
                        )
                    );
                stats.Children.Add(
                    Metric(
                        Local("Focus runs · 20+ min", "Odak süresi · 20+ dk"),
                        today.Count(r => r.Seconds >= 1200).ToString()
                    )
                );
                stats.Children.Add(
                    Label(
                        "Longest stretch · "
                            + Friendly(longest.App)
                            + " · "
                            + Logic.Duration(longest.Seconds)
                    )
                );
                panel.Children.Add(Card(stats));
                panel.Children.Add(Heading(Local("Timeline", "Zaman çizelgesi")));
                for (int h = 0; h < 24; h++)
                {
                    var hour = date.AddHours(h);
                    var groups = today
                        .GroupBy(r => r.App)
                        .Select(g => new { App = g.Key, Time = g.Sum(r => r.Overlap(hour)) })
                        .Where(x => x.Time > 0)
                        .OrderByDescending(x => x.Time)
                        .ToArray();
                    if (groups.Length == 0)
                        continue;
                    var content = new StackPanel();
                    foreach (var group in groups)
                        content.Children.Add(
                            Metric(Friendly(group.App), Logic.Duration(group.Time))
                        );
                    panel.Children.Add(
                        new Expander
                        {
                            Header =
                                hour.ToString("HH:mm")
                                + "    "
                                + Logic.Duration(groups.Sum(x => x.Time))
                                + "    "
                                + Friendly(groups[0].App),
                            Foreground = window.Foreground,
                            Content = content,
                            Margin = new Thickness(0, 6, 0, 6),
                        }
                    );
                }
            }
            ActionButton(
                panel,
                Local("Tracking gaps & diagnostics", "Kayıt boşlukları ve tanılama"),
                ShowTrackingDiagnostics
            );
            OpenEditor(panel, "insights", () => Insights(date));
        }
    }
}

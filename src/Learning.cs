using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualBasic.FileIO;

namespace ScreenTime
{
    public static class ReviewImport
    {
        public const int MaxExamples = 5000;
        public const int MaxCharacters = 250000;

        public static List<TrainingReview> Read(string path)
        {
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length > 4 * 1024 * 1024)
                    throw new InvalidDataException("CSV exceeds 4 MiB.");
                using (var csv = new TextFieldParser(input, System.Text.Encoding.UTF8, true))
                {
                    csv.TextFieldType = FieldType.Delimited;
                    csv.SetDelimiters(",");
                    csv.TrimWhiteSpace = false;
                    var header = csv.ReadFields() ?? new string[0];
                    int[] indexes = new[] { "app", "domain", "title", "reviewed_category" }
                        .Select(name => Array.IndexOf(header, name))
                        .ToArray();
                    if (
                        indexes.Contains(-1)
                        || header.Length > 32
                        || header.Distinct().Count() != header.Length
                    )
                        throw new InvalidDataException(
                            "Expected app, domain, title and reviewed_category columns."
                        );
                    int formatColumn = Array.IndexOf(header, "csv_format");
                    var reviews = new Dictionary<string, TrainingReview>();
                    int rows = 0,
                        characters = 0;
                    while (!csv.EndOfData)
                    {
                        if (++rows > 25000)
                            throw new InvalidDataException("CSV exceeds 25,000 rows.");
                        var cells = csv.ReadFields();
                        if (cells == null || cells.Length != header.Length)
                            throw new InvalidDataException(
                                "A CSV row has the wrong number of fields."
                            );
                        if (
                            cells[indexes[0]].Length > 256
                            || cells[indexes[1]].Length > 256
                            || cells[indexes[2]].Length > 1025
                            || cells[indexes[3]].Length > 32
                        )
                            throw new InvalidDataException(
                                "CSV app or domain exceeds 256 characters, title exceeds 1,025, or category exceeds 32."
                            );
                        if (formatColumn >= 0 && cells[formatColumn] == "excel-safe-v1")
                            for (int i = 0; i < formatColumn; i++)
                                cells[i] = ReviewExport.RestoreField(cells[i]);
                        string label = cells[indexes[3]].Trim();
                        if (label.Length == 0)
                            continue;
                        var review = TrainingReview.From(
                            cells[indexes[0]],
                            cells[indexes[1]],
                            cells[indexes[2]],
                            label
                        );
                        if (review.App.Length == 0 || !Logic.Categories.Contains(label))
                            throw new InvalidDataException(
                                "A reviewed row has an empty app or an unknown category."
                            );
                        TrainingReview existing;
                        if (
                            reviews.TryGetValue(review.Key, out existing)
                            && existing.Label != label
                        )
                            throw new InvalidDataException(
                                "Two rows have conflicting labels for the same activity."
                            );
                        if (existing == null)
                        {
                            characters += review.Key.Length;
                            if (reviews.Count >= MaxExamples || characters > MaxCharacters)
                                throw new InvalidDataException(
                                    "Import limit is 5,000 distinct reviews and 250,000 characters."
                                );
                        }
                        reviews[review.Key] = review;
                    }
                    return reviews.Values.ToList();
                }
            }
        }
    }

    public partial class Program
    {
        private bool training;
        private Button trainCategoryButton;
        private TextBlock trainingStatus;
        private string trainingMessage;

        private void UpdateTrainingStatus()
        {
            if (trainCategoryButton == null || trainingStatus == null)
                return;
            trainCategoryButton.IsEnabled = !training;
            trainCategoryButton.Content = training
                ? Local("Training…", "Eğitiliyor…")
                : Local("Train category model", "Kategori modelini eğit");
            int pending = state.Reviews.Values.Count(r => r.Revision > state.TrainedRevision);
            trainingStatus.Text = training
                ? "Training locally in the background…"
                : (trainingMessage == null ? "" : trainingMessage + "\n")
                    + state.Reviews.Count
                    + " reviewed activities · "
                    + pending
                    + " awaiting training.";
        }

        private void AddTrainingControls(StackPanel panel, Action refreshed = null)
        {
            trainCategoryButton = new Button
            {
                Content = "Train category model",
                Margin = new Thickness(0, 10, 0, 4),
            };
            trainCategoryButton.Click += (s, e) => TrainCategoryModel(panel, refreshed);
            panel.Children.Add(trainCategoryButton);
            trainingStatus = Label("");
            panel.Children.Add(trainingStatus);
            UpdateTrainingStatus();
        }

        private void TrainCategoryModel(StackPanel editor, Action refreshed)
        {
            if (training)
                return;
            var examples = state.Reviews.Values.ToArray();
            var source = state.Reviews;
            var hints = state.CategoryWords;
            long revision = state.ReviewRevision;
            training = true;
            trainingMessage = null;
            UpdateTrainingStatus();
            var incumbent = state.Model;
            var trainedRevision = state.TrainedRevision;
            Task.Run(() => ModelReport.Train(examples, incumbent, trainedRevision, hints))
                .ContinueWith(task =>
                {
                    // Observe errors even if the app exits before the dispatcher callback.
                    var error = task.Exception;
                    window.Dispatcher.BeginInvoke(
                        new Action(() =>
                        {
                            training = false;
                            if (exiting)
                                return;
                            if (source != state.Reviews || hints != state.CategoryWords)
                            {
                                trainingMessage =
                                    "Reviews changed during training. Train again when ready.";
                                UpdateTrainingStatus();
                                return;
                            }
                            if (error != null)
                            {
                                trainingMessage =
                                    "Training failed. Click Train category model to try again.";
                                UpdateTrainingStatus();
                                return;
                            }
                            var oldModel = state.Model;
                            long oldRevision = state.TrainedRevision;
                            var previousSuggestions = state
                                .Activities.Select(a => a.ModelCategory)
                                .ToArray();
                            var previousConfidence = state
                                .Activities.Select(a => a.ModelConfidence)
                                .ToArray();
                            var candidate = task.Result;
                            if (
                                candidate.Item2.Regressed
                                && Prompt(
                                    candidate.Item2.Summary()
                                        + "\nThe current model scored higher. Replace it anyway?",
                                    "Compare models",
                                    MessageBoxButton.YesNo
                                ) != MessageBoxResult.Yes
                            )
                            {
                                trainingMessage =
                                    "Kept current model. " + candidate.Item2.Summary();
                                UpdateTrainingStatus();
                                return;
                            }
                            var prior = state.PreviousModel;
                            long priorRevision = state.PreviousRevision;
                            var priorReport = state.PreviousReport;
                            state.PreviousModel = oldModel;
                            state.PreviousRevision = oldRevision;
                            state.PreviousReport = state.Report;
                            state.Report = candidate.Item2;
                            state.Model = candidate.Item1;
                            state.TrainedRevision = revision;
                            foreach (var row in state.Activities)
                                Logic.CompareCategory(state, row);
                            if (!TrySave())
                            {
                                state.Model = oldModel;
                                state.Report = state.PreviousReport;
                                state.PreviousModel = prior;
                                state.PreviousRevision = priorRevision;
                                state.PreviousReport = priorReport;
                                state.TrainedRevision = oldRevision;
                                for (int i = 0; i < previousSuggestions.Length; i++)
                                {
                                    state.Activities[i].ModelCategory = previousSuggestions[i];
                                    state.Activities[i].ModelConfidence = previousConfidence[i];
                                }
                                trainingMessage =
                                    "The new model could not be saved. Click Train category model to try again.";
                            }
                            else
                                trainingMessage =
                                    "Model trained and saved. " + state.Report.Summary();
                            UpdateTrainingStatus();
                            Refresh();
                            if (
                                refreshed != null
                                && Find<ContentControl>("EditorContent").Content == editor
                            )
                                refreshed();
                        })
                    );
                });
        }

        private bool ReviewActivity(Activity selected, string label)
        {
            if (selected.FromForegroundSamples || !Logic.Categories.Contains(label))
                return false;
            var review = TrainingReview.ForActivity(state, selected, label);
            return SaveReview(
                review,
                state.Activities.Where(a =>
                    a.Day == selected.Day
                    && !a.FromForegroundSamples
                    && TrainingReview.From(a.App, a.Domain, a.Title, null).Key == review.Key
                ),
                label
            );
        }

        private bool CorrectReview(TrainingReview original, string label)
        {
            if (!Logic.Categories.Contains(label) || !state.Reviews.ContainsKey(original.Key))
                return false;
            var review = TrainingReview.From(original.App, original.Domain, original.Title, label);
            review.Context = original.Context;
            return SaveReview(
                review,
                state.Activities.Where(a =>
                    !a.FromForegroundSamples
                    && TrainingReview.From(a.App, a.Domain, a.Title, null).Key == review.Key
                ),
                label
            );
        }

        private bool SaveReview(TrainingReview review, IEnumerable<Activity> records, string label)
        {
            var matches = records
                .Select(a => new
                {
                    Row = a,
                    a.Category,
                    a.ReviewedCategory,
                })
                .ToArray();
            TrainingReview previousReview;
            state.Reviews.TryGetValue(review.Key, out previousReview);
            long previousRevision = state.ReviewRevision;
            if (previousReview == null || previousReview.Label != label)
                state.Remember(review, DateTime.Today);
            foreach (var match in matches)
                match.Row.ReviewedCategory = match.Row.Category = label;
            if (!TrySave())
            {
                foreach (var match in matches)
                {
                    match.Row.Category = match.Category;
                    match.Row.ReviewedCategory = match.ReviewedCategory;
                }
                if (previousReview == null)
                    state.Reviews.Remove(review.Key);
                else
                    state.Reviews[review.Key] = previousReview;
                state.ReviewRevision = previousRevision;
                return false;
            }
            if (state.AutoExportReviewedLogs)
                ExportReviewedLogs();
            foreach (
                var activity in state.Activities.Where(a =>
                    a.ModelCategory != null
                    && TrainingReview.From(a.App, a.Domain, a.Title, null).Key == review.Key
                )
            )
                activity.ModelCategory = null;
            Refresh();
            return true;
        }

        private void ShowActivityReviews(string app, List<Activity> records, string day)
        {
            // The review editor remains stable while the dashboard refreshes underneath.
            detailApp = null;
            showingBackground = false;
            var panel = new StackPanel();
            var back = new Button
            {
                Content = "‹  " + Friendly(app),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            back.Click += (s, e) => CloseEditor();
            panel.Children.Add(back);
            var days = records.Select(a => a.Day).Distinct().OrderByDescending(d => d).ToArray();
            if (day == null && days.Length == 1)
                day = days[0];
            if (day == null)
            {
                panel.Children.Add(Heading("Choose a day to review"));
                foreach (string date in days)
                {
                    var choose = new Button { Content = date };
                    choose.Click += (s, e) => ShowActivityReviews(app, records, date);
                    panel.Children.Add(choose);
                }
            }
            else
            {
                panel.Children.Add(Heading("Review activity · " + day));
                foreach (
                    var group in records
                        .Where(a => a.Day == day)
                        .GroupBy(a => TrainingReview.From(a.App, a.Domain, a.Title, null).Key)
                        .OrderByDescending(g => g.Sum(a => a.Seconds))
                )
                {
                    var row = group.FirstOrDefault(a => a.NeedsCategoryReview) ?? group.First();
                    var content = new StackPanel();
                    content.Children.Add(
                        Label(String.IsNullOrWhiteSpace(row.Title) ? Friendly(app) : row.Title)
                    );
                    content.Children.Add(
                        Label(
                            (String.IsNullOrEmpty(row.Domain) ? "" : row.Domain + " · ")
                                + Logic.Duration(group.Sum(a => a.Seconds))
                        )
                    );
                    if (row.NeedsCategoryReview)
                    {
                        var suggestion = Label(
                            (
                                row.ModelConfidence < 0.35
                                    ? "Low confidence · "
                                    : "Review suggested · "
                            )
                                + "Saved as "
                                + row.Category
                                + " · Model suggests "
                                + row.ModelCategory
                                + " · "
                                + row.ModelConfidence.ToString("P0")
                        );
                        suggestion.Foreground = Brush("#F0C078");
                        content.Children.Add(suggestion);
                    }
                    var choice = new ComboBox
                    {
                        ItemsSource = Logic.Categories,
                        SelectedItem = row.Category,
                    };
                    var confirm = new Button
                    {
                        Content = "Confirm",
                        IsEnabled = group.Any(a => a.ReviewedCategory != row.Category),
                    };
                    choice.SelectionChanged += (s, e) =>
                    {
                        if (!ReviewActivity(row, (string)choice.SelectedItem))
                            Prompt(
                                "Could not save your review. " + lastError,
                                "Review",
                                MessageBoxButton.OK
                            );
                        ShowActivityReviews(app, records, day);
                    };
                    confirm.Click += (s, e) =>
                    {
                        if (ReviewActivity(row, row.Category))
                            ShowActivityReviews(app, records, day);
                    };
                    content.Children.Add(choice);
                    content.Children.Add(confirm);
                    panel.Children.Add(Card(content));
                }
                AddTrainingControls(panel, () => ShowActivityReviews(app, records, day));
            }
            OpenEditor(panel, "reviews:" + app + ":" + day, () =>
                ShowActivityReviews(app, records, day)
            );
        }

        private void ImportReviews()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Reviewed activity CSV (*.csv)|*.csv",
            };
            keepOpen = true;
            try
            {
                if (dialog.ShowDialog(window) != true)
                    return;
                var additions = ReviewImport
                    .Read(dialog.FileName)
                    .Where(r => !state.Reviews.ContainsKey(r.Key))
                    .ToList();
                if (
                    additions.Count > 0
                    && (
                        state.Reviews.Count + additions.Count > ReviewImport.MaxExamples
                        || state.Reviews.Keys.Sum(k => (long)k.Length)
                            + additions.Sum(r => r.Key.Length)
                            > ReviewImport.MaxCharacters
                    )
                )
                    throw new InvalidDataException(
                        "Import would exceed the review budget of 5,000 examples or 250,000 characters."
                    );
                long previousRevision = state.ReviewRevision;
                foreach (var row in additions)
                    state.Remember(row, DateTime.Today);
                if (additions.Count > 0 && !TrySave())
                {
                    foreach (var row in additions)
                        state.Reviews.Remove(row.Key);
                    state.ReviewRevision = previousRevision;
                    return;
                }
                UpdateTrainingStatus();
                Prompt(
                    "Imported "
                        + additions.Count
                        + " new reviewed activities. Use Train category model in Settings when ready.",
                    "Import reviews",
                    MessageBoxButton.OK
                );
            }
            catch (Exception error)
            {
                Prompt(error.Message, "Import reviews", MessageBoxButton.OK);
            }
            finally
            {
                keepOpen = false;
            }
        }

        private void ManualTrainingSmoke()
        {
            Settings();
            trainCategoryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!training || trainCategoryButton.IsEnabled)
                throw new InvalidOperationException(
                    "Training button did not start a single background job."
                );
            // A review added during a run must remain pending for the next manual run.
            state.Remember(TrainingReview.From("fixture-new", "", "", "Work"), DateTime.Today);
            var timeout = DateTime.UtcNow.AddSeconds(10);
            var frame = new System.Windows.Threading.DispatcherFrame();
            var wait = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(20),
            };
            wait.Tick += (s, e) =>
            {
                if (!training || DateTime.UtcNow > timeout)
                    frame.Continue = false;
            };
            wait.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            wait.Stop();
            if (
                training
                || state.Model == null
                || !trainCategoryButton.IsEnabled
                || state.TrainedRevision >= state.ReviewRevision
                || !trainingStatus.Text.StartsWith("Model trained and saved.")
                || store.Load().TrainedRevision != state.TrainedRevision
            )
                throw new InvalidOperationException(
                    "Manual training did not persist or lost a concurrent review."
                );
            CloseEditor();
        }

        private void ReviewSmoke()
        {
            var rows = new List<Activity>();
            string day = DateTime.Today.ToString("yyyy-MM-dd");
            foreach (var date in new[] { day, DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd") })
                rows.Add(
                    new Activity
                    {
                        App = "fixture-browser",
                        Domain = "example.com",
                        Title = "Class",
                        Day = date,
                        Category = "Fun",
                        Seconds = 60,
                    }
                );
            rows.Add(
                new Activity
                {
                    App = rows[0].App,
                    Domain = rows[0].Domain,
                    Title = "Music",
                    Day = day,
                    Category = "Fun",
                    Seconds = 60,
                }
            );
            state.Activities.AddRange(rows);
            rows[0].ModelCategory = "Education";
            SetView(1);
            var marked = Find<ListBox>("ActivityList")
                .Items.Cast<ActivityView>()
                .Single(v => v.Source.App == rows[0].App);
            if (marked.ReviewVisibility != Visibility.Visible)
                throw new InvalidOperationException(
                    "A category disagreement did not mark the app row."
                );
            ShowActivityReviews(rows[0].App, rows, null);
            var panel = (StackPanel)Find<ContentControl>("EditorContent").Content;
            panel
                .Children.OfType<Button>()
                .Single(b => Equals(b.Content, day))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel = (StackPanel)Find<ContentControl>("EditorContent").Content;
            var cards = panel.Children.OfType<Border>().Select(b => (StackPanel)b.Child).ToArray();
            if (
                !cards[0]
                    .Children.OfType<TextBlock>()
                    .Any(t => t.Text.Contains("Model suggests Education"))
            )
                throw new InvalidOperationException(
                    "The review editor did not explain the model disagreement."
                );
            window.UpdateLayout();
            RenderPreview("preview-category-review.png");
            cards[0].Children.OfType<ComboBox>().Single().SelectedItem = "Education";
            cards[1]
                .Children.OfType<Button>()
                .Single()
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var saved = store.Load().Activities.Where(a => a.App == rows[0].App).ToArray();
            if (
                saved.Length != 3
                || saved.Sum(a => a.Seconds) != 180
                || saved[0].Category != "Education"
                || saved[1].Category != "Fun"
                || saved[1].ReviewedCategory != null
                || saved[2].ReviewedCategory != "Fun"
            )
                throw new InvalidOperationException(
                    "Activity review failed to isolate the selected day and page."
                );
            if (rows[0].NeedsCategoryReview)
                throw new InvalidOperationException("Reviewed disagreement stayed marked.");
            foreach (var row in rows)
                state.Activities.Remove(row);
            CloseEditor();
        }
    }
}

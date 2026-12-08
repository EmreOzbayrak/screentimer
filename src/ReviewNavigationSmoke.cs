using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ScreenTime
{
    public partial class Program
    {
        private void ReviewNavigationSmoke()
        {
            var original = state;
            state = new State();
            string day = DateTime.Today.ToString("yyyy-MM-dd");
            try
            {
                ReturnToDashboard();
                for (int i = 0; i < 30; i++)
                    state.Activities.Add(
                        new Activity
                        {
                            App = "fixture-review",
                            Day = day,
                            Title = "Review fixture " + i,
                            Category = "Fun",
                            Seconds = 100 - i,
                        }
                    );
                var match = state.Activities[0].SaveSnapshot();
                match.Day = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd");
                state.Activities.Add(match);
                Inbox(true);
                window.UpdateLayout();
                var scroll = Find<ScrollViewer>("EditorScroll");
                scroll.ScrollToVerticalOffset(450);
                window.UpdateLayout();
                double offset = scroll.VerticalOffset;
                var inbox = (StackPanel)Find<ContentControl>("EditorContent").Content;
                var card = (StackPanel)inbox.Children.OfType<Border>().First().Child;
                card.Children.OfType<ComboBox>().Single().SelectedItem = "Education";
                card.Children.OfType<Button>()
                    .Single()
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                if (
                    offset <= 0
                    || Math.Abs(scroll.VerticalOffset - offset) > 1
                    || Find<ContentControl>("EditorContent").Content != inbox
                )
                    throw new Exception("Confirming a review moved or replaced the inbox.");
                RecentReviews();
                var recent = (StackPanel)Find<ContentControl>("EditorContent").Content;
                card = (StackPanel)recent.Children.OfType<Border>().First().Child;
                card.Children.OfType<ComboBox>().Single().SelectedItem = "Work";
                card.Children.OfType<Button>()
                    .Single()
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var corrected = store.Load();
                if (
                    corrected.Reviews.Values.Single().Label != "Work"
                    || corrected
                        .Activities.Where(a => a.Title == match.Title)
                        .Any(a => a.Category != "Work" || a.ReviewedCategory != "Work")
                    || corrected.Activities.Sum(a => a.Seconds)
                        != state.Activities.Sum(a => a.Seconds)
                )
                    throw new Exception(
                        "Recent correction lost time or failed to update matching days."
                    );
                CloseEditor();
                window.UpdateLayout();
                if (editorLocation.Key != "inbox" || Math.Abs(scroll.VerticalOffset - offset) > 1)
                    throw new Exception("Back did not restore the inbox and scroll position.");
                ModelDashboard();
                CloseEditor();
                if (editorLocation.Key != "inbox")
                    throw new Exception("Back skipped the review inbox.");
                RenderPreview("preview-recent-review-back.png");
                ReturnToDashboard();
                ShowAppDetails("fixture-review");
                ShowActivityReviews("fixture-review", state.Activities.ToList(), null);
                var chooser = (StackPanel)Find<ContentControl>("EditorContent").Content;
                chooser
                    .Children.OfType<Button>()
                    .Single(b => Equals(b.Content, day))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var reviews = (StackPanel)Find<ContentControl>("EditorContent").Content;
                scroll.ScrollToVerticalOffset(550);
                window.UpdateLayout();
                offset = scroll.VerticalOffset;
                card = (StackPanel)reviews.Children.OfType<Border>().First().Child;
                card.Children.OfType<ComboBox>().Single().SelectedItem = "Other";
                window.UpdateLayout();
                if (Math.Abs(scroll.VerticalOffset - offset) > 1)
                    throw new Exception(
                        "Changing a category reset the app review scroll position."
                    );
                CloseEditor();
                if (editorLocation.Key != "reviews:fixture-review:")
                    throw new Exception("Back skipped the day chooser.");
                CloseEditor();
                if (detailApp != "fixture-review")
                    throw new Exception("Back skipped app details.");
                CloseEditor();
                if (Find<Grid>("EditorPanel").Visibility != Visibility.Collapsed)
                    throw new Exception("Refreshes added duplicate Back history entries.");
                RecentReviews();
                RenderPreview("preview-recent-reviews.png");
                CategoryWordsPage();
                RenderPreview("preview-word-hints.png");
                ReturnToDashboard();
                Settings();
                var settings = (StackPanel)Find<ContentControl>("EditorContent").Content;
                var minimum = settings
                    .Children.OfType<TextBox>()
                    .Single(t => t.Name == "MinimumLogInput");
                minimum.Text = "137";
                DeletionPage();
                CloseEditor();
                if (
                    Find<ContentControl>("EditorContent").Content != settings
                    || minimum.Text != "137"
                )
                    throw new Exception(
                        "Back lost the previous settings screen or its unsaved values."
                    );
            }
            finally
            {
                state = original;
                ReturnToDashboard();
                Save();
            }
        }
    }
}

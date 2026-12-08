using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ScreenTime
{
    public partial class Program
    {
        private void RecentReviews(int offset = 0)
        {
            var panel = Page(Local("Recently reviewed", "Son incelenenler"));
            panel.Children.Add(
                Label(
                    Local(
                        "Newest confirmations first. Corrections update matching saved activities across days and your next training. Train again to update model predictions.",
                        "Son onaylar önce gelir. Düzeltmeler, eşleşen geçmiş etkinlikleri ve sonraki eğitimi günceller. Modeli güncellemek için yeniden eğitin."
                    )
                )
            );
            var reviews = state.Reviews.Values.OrderByDescending(r => r.Revision).ToArray();
            offset = Math.Max(0, Math.Min(offset, Math.Max(0, (reviews.Length - 1) / 12 * 12)));
            panel.Children.Add(
                Label(reviews.Length + Local(" reviewed activities", " incelenmiş etkinlik"))
            );
            if (offset > 0)
                ActionButton(panel, Local("‹ Previous", "‹ Önceki"), () =>
                    RecentReviews(offset - 12)
                );
            foreach (var review in reviews.Skip(offset).Take(12))
            {
                var body = new StackPanel();
                body.Children.Add(Heading(Friendly(review.App)));
                if (!String.IsNullOrEmpty(review.Domain))
                    body.Children.Add(Label(review.Domain));
                if (!String.IsNullOrEmpty(review.Title))
                    body.Children.Add(Label(review.Title));
                var status = Label(review.EditedDay + " · " + CategoryName(review.Label));
                body.Children.Add(status);
                var choice = new ComboBox
                {
                    ItemsSource = Logic.Categories,
                    SelectedItem = review.Label,
                };
                body.Children.Add(choice);
                ActionButton(body, Local("Save correction", "Düzeltmeyi kaydet"), () =>
                {
                    if (CorrectReview(review, (string)choice.SelectedItem))
                        status.Text =
                            Local("Saved · ", "Kaydedildi · ")
                            + CategoryName((string)choice.SelectedItem);
                    else
                        Prompt(
                            "Could not save correction. " + lastError,
                            "Review",
                            MessageBoxButton.OK
                        );
                });
                panel.Children.Add(Card(body));
            }
            if (offset + 12 < reviews.Length)
                ActionButton(panel, Local("Next ›", "Sonraki ›"), () => RecentReviews(offset + 12));
            OpenEditor(panel, "recent-reviews", () => RecentReviews(offset));
        }
    }
}

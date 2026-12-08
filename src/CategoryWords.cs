using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace ScreenTime
{
    public static class CategoryWordHints
    {
        private static readonly Regex Separators = new Regex(
            @"[^\w]+",
            RegexOptions.CultureInvariant
        );

        private static string Words(string value)
        {
            return Separators.Replace((value ?? "").ToLowerInvariant(), " ").Trim();
        }

        public static Dictionary<string, string> Defaults()
        {
            return new Dictionary<string, string>
            {
                { "Education", "lecture, homework, calculus, exam revision, ders, ödev" },
                { "Work", "job application, internship, pull request, özgeçmiş" },
                { "Fun", "gameplay, comedy, gaming, music concert" },
                { "Social", "group chat, direct message, family conversation" },
                { "Other", "task manager, display settings, train timetable" },
            };
        }

        public static Dictionary<string, string> Clean(Dictionary<string, string> source)
        {
            if (source == null)
                return null;
            var result = new Dictionary<string, string>();
            foreach (string label in Logic.Categories)
            {
                string text;
                if (!source.TryGetValue(label, out text))
                    continue;
                if ((text ?? "").Length > 500)
                    throw new ArgumentException("Use at most 500 characters per category.");
                result[label] = String.Join(
                    ", ",
                    (text ?? "")
                        .Split(',')
                        .Select(Words)
                        .Where(w => w.Length > 0)
                        .Distinct()
                        .Take(40)
                );
            }
            return result;
        }

        public static IEnumerable<string> Matches(Dictionary<string, string> hints, string title)
        {
            if (hints == null)
                yield break;
            string words = " " + Words(title) + " ";
            foreach (var hint in hints)
                if (
                    hint
                        .Value.Split(',')
                        .Select(w => w.Trim())
                        .Any(w => w.Length > 0 && words.Contains(" " + w + " "))
                )
                    yield return hint.Key;
        }
    }

    public partial class Program
    {
        private void CategoryWordsPage()
        {
            var panel = Page(Local("Category word hints", "Kategori kelime ipuçları"));
            panel.Children.Add(
                Label(
                    Local(
                        "Add comma-separated words or phrases from page titles. The model learns their influence during training. Reviews keep priority. Broad words and website names can reduce accuracy.",
                        "Başlıklarda geçen kelimeleri veya ifadeleri virgülle ayırın. Model etkilerini eğitimde öğrenir. İncelemeler önceliklidir. Genel kelimeler ve site adları doğruluğu azaltabilir."
                    )
                )
            );
            panel.Children.Add(
                Label(
                    Local(
                        "Save, then use Check accuracy to evaluate these hints. Train category model applies them to future predictions. Empty all fields to disable hints for the next training.",
                        "Kaydedin, ardından Doğruluğu ölç ile değerlendirin. Kategori modelini eğit ile tahminlere uygulayın. Devre dışı bırakmak için alanları boşaltıp yeniden eğitin."
                    )
                )
            );
            var values = state.CategoryWords ?? CategoryWordHints.Defaults();
            var fields = new Dictionary<string, TextBox>();
            foreach (string label in Logic.Categories)
            {
                panel.Children.Add(Heading(CategoryName(label)));
                string text;
                values.TryGetValue(label, out text);
                var box = new TextBox
                {
                    Text = text ?? "",
                    MaxLength = 500,
                    TextWrapping = TextWrapping.Wrap,
                    MinHeight = 45,
                };
                System.Windows.Automation.AutomationProperties.SetName(
                    box,
                    "Word hints for " + label
                );
                fields[label] = box;
                panel.Children.Add(box);
            }
            var status = Label("");
            ActionButton(panel, Local("Save word hints", "Kelime ipuçlarını kaydet"), () =>
            {
                if (training || accuracyCheck != null)
                {
                    status.Text = Local(
                        "Wait for the current model job to finish.",
                        "Model işleminin bitmesini bekleyin."
                    );
                    return;
                }
                var prior = state.CategoryWords;
                state.CategoryWords = CategoryWordHints.Clean(
                    fields.ToDictionary(f => f.Key, f => f.Value.Text)
                );
                if (!TrySave())
                {
                    state.CategoryWords = prior;
                    status.Text = "Could not save word hints. " + lastError;
                    return;
                }
                status.Text = Local(
                    "Saved. Check accuracy, then train to apply.",
                    "Kaydedildi. Doğruluğu ölçün ve uygulamak için eğitin."
                );
            });
            panel.Children.Add(status);
            ActionButton(
                panel,
                Local("Model performance & versions", "Model performansı ve sürümleri"),
                ModelDashboard
            );
            AddTrainingControls(panel);
            OpenEditor(panel, "category-words", CategoryWordsPage);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;

namespace ScreenTime
{
    public partial class Program
    {
        private static bool light;
        private static bool turkish;

        private static string CategoryName(string category)
        {
            if (!turkish)
                return category;
            switch (category)
            {
                case "Work":
                    return "İş";
                case "Fun":
                    return "Eğlence";
                case "Social":
                    return "Sosyal";
                case "Education":
                    return "Eğitim";
                case "Other":
                    return "Diğer";
                default:
                    return category;
            }
        }

        private static string Local(string english, string tr)
        {
            return turkish ? tr : english;
        }

        private static string Palette(string color)
        {
            if (!light)
                return color;
            switch (color)
            {
                case "#202020":
                    return "#E7EEF4";
                case "#272727":
                    return "#F6F9FC";
                case "#29383F":
                case "#293D47":
                case "#334047":
                    return "#D5EBF8";
                case "#303030":
                case "#323232":
                case "#333333":
                case "#2D2F30":
                    return "#FFFFFF";
                case "#343434":
                case "#363636":
                case "#373737":
                case "#373B3E":
                case "#383838":
                case "#3A3A3A":
                case "#3D3D3D":
                    return "#E6EDF3";
                case "#414141":
                case "#424242":
                case "#444444":
                case "#454545":
                case "#494949":
                case "#4A4A4A":
                    return "#CFDFEB";
                case "#535353":
                case "#565656":
                    return "#98ACBD";
                case "#74D0FF":
                case "#8BDBFF":
                case "#8DD6FF":
                case "#9BD9F7":
                    return "#005987";
                case "#99DCB7":
                    return "#086637";
                case "#F0C078":
                case "#F0C786":
                    return "#884800";
                case "#F1A0A0":
                    return "#9B2323";
                case "#E7E7E7":
                case "#E8E8E8":
                case "#EEEEEE":
                case "#F5F5F5":
                    return "#152535";
                case "#AAAAAA":
                case "#AAB0B5":
                case "#ADADAD":
                case "#AFAFAF":
                case "#B5B5B5":
                case "#BBBBBB":
                case "#BCBCBC":
                case "#C3C3C3":
                case "#C6CDD1":
                case "#B8C5CC":
                case "#919191":
                case "#969FA5":
                case "#8F969B":
                case "#A6B5BD":
                    return "#425B70";
                default:
                    return color;
            }
        }

        private static Window Dashboard(Stream stream, State saved)
        {
            light = saved.LightTheme;
            turkish = saved.Language == "tr";
            if (turkish)
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
            string markup = new StreamReader(stream).ReadToEnd();
            if (light)
                markup = Regex
                    .Replace(markup, "#[A-F0-9]{6}", m => Palette(m.Value))
                    .Replace("\"White\"", "\"#152535\"");
            if (turkish)
            {
                var translations = new Dictionary<string, string>
                {
                    { "Calendar &amp; history  ›", "Takvim ve geçmiş  ›" },
                    { "Background apps  ›", "Arka plan  ›" },
                    { "Your time at a glance", "Ekran süreniz" },
                    { "Insights", "Analiz" },
                    { "Review", "İncele" },
                    { "Today", "Bugün" },
                    { "Day", "Gün" },
                    { "Week", "Hafta" },
                    { "Month", "Ay" },
                    { "Categories", "Kategoriler" },
                    { "Apps", "Uygulamalar" },
                    { "Pages", "Sayfalar" },
                    { "Recorded activity", "Etkinlik" },
                    { "‹  Back", "‹  Geri" },
                    { "Save category", "Kategoriyi kaydet" },
                    { "Save review label", "Etiketi kaydet" },
                    { "● Review", "● İncele" },
                    { "Only on this PC", "Yalnız bu bilgisayarda" },
                };
                foreach (var pair in translations)
                    markup = markup.Replace("\"" + pair.Key + "\"", "\"" + pair.Value + "\"");
            }
            return (Window)XamlReader.Parse(markup);
        }

        private void AccessibleDashboard()
        {
            foreach (
                var pair in new Dictionary<string, string>
                {
                    { "PreviousPeriod", Local("Previous period", "Önceki dönem") },
                    { "NextPeriod", Local("Next period", "Sonraki dönem") },
                    { "SettingsButton", Local("Settings", "Ayarlar") },
                    { "CloseButton", Local("Hide ScreenTime", "Gizle") },
                    { "CancelCategory", Local("Cancel", "İptal") },
                    { "RangeBox", Local("Time range", "Dönem") },
                    { "HistoryDate", Local("Selected date", "Tarih") },
                    { "ActivityList", Local("Activity", "Etkinlik") },
                    { "CategoryChoice", Local("Choose category", "Kategori seç") },
                }
            )
                AutomationProperties.SetName(Find<FrameworkElement>(pair.Key), pair.Value);
        }

        private void Welcome()
        {
            var panel = Page(Local("Welcome to ScreenTime", "ScreenTime’a hoş geldiniz"));
            panel.Children.Add(
                Label(
                    Local(
                        "Open the clock in your Windows tray to see your day. Closing the panel keeps tracking active. Pause stops recording.",
                        "Günlük özet için sistem tepsisindeki saate tıklayın. Paneli kapatınca kayıt sürer. Duraklat ile kaydı durdurun."
                    )
                )
            );
            panel.Children.Add(
                Label(
                    Local(
                        "Activity stays encrypted on this PC. Website names, browser titles, private windows and browser resource monitoring are off by default.",
                        "Etkinlik bu bilgisayarda şifrelenir. Site adları, başlıklar, gizli pencereler ve tarayıcı kaynak ölçümleri varsayılan olarak kapalıdır."
                    )
                )
            );
            panel.Children.Add(
                Label(
                    Local(
                        "Open Review to confirm categories. Train your personal model whenever you choose.",
                        "Kategorileri İncele bölümünde onaylayın. Kişisel modelinizi istediğiniz zaman eğitin."
                    )
                )
            );
            ActionButton(panel, Local("See my dashboard", "Özete git"), ReturnToDashboard);
            ActionButton(panel, Local("Privacy & settings", "Gizlilik ve ayarlar"), Settings);
            OpenEditor(panel, "welcome", Welcome);
        }
    }
}

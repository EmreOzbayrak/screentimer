using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ScreenTime
{
    public partial class Program
    {
        private void DeletionPage()
        {
            var panel = Page("Delete recorded data");
            panel.Children.Add(
                Label(
                    "Choose what to erase. Copies in unchecked groups can still contain personal information. New tracking and backups continue according to your preferences."
                )
            );
            var activity = Check("Activity, hourly timeline and diagnostics", false);
            var resources = Check("Resource measurements and sessions", false);
            var learning = Check("Reviews, predictions and both trained models", false);
            var rules = Check("Website and application rules", false);
            var exports = Check(
                "Managed CSV files · reviewed-activities.csv and all-activities.csv",
                false
            );
            var backups = Check("Hourly, daily, manual and legacy recovery files", false);
            var choices = new[] { activity, resources, learning, rules, exports, backups };
            foreach (var choice in choices)
                panel.Children.Add(choice);
            ActionButton(panel, "Select all", () =>
            {
                foreach (var choice in choices)
                    choice.IsChecked = true;
            });
            ActionButton(panel, "Delete selected data", () =>
            {
                var selected = choices
                    .Where(c => c.IsChecked == true)
                    .Select(c => ((TextBlock)c.Content).Text)
                    .ToArray();
                if (selected.Length == 0)
                {
                    Prompt("Select at least one group.", "Delete data", MessageBoxButton.OK);
                    return;
                }
                if (training)
                {
                    Prompt("Wait for training to finish.", "Delete data", MessageBoxButton.OK);
                    return;
                }
                if (
                    Prompt(
                        "Permanently delete these groups?\n\n" + String.Join("\n", selected),
                        "Delete data",
                        MessageBoxButton.YesNo
                    ) != MessageBoxResult.Yes
                )
                    return;
                FinishAutosave();
                try
                {
                    if (
                        activity.IsChecked == true
                        || resources.IsChecked == true
                        || learning.IsChecked == true
                        || rules.IsChecked == true
                    )
                    {
                        var next = state.SaveSnapshot();
                        next.ClearSelected(
                            activity.IsChecked == true,
                            resources.IsChecked == true,
                            learning.IsChecked == true,
                            rules.IsChecked == true
                        );
                        store.Save(next);
                        state = next;
                        trainingMessage = null;
                        previous = null;
                        visits.Reset();
                        tracker.Reset();
                        ResetResources();
                        Refresh();
                    }
                    if (backups.IsChecked == true)
                        ((HistoryStore)store).DeleteBackups();
                    if (exports.IsChecked == true)
                        ReviewExport.DeleteManaged(Path.GetDirectoryName(store.Path));
                    ReturnToDashboard();
                    Notice("Selected data deleted.");
                }
                catch (Exception error)
                {
                    Prompt(
                        "Deletion may be incomplete. Retry the selected groups. " + error.Message,
                        "Delete data",
                        MessageBoxButton.OK
                    );
                }
            }).Foreground = Brush("#F1A0A0");
            OpenEditor(panel, "deletion", DeletionPage);
        }

        private string BackupFolder
        {
            get { return store.Path + ".manual"; }
        }

        private string CreateBackup()
        {
            if (!TrySave())
                throw new IOException(lastError);
            UserStorage.CheckManagedFolder(BackupFolder);
            Directory.CreateDirectory(BackupFolder);
            string file = Path.Combine(
                BackupFolder,
                DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".bin"
            );
            ((HistoryStore)store).Backup(file);
            return file;
        }

        private void RecoveryPage()
        {
            var panel = Page("Encrypted backups");
            panel.Children.Add(
                Label(
                    "Restore activity and learning data for this Windows account. Current preferences are kept. Manual copies stay until history is deleted."
                )
            );
            panel.Children.Add(Label(BackupFolder));
            ActionButton(panel, "Create backup", () =>
            {
                try
                {
                    CreateBackup();
                    RecoveryPage();
                }
                catch (Exception ex)
                {
                    Prompt(ex.Message, "Backup failed", MessageBoxButton.OK);
                }
            });
            string[] manual,
                daily;
            try
            {
                manual = Store.BackupFiles(BackupFolder, true).ToArray();
                daily = store.Snapshots().ToArray();
            }
            catch (Exception error)
            {
                Prompt(error.Message, "Cannot list recovery files", MessageBoxButton.OK);
                return;
            }
            foreach (
                string path in manual
                    .Concat(daily)
                    .Concat(new[] { store.Path + ".bak" })
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
            )
            {
                string kind =
                    manual.Contains(path) ? "Manual"
                    : path.EndsWith(".bak") ? "Hourly"
                    : "Daily";
                ActionButton(panel, kind + " · " + File.GetLastWriteTime(path).ToString("g"), () =>
                    RestoreBackup(path)
                );
            }
            OpenEditor(panel, "recovery", RecoveryPage);
        }

        private void RestoreBackup(string path)
        {
            if (training)
            {
                Prompt("Wait for training to finish.", "Restore", MessageBoxButton.OK);
                return;
            }
            try
            {
                FinishAutosave();
                var saved = ((HistoryStore)store).ReadBackup(path);
                if (
                    Prompt(
                        "Replace activity and model with "
                            + saved.Activities.Count
                            + " rows from "
                            + File.GetLastWriteTime(path).ToString("g")
                            + "? A manual copy of current data will be saved first. Your retention limit still applies.",
                        "Restore backup",
                        MessageBoxButton.YesNo
                    ) != MessageBoxResult.Yes
                )
                    return;
                CreateBackup();
                var restored = state.HeaderCopy();
                restored.Activities = saved.Activities;
                restored.Resources = saved.Resources;
                restored.Sessions = saved.Sessions;
                restored.Timeline = saved.Timeline;
                restored.TrackingEvents = saved.TrackingEvents;
                restored.Reviews = saved.Reviews;
                restored.CategoryWords = saved.CategoryWords;
                restored.Model = saved.Model;
                restored.PreviousModel = saved.PreviousModel;
                restored.PreviousReport = saved.PreviousReport;
                restored.Report = saved.Report;
                restored.PreviousRevision = saved.PreviousRevision;
                restored.TrainedRevision = saved.TrainedRevision;
                restored.ReviewRevision = saved.ReviewRevision;
                restored.TrackEvent("Backup restored", 0);
                FocusRun.Trim(restored, DateTime.Today);
                foreach (var row in restored.Activities)
                    Logic.CompareCategory(restored, row);
                store.Save(restored);
                state = restored;
                trainingMessage = null;
                ResetObservation();
                ReturnToDashboard();
                Notice("Backup restored.");
            }
            catch (Exception error)
            {
                Prompt(error.Message, "Restore failed", MessageBoxButton.OK);
            }
        }
    }
}

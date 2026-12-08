using System;
using System.Linq;
using System.Windows.Controls;

namespace ScreenTime
{
    public partial class Program
    {
        private void ShowTrackingDiagnostics()
        {
            detailApp = null;
            showingBackground = false;
            var panel = new StackPanel();
            panel.Children.Add(Heading("Tracking diagnostics"));
            panel.Children.Add(
                Label(
                    "Startup gaps include time when the PC was off. Skipped samples have no recorded activity. Save durations describe storage performance."
                )
            );
            foreach (var item in state.TrackingEvents.AsEnumerable().Reverse().Take(100))
                panel.Children.Add(
                    Label(
                        item.At.ToString("d MMM HH:mm:ss")
                            + " · "
                            + item.Reason
                            + (item.Seconds > 0 ? " · " + item.Seconds.ToString("0.0") + "s" : "")
                    )
                );
            OpenEditor(panel, "diagnostics", ShowTrackingDiagnostics);
        }
    }
}

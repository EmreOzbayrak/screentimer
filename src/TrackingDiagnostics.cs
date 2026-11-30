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
                    "Recent tracking state changes and delayed samples. Durations describe skipped intervals. This history begins with version 0.3.2."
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
            OpenEditor(panel);
        }
    }
}

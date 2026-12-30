using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace ScreenTime
{
    // Windows leaks a little native memory for every control found through UI Automation, and
    // garbage collection cannot recover it. Walking the browser toolbar every two seconds adds up
    // to tens of megabytes an hour, so controls are kept and only their live values are read again.
    // One instance serves one lookup at a time.
    public sealed class BrowserWindow
    {
        private static readonly TimeSpan Longest = TimeSpan.FromMinutes(1);

        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds
        {
            public int Left,
                Top,
                Right,
                Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr handle, out Bounds bounds);

        private Bounds bounds;
        private IntPtr handle;
        private uint processId;
        private string app;
        private bool checkedMode;
        private BrowserMode mode;
        private AutomationElement proof,
            addressBar;
        private DateTime nextScan;
        private TimeSpan delay;

        public int Scans { get; private set; }

        private void Forget()
        {
            handle = IntPtr.Zero;
            mode = BrowserMode.Unknown;
            proof = addressBar = null;
            nextScan = DateTime.MinValue;
            delay = TimeSpan.Zero;
        }

        // Known windows are searched again every minute. Windows that cannot be recorded yet are
        // retried quickly at first, since a toolbar can still be loading, and then less often.
        public static TimeSpan ScanDelay(bool found, TimeSpan previous)
        {
            if (found)
                return Longest;
            double seconds = Math.Max(2, previous.TotalSeconds * 2);
            return TimeSpan.FromSeconds(Math.Min(Longest.TotalSeconds, seconds));
        }

        // Throws when the window has closed. Callers treat that as an unverified window.
        public BrowserMode Read(
            IntPtr window,
            uint process,
            string name,
            bool checkMode,
            DateTime now,
            out AutomationElement bar
        )
        {
            // Leaving full screen resizes the window and brings a hidden toolbar back.
            Bounds current;
            GetWindowRect(window, out current);
            bool same =
                window == handle
                && process == processId
                && name == app
                && checkMode == checkedMode
                && current.Equals(bounds);
            if (!same)
                Forget();
            if (!same || now >= nextScan || !StillValid())
                Scan(window, process, name, checkMode, now);
            bounds = current;
            bar = addressBar;
            return mode;
        }

        // A normal window stays trusted only while the browser still shows the proof for it.
        private bool StillValid()
        {
            try
            {
                if (addressBar != null && !BrowserPrivacy.IsAddressBar(addressBar))
                    return false;
                return mode != BrowserMode.Normal
                    || (proof != null && BrowserPrivacy.Judge(app, proof) == BrowserMode.Normal);
            }
            catch (ElementNotAvailableException)
            {
                return false;
            }
        }

        private void Scan(IntPtr window, uint process, string name, bool checkMode, DateTime now)
        {
            var previous = delay;
            Forget();
            Scans++;
            var controls = BrowserPrivacy.NativeControls(window);
            if (checkMode)
                mode = BrowserPrivacy.Inspect(name, controls, out proof);
            addressBar = controls.FirstOrDefault(BrowserPrivacy.IsAddressBar);
            handle = window;
            processId = process;
            app = name;
            checkedMode = checkMode;
            delay = ScanDelay(
                checkMode ? mode == BrowserMode.Normal : addressBar != null,
                previous
            );
            nextScan = now + delay;
        }
    }
}

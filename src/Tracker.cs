using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace ScreenTime
{
    public class Snapshot
    {
        public string App = "",
            Title = "",
            Domain = "";
        public IntPtr Handle;
        public uint ProcessId;
        public bool Idle;
        public BrowserMode BrowserMode = BrowserMode.Unknown;
        public bool PrivacyBlocked;
        public DateTime ReadAt;
    }

    public class Tracker
    {
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport(
            "user32.dll",
            CharSet = CharSet.Unicode,
            EntryPoint = "GetWindowTextW",
            ExactSpelling = true
        )]
        static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LastInput info);

        [StructLayout(LayoutKind.Sequential)]
        struct LastInput
        {
            public uint Size;
            public uint Tick;
        }

        private BrowserWindow browser = new BrowserWindow();
        private Task<Snapshot> lookup;
        private DateTime nextLookup = DateTime.MinValue;
        private Snapshot cached;
        private bool lastCapture,
            lastPrivate;

        public void Reset()
        {
            cached = null;
            lookup = null;
            // A lookup that is still running keeps the old one.
            browser = new BrowserWindow();
            nextLookup = DateTime.MinValue;
        }

        public static bool IsIdle(int timeoutSeconds, uint idleMilliseconds, bool inputAvailable)
        {
            return timeoutSeconds != 0
                && (!inputAvailable || idleMilliseconds >= (long)timeoutSeconds * 1000);
        }

        public Snapshot Sample(State state)
        {
            bool captureTitles = state.CaptureTitles,
                includePrivate = state.IncludePrivateWindows;
            if (lastCapture != captureTitles || lastPrivate != includePrivate)
            {
                Reset();
                lastCapture = captureTitles;
                lastPrivate = includePrivate;
            }
            var input = new LastInput { Size = (uint)Marshal.SizeOf(typeof(LastInput)) };
            bool inputAvailable = state.IdleSeconds == 0 || GetLastInputInfo(ref input);
            uint idle = unchecked((uint)Environment.TickCount - input.Tick);
            if (IsIdle(state.IdleSeconds, idle, inputAvailable))
                return new Snapshot { Idle = true };
            var handle = GetForegroundWindow();
            if (handle == IntPtr.Zero)
                return new Snapshot { Idle = true };
            uint pid;
            GetWindowThreadProcessId(handle, out pid);
            try
            {
                using (var process = Process.GetProcessById((int)pid))
                {
                    string app = process.ProcessName;
                    if (app == "ScreenTime" || app == "LockApp" || app == "LogonUI")
                        return new Snapshot { Idle = true };
                    if (
                        state.Excluded.Any(x =>
                            String.Equals(x, app, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                        return new Snapshot { Idle = true };
                    var result = new Snapshot { App = app, Handle = handle };
                    if (lookup != null && lookup.IsCompleted)
                    {
                        if (lookup.Status == TaskStatus.RanToCompletion)
                            cached = lookup.Result;
                        lookup = null;
                    }
                    if (Logic.IsBrowser(app))
                    {
                        if (includePrivate && !captureTitles)
                            return result;
                        if (includePrivate)
                            result.Title = WindowTitle(handle);
                        if (
                            cached != null
                            && cached.Handle == handle
                            && cached.ProcessId == pid
                            && cached.App == app
                            && (!includePrivate || cached.Title == result.Title)
                            && DateTime.UtcNow - cached.ReadAt < TimeSpan.FromSeconds(4)
                        )
                            result = cached;
                        else
                            result.PrivacyBlocked = !includePrivate;
                        if (lookup == null && DateTime.UtcNow >= nextLookup)
                        {
                            var copy = new Snapshot
                            {
                                App = app,
                                Handle = handle,
                                ProcessId = pid,
                            };
                            nextLookup = DateTime.UtcNow.AddSeconds(2);
                            var window = browser;
                            lookup = Task.Run(() =>
                                ReadBrowser(window, copy, captureTitles, includePrivate)
                            );
                        }
                    }
                    return result;
                }
            }
            catch
            {
                return new Snapshot { Idle = true };
            }
        }

        private static Snapshot ReadBrowser(
            BrowserWindow browser,
            Snapshot snapshot,
            bool captureTitles,
            bool includePrivate
        )
        {
            snapshot.PrivacyBlocked = !includePrivate;
            try
            {
                if (includePrivate && !captureTitles)
                    return snapshot;
                // With private recording enabled we can read the title before the
                // optional address lookup. A failed UIA query must not erase it.
                if (includePrivate)
                    snapshot.Title = WindowTitle(snapshot.Handle);
                AutomationElement bar;
                var mode = browser.Read(
                    snapshot.Handle,
                    snapshot.ProcessId,
                    snapshot.App.ToLowerInvariant(),
                    !includePrivate,
                    DateTime.UtcNow,
                    out bar
                );
                if (!includePrivate)
                {
                    snapshot.BrowserMode = mode;
                    snapshot.PrivacyBlocked = !BrowserPrivacy.MayRecord(
                        snapshot.BrowserMode,
                        false
                    );
                }
                if (snapshot.PrivacyBlocked || !captureTitles)
                    return snapshot;
                if (!includePrivate)
                    snapshot.Title = WindowTitle(snapshot.Handle);
                // Only native address controls, never descendants of page documents.
                object pattern;
                if (bar != null && bar.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
                {
                    string value = ((ValuePattern)pattern).Current.Value;
                    Uri url;
                    if (
                        !value.Contains(" ")
                        && Uri.TryCreate(
                            value.Contains("://") ? value : "https://" + value,
                            UriKind.Absolute,
                            out url
                        )
                        && (url.Scheme == "http" || url.Scheme == "https")
                        && url.Host.Contains(".")
                    )
                        snapshot.Domain = url.Host.ToLowerInvariant().StartsWith("www.")
                            ? url.Host.ToLowerInvariant().Substring(4)
                            : url.Host.ToLowerInvariant();
                }
            }
            catch
            {
                if (snapshot.PrivacyBlocked)
                    snapshot.Title = "";
                snapshot.Domain = "";
            }
            finally
            {
                snapshot.ReadAt = DateTime.UtcNow;
            }
            return snapshot;
        }

        private static string WindowTitle(IntPtr handle)
        {
            var title = new StringBuilder(1024);
            GetWindowText(handle, title, title.Capacity);
            return title.ToString();
        }
    }
}

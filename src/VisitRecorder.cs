using System;
using System.Collections.Generic;
using System.Linq;

namespace ScreenTime
{
    // Short foreground sessions stay in memory until they qualify.
    public class VisitRecorder
    {
        // The one-time migration keeps its original threshold; changing the setting
        // only affects new observations, never previously recorded history.
        private const double LegacyMinimumSeconds = 10;
        private string app;
        private Snapshot page;
        private double appSeconds,
            pageSeconds;
        private int pageStart;
        private readonly List<Tuple<DateTime, double>> pending =
            new List<Tuple<DateTime, double>>();
        private readonly Dictionary<Activity, double[]> pageCredit =
            new Dictionary<Activity, double[]>();

        public void Reset()
        {
            app = null;
            appSeconds = 0;
            pending.Clear();
            ResetPage();
        }

        private void ResetPage()
        {
            page = null;
            pageSeconds = 0;
            pageStart = pending.Count;
            pageCredit.Clear();
        }

        private bool SamePage(Snapshot sample)
        {
            return page != null
                && page.Handle == sample.Handle
                && page.Title == sample.Title
                && (
                    String.IsNullOrEmpty(page.Domain)
                    || String.IsNullOrEmpty(sample.Domain)
                    || page.Domain == sample.Domain
                );
        }

        public void Add(State state, DateTime end, double seconds, Snapshot sample)
        {
            if (
                sample == null
                || sample.Idle
                || sample.PrivacyBlocked
                || (
                    Logic.IsBrowser(sample.App)
                    && !BrowserPrivacy.MayRecord(sample.BrowserMode, state.IncludePrivateWindows)
                )
                || seconds <= 0
                || seconds > 10
                || state.Excluded.Any(x =>
                    String.Equals(x, sample.App, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                Reset();
                return;
            }
            if (app != sample.App)
            {
                Reset();
                app = sample.App;
            }
            bool namedPage =
                state.CaptureTitles
                && Logic.IsBrowser(app)
                && (!String.IsNullOrEmpty(sample.Title) || !String.IsNullOrEmpty(sample.Domain));
            if (namedPage)
            {
                if (!SamePage(sample))
                {
                    ResetPage();
                    page = new Snapshot
                    {
                        Handle = sample.Handle,
                        Title = sample.Title,
                        Domain = sample.Domain,
                    };
                }
                if (!String.IsNullOrEmpty(sample.Domain))
                    page.Domain = sample.Domain;
                pageSeconds += seconds;
            }
            else
                ResetPage();

            // Keep a continuous browser run even if its individual pages never qualify.
            // Until the app qualifies, no rows or page names enter the saved history.
            bool waitingForApp = appSeconds == 0 || appSeconds < state.MinimumLogSeconds;
            appSeconds += seconds;
            if (waitingForApp)
            {
                pending.Add(Tuple.Create(end, seconds));
                if (appSeconds < state.MinimumLogSeconds)
                    return;
            }
            bool qualifiedPage = namedPage && pageSeconds >= state.MinimumLogSeconds;
            string title = qualifiedPage ? page.Title : "",
                domain = qualifiedPage ? page.Domain : "";
            if (waitingForApp)
            {
                // Only the tail of the buffered run belongs to the current page.
                for (int i = 0; i < pending.Count; i++)
                {
                    var interval = pending[i];
                    FocusRun.Record(state, app, interval.Item1, interval.Item2);
                    bool onPage = namedPage && i >= pageStart;
                    Logic.Record(
                        state,
                        interval.Item1,
                        interval.Item2,
                        app,
                        onPage ? title : "",
                        onPage ? domain : "",
                        onPage && !qualifiedPage ? pageCredit : null
                    );
                }
                pending.Clear();
            }
            else
            {
                FocusRun.Record(state, app, end, seconds);
                Logic.Record(
                    state,
                    end,
                    seconds,
                    app,
                    title,
                    domain,
                    namedPage && !qualifiedPage ? pageCredit : null
                );
            }
            if (qualifiedPage && pageCredit.Count > 0)
            {
                // These seconds already contributed to the ring. Move only this visit's share.
                foreach (var credit in pageCredit)
                {
                    if (!state.Activities.Contains(credit.Key))
                        continue;
                    int first = Array.FindIndex(credit.Value, n => n > 0);
                    var target = Logic.ActivityRow(
                        state,
                        credit.Key.Day,
                        app,
                        title,
                        domain,
                        first + 1
                    );
                    if (target.Hourly == null)
                        target.Hourly = new double[24];
                    for (int h = 0; h < 24; h++)
                    {
                        credit.Key.Hourly[h] -= credit.Value[h];
                        target.Hourly[h] += credit.Value[h];
                    }
                    double moved = credit.Value.Sum();
                    credit.Key.Seconds -= moved;
                    target.Seconds += moved;
                    if (credit.Key.Seconds < 0.000001)
                        state.Activities.Remove(credit.Key);
                }
                pageCredit.Clear();
            }
        }

        public static int CleanLegacyHistory(State state)
        {
            if (state.BrowserVisitFilterVersion >= 1)
                return 0;
            int removed = state.Activities.RemoveAll(a =>
                Logic.IsBrowser(a.App)
                && a.Seconds < LegacyMinimumSeconds
                && (!String.IsNullOrEmpty(a.Title) || !String.IsNullOrEmpty(a.Domain))
            );
            state.BrowserVisitFilterVersion = 1;
            return removed;
        }

        public static int CleanLegacyApps(State state)
        {
            if (state.AppVisitFilterVersion >= 1)
                return 0;
            var shortApps = state
                .Activities.GroupBy(a => new { a.Day, a.App })
                .Where(g => g.Sum(a => a.Seconds) < LegacyMinimumSeconds)
                .SelectMany(g => g)
                .ToList();
            int removed = state.Activities.RemoveAll(a => shortApps.Contains(a));
            state.AppVisitFilterVersion = 1;
            return removed;
        }
    }
}

using System;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;

namespace ScreenTime
{
    [DataContract]
    public sealed class FocusRun
    {
        [DataMember]
        public string App;

        [DataMember]
        public DateTime Start;

        [DataMember]
        public double Seconds;
        public DateTime End
        {
            get { return Start.AddSeconds(Seconds); }
        }

        public FocusRun Copy()
        {
            return (FocusRun)MemberwiseClone();
        }

        public static void Record(State state, string app, DateTime end, double seconds)
        {
            DateTime start = end.AddSeconds(-seconds);
            while (start < end)
            {
                var stop = end < start.Date.AddDays(1) ? end : start.Date.AddDays(1);
                var run = state.Timeline.LastOrDefault();
                if (
                    run == null
                    || run.App != app
                    || run.Start.Date != start.Date
                    || Math.Abs((start - run.End).TotalSeconds) > 0.25
                )
                {
                    run = new FocusRun { App = app, Start = start };
                    state.Timeline.Add(run);
                }
                run.Seconds += (stop - start).TotalSeconds;
                start = stop;
            }
        }

        public double Overlap(DateTime hour)
        {
            var limit =
                hour >= DateTime.MaxValue.AddHours(-1) ? DateTime.MaxValue : hour.AddHours(1);
            return Math.Max(
                0,
                ((End < limit ? End : limit) - (Start > hour ? Start : hour)).TotalSeconds
            );
        }

        public static bool Trim(State state, DateTime today)
        {
            if (state.RetentionDays < 1 || state.RetentionDays > 3650)
                return false;
            var cutoff = today.Date.AddDays(1 - state.RetentionDays);
            string key = cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int count = state.Activities.RemoveAll(a => String.CompareOrdinal(a.Day, key) < 0);
            count += state.Resources.RemoveAll(a => String.CompareOrdinal(a.Day, key) < 0);
            count += state.Sessions.RemoveAll(a => String.CompareOrdinal(a.Day, key) < 0);
            count += state.Timeline.RemoveAll(a => a.Start < cutoff);
            count += state.TrackingEvents.RemoveAll(a => a.At < cutoff);
            return count > 0;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace ScreenTime
{
    [DataContract]
    public class Activity
    {
        [DataMember]
        public string Day;

        [DataMember]
        public string App;

        [DataMember]
        public string Title;

        [DataMember]
        public string Domain;

        [DataMember]
        public string Category;

        [DataMember(EmitDefaultValue = false)]
        public string ReviewedCategory;

        [DataMember(EmitDefaultValue = false)]
        public string ModelCategory;

        [DataMember(EmitDefaultValue = false)]
        public double ModelConfidence;

        public bool NeedsCategoryReview
        {
            get
            {
                return ReviewedCategory == null
                    && Logic.Categories.Contains(ModelCategory)
                    && (ModelCategory != Category || ModelConfidence < 0.35);
            }
        }

        [DataMember]
        public double Seconds;

        [DataMember(EmitDefaultValue = false)]
        public int HourPlusOne;

        [DataMember(EmitDefaultValue = false)]
        public double[] Hourly;

        [DataMember(EmitDefaultValue = false)]
        public bool AwaitingResources;

        [DataMember(EmitDefaultValue = false)]
        public bool FromForegroundSamples;

        public Activity SaveSnapshot()
        {
            var copy = (Activity)MemberwiseClone();
            if (Hourly != null)
                copy.Hourly = (double[])Hourly.Clone();
            return copy;
        }
    }

    [DataContract]
    public class Goal
    {
        [DataMember]
        public string Name;

        [DataMember]
        public double Hours;

        [DataMember]
        public int Minutes;
    }

    [DataContract]
    public class State
    {
        [DataMember]
        public List<Activity> Activities = new List<Activity>();

        [DataMember]
        public Dictionary<string, string> Rules = new Dictionary<string, string>();

        [DataMember]
        public List<string> Excluded = new List<string>();

        [DataMember]
        public List<Goal> Goals = new List<Goal>
        {
            new Goal
            {
                Name = "Finish a short course",
                Hours = 20,
                Minutes = 30,
            },
            new Goal
            {
                Name = "Build a personal project",
                Hours = 40,
                Minutes = 45,
            },
            new Goal
            {
                Name = "Start learning a language",
                Hours = 60,
                Minutes = 20,
            },
        };

        [DataMember]
        public int IdleSeconds = 60;

        [DataMember]
        public int MinimumLogSeconds = 10;

        [DataMember]
        public bool CaptureTitles = false;

        [DataMember]
        public bool IncludePrivateWindows = false;

        [DataMember]
        public bool CollectBrowserResources = false;

        [DataMember]
        public int PrivacyVersion;

        [DataMember]
        public int BrowserVisitFilterVersion;

        [DataMember]
        public int AppVisitFilterVersion;

        [DataMember]
        public List<ResourceUsage> Resources = new List<ResourceUsage>();

        [DataMember]
        public List<ResourceUsage> Sessions = new List<ResourceUsage>();

        [DataMember]
        public bool StartupEnabled;

        [DataMember]
        public bool AutoExportReviewedLogs;

        [DataMember]
        public int StartupVersion;

        [DataMember]
        public long StorageRevision;

        [DataMember(EmitDefaultValue = false)]
        public DateTime LastSavedAt;

        [DataMember]
        public Dictionary<string, TrainingReview> Reviews =
            new Dictionary<string, TrainingReview>();

        [DataMember]
        public PersonalModel Model;

        [DataMember(EmitDefaultValue = false)]
        public Dictionary<string, string> CategoryWords;

        [DataMember]
        public long ReviewRevision,
            TrainedRevision;

        [DataMember]
        public List<TrackingEvent> TrackingEvents = new List<TrackingEvent>();

        public void TrackEvent(string reason, double seconds)
        {
            TrackingEvents.Add(
                new TrackingEvent
                {
                    At = DateTime.Now,
                    Reason = reason,
                    Seconds = seconds,
                }
            );
            if (TrackingEvents.Count > 1000)
                TrackingEvents.RemoveRange(0, TrackingEvents.Count - 1000);
        }

        public void Remember(TrainingReview review, DateTime edited)
        {
            review.EditedDay = edited.ToString(
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture
            );
            review.Revision = ++ReviewRevision;
            review.Relabeled = Reviews.ContainsKey(review.Key);
            Reviews[review.Key] = review;
        }

        public State HeaderCopy()
        {
            var copy = (State)MemberwiseClone();
            copy.Activities = new List<Activity>();
            copy.Resources = new List<ResourceUsage>();
            copy.Sessions = new List<ResourceUsage>();
            return copy;
        }

        public void ClearHistory()
        {
            ClearSelected(true, true, true, true);
        }

        public void ClearSelected(bool activity, bool resources, bool learning, bool rules)
        {
            if (activity)
            {
                TrackingEvents.Clear();
                Activities.Clear();
                Timeline.Clear();
            }
            if (resources)
            {
                Resources.Clear();
                Sessions.Clear();
            }
            if (rules)
                Rules.Clear();
            if (learning)
            {
                Reviews = new Dictionary<string, TrainingReview>();
                CategoryWords = null;
                Model = PreviousModel = null;
                Report = PreviousReport = null;
                ReviewRevision = TrainedRevision = PreviousRevision = 0;
                foreach (var row in Activities)
                {
                    row.ReviewedCategory = row.ModelCategory = null;
                    row.ModelConfidence = 0;
                    row.AwaitingResources = false;
                }
            }
        }

        [DataMember]
        public PersonalModel PreviousModel;

        [DataMember]
        public long PreviousRevision;

        [DataMember]
        public ModelReport Report,
            PreviousReport;

        [DataMember]
        public int RetentionDays;

        [DataMember]
        public List<FocusRun> Timeline = new List<FocusRun>();

        [DataMember]
        public bool Welcomed,
            LightTheme;

        [DataMember]
        public string Language;

        public State SaveSnapshot()
        {
            var copy = SnapshotWithoutUsage();
            copy.Resources = Resources.Select(r => r.SaveSnapshot()).ToList();
            copy.Sessions = Sessions.Select(r => r.SaveSnapshot()).ToList();
            return copy;
        }

        // Digests of blocks this snapshot shares with the live state because they are already
        // saved. Tracking may still change those rows, so saving must not read them.
        internal Dictionary<int, byte[]> SavedBlocks;

        internal State SnapshotWithoutUsage()
        {
            var copy = (State)MemberwiseClone();
            copy.Activities = Activities.Select(a => a.SaveSnapshot()).ToList();
            copy.Rules = new Dictionary<string, string>(Rules);
            copy.Reviews = new Dictionary<string, TrainingReview>(Reviews);
            copy.CategoryWords =
                CategoryWords == null ? null : new Dictionary<string, string>(CategoryWords);
            copy.Excluded = new List<string>(Excluded);
            copy.Goals = Goals
                .Select(g => new Goal
                {
                    Name = g.Name,
                    Hours = g.Hours,
                    Minutes = g.Minutes,
                })
                .ToList();
            copy.TrackingEvents = new List<TrackingEvent>(TrackingEvents);
            copy.Timeline = Timeline.Select(r => r.Copy()).ToList();
            // Reviews and models are replaced when edited or trained, never mutated.
            return copy;
        }

        [OnDeserializing]
        private void Defaults(StreamingContext context)
        {
            IdleSeconds = 60;
            MinimumLogSeconds = 10;
        }

        private static string Share(Dictionary<string, string> shared, string text)
        {
            string existing;
            if (shared.TryGetValue(text, out existing))
                return existing;
            return shared[text] = text;
        }

        public void Normalize()
        {
            if (Timeline == null)
                Timeline = new List<FocusRun>();
            if (RetentionDays < 0 || RetentionDays > 3650)
                RetentionDays = 0;
            if (TrackingEvents == null)
                TrackingEvents = new List<TrackingEvent>();
            if (Activities == null)
                Activities = new List<Activity>();
            if (Resources == null)
                Resources = new List<ResourceUsage>();
            if (Sessions == null)
                Sessions = new List<ResourceUsage>();
            if (Rules == null)
                Rules = new Dictionary<string, string>();
            if (Excluded == null)
                Excluded = new List<string>();
            if (Goals == null)
                Goals = new List<Goal>();
            if (IdleSeconds != 0 && IdleSeconds < 30)
                IdleSeconds = 60;
            IdleSeconds = Math.Min(3600, IdleSeconds);
            if (MinimumLogSeconds < 0)
                MinimumLogSeconds = 10;
            MinimumLogSeconds = Math.Min(3600, MinimumLogSeconds);
            Activities.RemoveAll(a =>
                a == null
                || String.IsNullOrEmpty(a.App)
                || String.IsNullOrEmpty(a.Day)
                || Double.IsNaN(a.Seconds)
                || Double.IsInfinity(a.Seconds)
                || a.Seconds < 0
            );
            if (Reviews == null)
            {
                Reviews = new Dictionary<string, TrainingReview>();
                foreach (
                    var a in Activities
                        .Where(a => Logic.Categories.Contains(a.ReviewedCategory))
                        .OrderBy(a => a.Day)
                )
                    Remember(
                        TrainingReview.From(a.App, a.Domain, a.Title, a.ReviewedCategory),
                        DateTime.Today.AddDays(-1)
                    );
            }
            Resources.RemoveAll(r =>
                r == null || String.IsNullOrEmpty(r.App) || String.IsNullOrEmpty(r.Day)
            );
            Sessions.RemoveAll(r =>
                r == null
                || String.IsNullOrEmpty(r.App)
                || String.IsNullOrEmpty(r.Day)
                || String.IsNullOrEmpty(r.SessionId)
            );
            // Loading creates separate copies of the same few names and dates for every row.
            var shared = new Dictionary<string, string>();
            foreach (var row in Resources.Concat(Sessions))
            {
                row.Day = Share(shared, row.Day);
                row.App = Share(shared, row.App);
            }
            foreach (var row in Activities)
            {
                row.Day = Share(shared, row.Day);
                row.App = Share(shared, row.App);
            }
            Goals.RemoveAll(g =>
                g == null
                || String.IsNullOrWhiteSpace(g.Name)
                || Double.IsNaN(g.Hours)
                || Double.IsInfinity(g.Hours)
                || g.Hours < 0.5
                || g.Hours > 10000
                || g.Minutes < 1
                || g.Minutes > 720
            );
            foreach (
                var key in Rules.Keys.Where(k => !Logic.Categories.Contains(Rules[k])).ToList()
            )
                Rules.Remove(key);
            foreach (var activity in Activities)
                if (Logic.Categories.Contains(activity.ReviewedCategory))
                    activity.Category = activity.ReviewedCategory;
                else if (!Logic.Categories.Contains(activity.Category))
                    activity.Category = Logic.Classify(
                        this,
                        activity.App,
                        activity.Title,
                        activity.Domain
                    );
            Excluded = Excluded.Where(x => !String.IsNullOrWhiteSpace(x)).ToList();
            if (PrivacyVersion < 1)
            {
                CaptureTitles = false;
                IncludePrivateWindows = false;
                CollectBrowserResources = false;
                PrivacyVersion = 1;
            }
        }
    }

    public class Store
    {
        public readonly string Path;
        public string Warning;
        public string CheckpointWarning { get; protected set; }
        private static readonly byte[] Header = Encoding.ASCII.GetBytes("SCREEN-TIME-DPAPI-1\n");

        public Store(string path)
        {
            Path = path;
        }

        public static bool IsEncrypted(byte[] bytes)
        {
            return bytes.Length >= Header.Length && bytes.Take(Header.Length).SequenceEqual(Header);
        }

        protected static byte[] Protect(byte[] bytes)
        {
            return Header
                .Concat(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser))
                .ToArray();
        }

        protected static byte[] Unprotect(byte[] bytes)
        {
            return ProtectedData.Unprotect(
                bytes.Skip(Header.Length).ToArray(),
                null,
                DataProtectionScope.CurrentUser
            );
        }

        public string SnapshotDirectory
        {
            get { return Path + ".snapshots"; }
        }

        public static IEnumerable<string> BackupFiles(
            string folder,
            bool manual,
            bool includePending = false
        )
        {
            UserStorage.CheckManagedFolder(folder);
            if (!Directory.Exists(folder))
                yield break;
            string pattern = manual ? @"^\d{8}-\d{6}-\d{3}\.bin" : @"^\d{4}-\d{2}-\d{2}\.bin";
            pattern += includePending ? @"(?:\.tmp)?\z" : @"\z";
            foreach (var file in Directory.GetFiles(folder, "*.bin*").OrderByDescending(p => p))
                if (
                    System.Text.RegularExpressions.Regex.IsMatch(
                        System.IO.Path.GetFileName(file),
                        pattern
                    )
                )
                    yield return file;
        }

        public IEnumerable<string> Snapshots()
        {
            return BackupFiles(SnapshotDirectory, false);
        }

        public virtual State Load()
        {
            Exception failure = null;
            Warning = null;
            State primary = ReadCandidate(Path, ref failure);
            string temp = Path + ".tmp";
            State pending = ReadCandidate(temp, ref failure);
            if (
                pending != null
                && (
                    primary == null
                    || pending.StorageRevision > primary.StorageRevision
                    || (
                        pending.StorageRevision == 0
                        && primary.StorageRevision == 0
                        && File.GetLastWriteTimeUtc(temp) >= File.GetLastWriteTimeUtc(Path)
                    )
                )
            )
            {
                // The flushed file is itself the recovery copy. Never truncate it to reserialize it.
                if (primary == null)
                    PreserveUnreadablePrimary();
                if (File.Exists(Path))
                    File.Replace(temp, Path, primary == null ? null : Path + ".bak");
                else
                    File.Move(temp, Path);
                Warning = "Recovered the last interrupted save.";
                SecureExistingFiles();
                return pending;
            }
            if (primary != null)
            {
                SecureExistingFiles();
                return primary;
            }
            foreach (string candidate in new[] { Path + ".bak" }.Concat(Snapshots()))
            {
                State result = ReadCandidate(candidate, ref failure);
                if (result == null)
                    continue;
                PreserveUnreadablePrimary();
                Warning =
                    "History recovered from "
                    + System.IO.Path.GetFileName(candidate)
                    + ". Some recent activity may be missing.";
                Save(result, false);
                return result;
            }
            if (failure == null)
                return new State { PrivacyVersion = 1 };
            throw new InvalidDataException(
                "History could not be decrypted or recovered. Sign in with the Windows account that created it. Original files were not overwritten.",
                failure
            );
        }

        private State ReadCandidate(string path, ref Exception failure)
        {
            try
            {
                return Read(path);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (InvalidDataException ex)
            {
                failure = ex;
            }
            catch (CryptographicException ex)
            {
                failure = ex;
            }
            catch (SerializationException ex)
            {
                failure = ex;
            }
            catch (System.Xml.XmlException ex)
            {
                failure = ex;
            }
            return null;
        }

        private void PreserveUnreadablePrimary()
        {
            if (!File.Exists(Path))
                return;
            byte[] bytes = File.ReadAllBytes(Path);
            File.WriteAllBytes(
                Path + ".unreadable-" + Guid.NewGuid().ToString("N"),
                IsEncrypted(bytes) ? bytes : Protect(bytes)
            );
        }

        private State Read(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            using (var stream = new MemoryStream(IsEncrypted(bytes) ? Unprotect(bytes) : bytes))
            {
                var data = (State)new DataContractJsonSerializer(typeof(State)).ReadObject(stream);
                if (data == null)
                    throw new InvalidDataException();
                data.Normalize();
                return data;
            }
        }

        public virtual State Snapshot(State state)
        {
            return state.SaveSnapshot();
        }

        public virtual void Save(State state)
        {
            Save(state, true);
        }

        private void Save(State state, bool checkpoint)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            var temp = Path + ".tmp";
            state.StorageRevision++;
            using (var stream = new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(State)).WriteObject(stream, state);
                byte[] encrypted = Protect(stream.ToArray());
                using (
                    var file = new FileStream(
                        temp,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None
                    )
                )
                {
                    file.Write(encrypted, 0, encrypted.Length);
                    file.Flush(true);
                }
            }
            if (File.Exists(Path))
                File.Replace(temp, Path, Path + ".bak");
            else
                File.Move(temp, Path);
            SecureExistingFiles();
            if (checkpoint)
            {
                try
                {
                    CreateCheckpoint();
                    CheckpointWarning = null;
                }
                catch (IOException ex)
                {
                    CheckpointWarning = ex.Message;
                }
                catch (UnauthorizedAccessException ex)
                {
                    CheckpointWarning = ex.Message;
                }
            }
        }

        protected void CreateCheckpoint()
        {
            UserStorage.CheckManagedFolder(SnapshotDirectory);
            string checkpoint = System.IO.Path.Combine(
                SnapshotDirectory,
                DateTime.Today.ToString(
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture
                ) + ".bin"
            );
            if (File.Exists(checkpoint))
                return;
            // The primary was just committed from the in-memory state and is already encrypted.
            Directory.CreateDirectory(SnapshotDirectory);
            string temp = checkpoint + ".tmp";
            File.Copy(Path, temp, true);
            File.Move(temp, checkpoint);
            foreach (string old in Snapshots().Skip(30))
                File.Delete(old);
        }

        public virtual void DeleteHistory(State state)
        {
            state.ClearHistory();
            Save(state, false);
            Save(state, false);
            foreach (string file in BackupFiles(SnapshotDirectory, false, true))
                File.Delete(file);
            foreach (
                string file in Directory.GetFiles(
                    System.IO.Path.GetDirectoryName(Path),
                    System.IO.Path.GetFileName(Path) + ".unreadable-*"
                )
            )
                File.Delete(file);
        }

        private void SecureExistingFiles()
        {
            string directory = System.IO.Path.GetDirectoryName(Path),
                name = System.IO.Path.GetFileName(Path);
            foreach (string file in Directory.GetFiles(directory, name + "*"))
            {
                string suffix = file.Substring(Path.Length);
                if (
                    suffix != ""
                    && suffix != ".bak"
                    && suffix != ".tmp"
                    && !suffix.StartsWith(".unreadable-")
                )
                    continue;
                using (var stream = File.OpenRead(file))
                using (var reader = new BinaryReader(stream))
                    if (IsEncrypted(reader.ReadBytes(Header.Length)))
                        continue;
                byte[] data = File.ReadAllBytes(file);
                string encryptedTemp = file + ".encrypting";
                File.WriteAllBytes(encryptedTemp, Protect(data));
                File.Replace(encryptedTemp, file, null);
            }
        }
    }

    public static class Logic
    {
        public static readonly string[] Categories =
        {
            "Work",
            "Education",
            "Fun",
            "Social",
            "Other",
        };

        public static List<string> ParseExclusions(string text)
        {
            return text.Split(',')
                .Select(x => x.Trim())
                .Select(x =>
                    x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        ? x.Substring(0, x.Length - 4)
                        : x
                )
                .Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static string RuleKey(string app, string domain)
        {
            return String.IsNullOrEmpty(domain)
                ? "app:" + app.ToLowerInvariant()
                : "site:" + domain.ToLowerInvariant();
        }

        public static string Classify(
            State state,
            string app,
            string title,
            string domain,
            TrainingReview context = null
        )
        {
            string category;
            TrainingReview input = null,
                reviewed;
            if (state.Reviews.Count > 0 || state.Model != null)
            {
                input = context ?? TrainingReview.From(app, domain, title, null);
                if (state.Reviews.TryGetValue(input.Key, out reviewed))
                    return reviewed.Label;
            }
            if (state.Rules.TryGetValue(RuleKey(app, domain), out category))
                return category;
            if (state.Rules.TryGetValue(RuleKey(app, ""), out category))
                return category;
            if (state.Model != null)
            {
                category = state.Model.Predict(input);
                if (category != null)
                    return category;
            }
            string text = (app + " " + title + " " + domain).ToLowerInvariant();
            if (
                Contains(
                    text,
                    "coursera",
                    "udemy",
                    "khanacademy",
                    "edx.org",
                    "duolingo",
                    "wikipedia",
                    "tutorial",
                    "lecture",
                    "learn.microsoft",
                    "documentation",
                    "stackoverflow"
                )
            )
                return "Education";
            if (
                Contains(
                    text,
                    "youtube",
                    "netflix",
                    "twitch",
                    "spotify",
                    "steam",
                    "epicgames",
                    "roblox",
                    "minecraft",
                    "overwatch",
                    "disneyplus",
                    "primevideo"
                )
            )
                return "Fun";
            if (
                Contains(
                    text,
                    "discord",
                    "whatsapp",
                    "telegram",
                    "instagram",
                    "facebook",
                    "reddit",
                    "tiktok",
                    "messenger",
                    "twitter",
                    "x.com"
                )
            )
                return "Social";
            if (
                Contains(
                    text,
                    "code",
                    "devenv",
                    "rider",
                    "pycharm",
                    "excel",
                    "winword",
                    "powerpnt",
                    "outlook",
                    "notion",
                    "figma",
                    "slack",
                    "teams",
                    "github",
                    "docs.google",
                    "sheets.google",
                    "codex"
                )
            )
                return "Work";
            return "Other";
        }

        private static bool Contains(string text, params string[] terms)
        {
            return terms.Any(text.Contains);
        }

        public static bool IsBrowser(string app)
        {
            return new[]
            {
                "chrome",
                "msedge",
                "firefox",
                "librewolf",
                "brave",
                "opera",
                "vivaldi",
                "arc",
            }.Contains(app.ToLowerInvariant());
        }

        internal static Activity ActivityRow(
            State state,
            string day,
            string app,
            string title,
            string domain,
            int hourPlusOne = 0
        )
        {
            var row = state.Activities.LastOrDefault(a =>
                !a.FromForegroundSamples
                && a.Day == day
                && a.App == app
                && a.Title == title
                && a.Domain == domain
            );
            if (row == null)
            {
                row = new Activity
                {
                    Day = day,
                    App = app,
                    Title = title,
                    Domain = domain,
                    HourPlusOne = hourPlusOne,
                };
                var input = TrainingReview.ForActivity(state, row, null);
                row.Category = Classify(state, app, title, domain, input);
                row.AwaitingResources =
                    state.Model != null
                    && !IsBrowser(app)
                    && !input.Context.Any(c => !c.StartsWith("time:"));
                CompareCategory(state, row);
                state.Activities.Add(row);
            }
            return row;
        }

        public static void RefreshResourceContext(State state, string app, DateTime date)
        {
            if (state.Model == null || String.IsNullOrEmpty(app) || IsBrowser(app))
                return;
            string day = date.ToString(
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture
            );
            var row = state.Activities.LastOrDefault(a =>
                a.AwaitingResources && a.App == app && a.Day == day
            );
            if (row == null)
                return;
            var input = TrainingReview.ForActivity(state, row, null);
            if (!input.Context.Any(c => !c.StartsWith("time:")))
                return;
            row.AwaitingResources = false;
            if (row.ReviewedCategory != null || state.Reviews.ContainsKey(input.Key))
                return;
            row.Category = Classify(state, app, row.Title, row.Domain, input);
            CompareCategory(state, row);
        }

        public static void CompareCategory(State state, Activity row)
        {
            CategoryPrediction prediction = null;
            if (!row.FromForegroundSamples && row.ReviewedCategory == null && state.Model != null)
            {
                var input = TrainingReview.ForActivity(state, row, null);
                if (!state.Reviews.ContainsKey(input.Key))
                    prediction = state.Model.PredictDetails(input);
            }
            row.ModelCategory = prediction == null ? null : prediction.Category;
            row.ModelConfidence = prediction == null ? 0 : prediction.Confidence;
        }

        public static void Record(
            State state,
            DateTime end,
            double seconds,
            string app,
            string title,
            string domain
        )
        {
            Record(state, end, seconds, app, title, domain, null);
        }

        internal static void Record(
            State state,
            DateTime end,
            double seconds,
            string app,
            string title,
            string domain,
            Dictionary<Activity, double[]> pageCredit
        )
        {
            if (
                seconds <= 0
                || seconds > 10
                || state.Excluded.Any(x =>
                    String.Equals(x, app, StringComparison.OrdinalIgnoreCase)
                )
            )
                return;
            if (!state.CaptureTitles)
            {
                title = "";
                domain = "";
            }
            // Split intervals at midnight rather than assigning a whole interval to the next day.
            DateTime start = end.AddSeconds(-seconds);
            while (start < end)
            {
                var boundary = start.Date.AddHours(start.Hour + 1);
                var stop = end < boundary ? end : boundary;
                string day = start.ToString(
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture
                );
                var row = ActivityRow(state, day, app, title, domain, start.Hour + 1);
                double part = (stop - start).TotalSeconds;
                row.Seconds += part;
                if (row.Hourly == null)
                    row.Hourly = new double[24];
                row.Hourly[start.Hour] += part;
                if (pageCredit != null)
                {
                    double[] credited;
                    if (!pageCredit.TryGetValue(row, out credited))
                        pageCredit[row] = credited = new double[24];
                    credited[start.Hour] += part;
                }
                start = stop;
            }
        }

        public static DateTime Project(DateTime today, double hours, int minutes)
        {
            if (hours <= 0 || minutes <= 0)
                throw new ArgumentOutOfRangeException();
            return today.Date.AddDays(Math.Ceiling(hours * 60 / minutes) - 1);
        }

        public static string Duration(double seconds)
        {
            var minutes = (int)(seconds / 60);
            if (minutes < 1)
                return ((int)seconds) + "s";
            return minutes < 60 ? minutes + "m" : (minutes / 60) + "h " + (minutes % 60) + "m";
        }
    }
}

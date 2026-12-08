using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Xml;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace ScreenTime
{
    // Use the SQLite library shipped with Windows. Only ciphertext crosses the native boundary.
    internal sealed class HistoryDatabase : IDisposable
    {
        private IntPtr db;
        private const string Library = "winsqlite3.dll";

        [DllImport(
            Library,
            CallingConvention = CallingConvention.Cdecl,
            CharSet = CharSet.Unicode,
            ExactSpelling = true
        )]
        static extern int sqlite3_open16(string path, out IntPtr db);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);

        [DllImport(
            Library,
            CallingConvention = CallingConvention.Cdecl,
            CharSet = CharSet.Unicode,
            ExactSpelling = true
        )]
        static extern int sqlite3_prepare16_v2(
            IntPtr db,
            string sql,
            int length,
            out IntPtr statement,
            IntPtr tail
        );

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_bind_blob(
            IntPtr statement,
            int index,
            byte[] bytes,
            int size,
            IntPtr destructor
        );

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr statement);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr statement);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_blob(IntPtr statement, int column);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_column_bytes(IntPtr statement, int column);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_errmsg16(IntPtr db);

        public HistoryDatabase(string path)
        {
            try
            {
                Check(sqlite3_open16(path, out db));
                Execute("PRAGMA trusted_schema=OFF");
                Execute("PRAGMA synchronous=FULL");
                Execute("PRAGMA secure_delete=ON");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void Check(int code)
        {
            if (code != 0)
                throw new IOException(
                    "SQLite " + code + " · " + Marshal.PtrToStringUni(sqlite3_errmsg16(db))
                );
        }

        public byte[] Execute(string sql, byte[] data = null)
        {
            IntPtr statement;
            Check(sqlite3_prepare16_v2(db, sql, -1, out statement, IntPtr.Zero));
            try
            {
                if (data != null)
                    Check(sqlite3_bind_blob(statement, 1, data, data.Length, new IntPtr(-1)));
                int code = sqlite3_step(statement);
                if (code == 101)
                    return null;
                if (code != 100)
                    Check(code);
                IntPtr value = sqlite3_column_blob(statement, 0);
                if (value == IntPtr.Zero)
                    return null;
                var bytes = new byte[sqlite3_column_bytes(statement, 0)];
                Marshal.Copy(value, bytes, 0, bytes.Length);
                return bytes;
            }
            finally
            {
                sqlite3_finalize(statement);
            }
        }

        public void Dispose()
        {
            if (db != IntPtr.Zero)
                sqlite3_close(db);
            db = IntPtr.Zero;
        }
    }

    public sealed class HistoryStore : Store
    {
        private readonly Store legacy;
        private const int BlockSize = 128;
        private Dictionary<int, byte[]> hashes = new Dictionary<int, byte[]>();
        private byte[] head;
        private string PrivacyPath
        {
            get { return Path + ".privacy"; }
        }

        [DataContract]
        private sealed class Consent
        {
            [DataMember]
            public bool Titles,
                PrivateWindows,
                BrowserMetrics,
                Export;

            [DataMember]
            public List<string> Excluded;

            [DataMember]
            public int RetentionDays;
        }

        // Keep consent outside the recovery set. An interrupted write can only remove permissions.
        private void PersistConsent(State state)
        {
            byte[] data = Serialize(
                new Consent
                {
                    Titles = state.CaptureTitles,
                    PrivateWindows = state.IncludePrivateWindows,
                    BrowserMetrics = state.CollectBrowserResources,
                    Export = state.AutoExportReviewedLogs,
                    Excluded = state.Excluded,
                    RetentionDays = state.RetentionDays,
                }
            );
            if (File.Exists(PrivacyPath))
            {
                try
                {
                    var existing = File.ReadAllBytes(PrivacyPath);
                    if (IsEncrypted(existing) && Unprotect(existing).SequenceEqual(data))
                        return;
                }
                catch (CryptographicException)
                { /* Replace damaged consent with the safe in-memory choices. */
                }
            }
            string temp = PrivacyPath + ".tmp";
            byte[] encrypted = Protect(data);
            using (
                var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)
            )
            {
                output.Write(encrypted, 0, encrypted.Length);
                output.Flush(true);
            }
            if (File.Exists(PrivacyPath))
                File.Replace(temp, PrivacyPath, null);
            else
                File.Move(temp, PrivacyPath);
        }

        private State ApplyConsent(State state)
        {
            Consent consent = null;
            try
            {
                if (File.Exists(PrivacyPath))
                {
                    var encrypted = File.ReadAllBytes(PrivacyPath);
                    if (IsEncrypted(encrypted))
                        consent = Deserialize<Consent>(Unprotect(encrypted));
                }
            }
            catch (Exception error)
            {
                if (
                    !Recoverable(error)
                    && !(error is IOException)
                    && !(error is UnauthorizedAccessException)
                )
                    throw;
            }
            if (consent == null)
            {
                if (
                    state.IncludePrivateWindows
                    || state.CaptureTitles
                    || state.CollectBrowserResources
                    || state.AutoExportReviewedLogs
                )
                    Warning = (
                        Warning
                        + " Privacy settings could not be verified. Sensitive recording and automatic export are off."
                    ).Trim();
                consent = new Consent();
            }
            state.CaptureTitles &= consent.Titles;
            state.IncludePrivateWindows &= consent.PrivateWindows;
            state.CollectBrowserResources &= consent.BrowserMetrics;
            state.AutoExportReviewedLogs &= consent.Export;
            if (consent.Excluded != null)
                state.Excluded = state
                    .Excluded.Union(consent.Excluded, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            if (
                consent.RetentionDays > 0
                && (state.RetentionDays == 0 || consent.RetentionDays < state.RetentionDays)
            )
                state.RetentionDays = consent.RetentionDays;
            return state;
        }

        public int LastChangedBlocks { get; private set; }

        public HistoryStore(string directory)
            : base(System.IO.Path.Combine(directory, "activity.sqlite"))
        {
            legacy = new Store(System.IO.Path.Combine(directory, "activity.json"));
        }

        private static byte[] Serialize<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                using (var writer = XmlDictionaryWriter.CreateBinaryWriter(stream))
                    new DataContractSerializer(typeof(T)).WriteObject(writer, value);
                return stream.ToArray();
            }
        }

        private static T Deserialize<T>(byte[] value)
        {
            using (
                var reader = XmlDictionaryReader.CreateBinaryReader(
                    value,
                    XmlDictionaryReaderQuotas.Max
                )
            )
                return (T)new DataContractSerializer(typeof(T)).ReadObject(reader);
        }

        private static IEnumerable<byte[]> Blocks<T>(List<T> rows)
        {
            for (int i = 0; i < rows.Count; i += BlockSize)
                yield return Serialize(rows.GetRange(i, Math.Min(BlockSize, rows.Count - i)));
        }

        private static IEnumerable<byte[]> Blocks(State state)
        {
            var header = state.HeaderCopy();
            header.Timeline = new List<FocusRun>();
            yield return Serialize(header);
            foreach (var bytes in Blocks(state.Activities))
                yield return bytes;
            foreach (var bytes in Blocks(state.Resources))
                yield return bytes;
            foreach (var bytes in Blocks(state.Sessions))
                yield return bytes;
            foreach (var bytes in Blocks(state.Timeline))
                yield return bytes;
        }

        [DataContract]
        private class Manifest
        {
            [DataMember]
            public int Activities,
                Resources,
                Sessions,
                Runs;

            [DataMember]
            public List<byte[]> Digests = new List<byte[]>();
        }

        private static State ReadDatabase(
            string path,
            out byte[] current,
            out Dictionary<int, byte[]> index
        )
        {
            index = new Dictionary<int, byte[]>();
            using (var db = new HistoryDatabase(path))
            using (var sha = SHA256.Create())
            {
                current = db.Execute("SELECT payload FROM blocks WHERE id=0");
                if (current == null)
                    throw new InvalidDataException("Missing history manifest.");
                var manifest = Deserialize<Manifest>(Unprotect(current));
                State state = null;
                for (int i = 0; i < manifest.Digests.Count; i++)
                {
                    int id = i + 1;
                    var encrypted = db.Execute("SELECT payload FROM blocks WHERE id=" + id);
                    if (encrypted == null)
                        throw new InvalidDataException("Missing history block.");
                    var bytes = Unprotect(encrypted);
                    var digest = sha.ComputeHash(bytes);
                    if (!digest.SequenceEqual(manifest.Digests[i]))
                        throw new InvalidDataException("Mismatched history block.");
                    index[id] = digest;
                    if (i == 0)
                        state = Deserialize<State>(bytes);
                    else if (state.Activities.Count < manifest.Activities)
                        state.Activities.AddRange(Deserialize<List<Activity>>(bytes));
                    else if (state.Resources.Count < manifest.Resources)
                        state.Resources.AddRange(Deserialize<List<ResourceUsage>>(bytes));
                    else if (state.Sessions.Count < manifest.Sessions)
                        state.Sessions.AddRange(Deserialize<List<ResourceUsage>>(bytes));
                    else
                        state.Timeline.AddRange(Deserialize<List<FocusRun>>(bytes));
                }
                if (
                    state == null
                    || state.Activities.Count != manifest.Activities
                    || state.Resources.Count != manifest.Resources
                    || state.Sessions.Count != manifest.Sessions
                    || state.Timeline.Count != manifest.Runs
                )
                    throw new InvalidDataException("Incomplete history.");
                state.Normalize();
                return state;
            }
        }

        public State ReadBackup(string file)
        {
            if (!File.Exists(file))
                throw new FileNotFoundException("Backup is missing.");
            byte[] ignored;
            Dictionary<int, byte[]> index;
            return ReadDatabase(file, out ignored, out index);
        }

        public override State Load()
        {
            Warning = null;
            if (File.Exists(Path))
            {
                try
                {
                    byte[] current;
                    Dictionary<int, byte[]> index;
                    var result = ReadDatabase(Path, out current, out index);
                    hashes = index;
                    head = current;
                    return ApplyConsent(result);
                }
                catch (Exception error)
                {
                    if (!Recoverable(error))
                        throw;
                    Warning = "History damaged. Recovered an encrypted backup.";
                }
            }
            foreach (
                var file in new[] { Path + ".bak" }
                    .Concat(Snapshots())
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
            )
            {
                if (!File.Exists(file))
                    continue;
                try
                {
                    ReadBackup(file);
                }
                catch (Exception error)
                {
                    if (!Recoverable(error))
                        throw;
                    continue;
                }
                string temp = Path + ".restore";
                File.Copy(file, temp, true);
                if (File.Exists(Path))
                    File.Replace(temp, Path, Path + ".unreadable-" + Guid.NewGuid().ToString("N"));
                else
                    File.Move(temp, Path);
                Warning =
                    "Recovered an encrypted backup from "
                    + File.GetLastWriteTime(file).ToString("g");
                return ApplyConsent(ReadDatabase(Path, out head, out hashes));
            }
            if (File.Exists(Path) || File.Exists(Path + ".bak") || Snapshots().Any())
                throw new InvalidDataException(
                    "Cannot verify ScreenTime history. All copies were preserved."
                );
            var old = legacy.Load();
            Warning = legacy.Warning;
            return legacy.Warning != null || File.Exists(PrivacyPath) ? ApplyConsent(old) : old;
        }

        private static bool Recoverable(Exception error)
        {
            return error is InvalidDataException
                || error is CryptographicException
                || error is SerializationException
                || error is XmlException
                || (
                    error is IOException
                    && (
                        error.Message.StartsWith("SQLite 11 ")
                        || error.Message.StartsWith("SQLite 26 ")
                        || error.Message.StartsWith("SQLite 1 · no such table: blocks")
                    )
                );
        }

        public override void Save(State state)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
            state.StorageRevision++;
            state.LastSavedAt = DateTime.Now;
            var manifest = new Manifest
            {
                Activities = state.Activities.Count,
                Resources = state.Resources.Count,
                Sessions = state.Sessions.Count,
                Runs = state.Timeline.Count,
            };
            var next = new Dictionary<int, byte[]>();
            bool first = !File.Exists(Path);
            string target = first ? Path + ".new" : Path;
            if (first && head != null)
                throw new IOException("History disappeared during tracking. Restart to recover.");
            if (first && File.Exists(target))
                File.Delete(target);
            int changed = 0;
            byte[] newHead;
            using (var sha = SHA256.Create())
            using (var db = new HistoryDatabase(target))
            {
                db.Execute("BEGIN IMMEDIATE");
                if (first)
                    db.Execute("CREATE TABLE blocks(id INTEGER PRIMARY KEY,payload BLOB NOT NULL)");
                var current = db.Execute("SELECT payload FROM blocks WHERE id=0");
                if (!first && (current == null || head == null || !head.SequenceEqual(current)))
                    throw new IOException("History changed on disk. Reload before saving.");
                foreach (var block in Blocks(state))
                {
                    var digest = sha.ComputeHash(block);
                    manifest.Digests.Add(digest);
                    int id = manifest.Digests.Count;
                    next[id] = digest;
                    byte[] old;
                    if (hashes.TryGetValue(id, out old) && digest.SequenceEqual(old))
                        continue;
                    db.Execute(
                        "INSERT OR REPLACE INTO blocks VALUES(" + id + ",?)",
                        Protect(block)
                    );
                    changed++;
                }
                db.Execute("DELETE FROM blocks WHERE id>" + next.Count);
                newHead = Protect(Serialize(manifest));
                db.Execute("INSERT OR REPLACE INTO blocks VALUES(0,?)", newHead);
                PersistConsent(state);
                db.Execute("COMMIT");
            }
            if (first)
                File.Move(target, Path);
            hashes = next;
            head = newHead;
            LastChangedBlocks = changed;
            try
            {
                CreateCheckpoint();
                // Refresh a separate, closed-database backup at most once per hour.
                if (
                    !File.Exists(Path + ".bak")
                    || File.GetLastWriteTimeUtc(Path + ".bak") < DateTime.UtcNow.AddHours(-1)
                )
                    Backup(Path + ".bak");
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

        public void Backup(string destination)
        {
            string temp = destination + ".tmp";
            File.Copy(Path, temp, true);
            if (File.Exists(destination))
                File.Replace(temp, destination, null);
            else
                File.Move(temp, destination);
        }

        public override void DeleteHistory(State state)
        {
            state.ClearHistory();
            Save(state);
            DeleteBackups();
            ReviewExport.DeleteManaged(System.IO.Path.GetDirectoryName(Path));
        }

        public void DeleteBackups()
        {
            File.Delete(Path + ".bak");
            foreach (
                var file in Directory.GetFiles(
                    System.IO.Path.GetDirectoryName(Path),
                    "activity.sqlite.unreadable-*"
                )
            )
                File.Delete(file);
            foreach (var suffix in new[] { ".bak.tmp", ".new", ".restore" })
                File.Delete(Path + suffix);
            foreach (
                var folder in new[]
                {
                    SnapshotDirectory,
                    Path + ".manual",
                    legacy.SnapshotDirectory,
                }
            )
            foreach (var file in BackupFiles(folder, folder == Path + ".manual", true))
                File.Delete(file);
            foreach (var suffix in new[] { "", ".tmp", ".bak" })
                File.Delete(legacy.Path + suffix);
            foreach (
                var file in Directory.GetFiles(
                    System.IO.Path.GetDirectoryName(Path),
                    "activity.json.unreadable-*"
                )
            )
                File.Delete(file);
        }
    }
}

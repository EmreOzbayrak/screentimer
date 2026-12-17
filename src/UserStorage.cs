using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ScreenTime
{
    public static class UserStorage
    {
        public static string DirectoryPath
        {
            get { return PackageInfo.IsPackaged ? PackagedDirectoryPath : LegacyDirectoryPath; }
        }

        // The standalone download keeps history here.
        public static string LegacyDirectoryPath
        {
            get { return Path.Combine(LocalAppData, "ScreenTime"); }
        }

        // The Store build keeps history in its own package folder, which the
        // Store allows without extra capabilities. Windows removes it on uninstall.
        public static string PackagedDirectoryPath
        {
            get
            {
                if (String.IsNullOrEmpty(PackageInfo.FamilyName))
                    throw new IOException("Could not find the Microsoft Store app folder.");
                return Path.Combine(
                    LocalAppData,
                    "Packages",
                    PackageInfo.FamilyName,
                    "LocalState",
                    "ScreenTime"
                );
            }
        }

        private static string LocalAppData
        {
            get
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(
            SafeFileHandle file,
            StringBuilder path,
            uint size,
            uint flags
        );

        public static bool IsRedirected(string requested, string resolved)
        {
            // Packaged launchers can redirect AppData without giving the child
            // package identity, or return the private folder directly.
            return IsPackageFolder(requested) || IsPackageFolder(resolved);
        }

        private static bool IsPackageFolder(string path)
        {
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                path = @"\\" + path.Substring(8);
            else if (path.StartsWith(@"\\?\"))
                path = path.Substring(4);
            path = Path.GetFullPath(path).Replace('/', '\\');
            int packages = path.IndexOf(@"\Packages\", StringComparison.OrdinalIgnoreCase);
            if (packages < 0)
                return false;
            int packageEnd = path.IndexOf('\\', packages + 10);
            if (packageEnd < 0)
                return false;
            string suffix = path.Substring(packageEnd);
            // The Store build's own LocalState folder is its real home, not a redirect.
            if (
                PackageInfo.IsPackaged
                && String.Equals(
                    path.Substring(packages + 10, packageEnd - packages - 10),
                    PackageInfo.FamilyName,
                    StringComparison.OrdinalIgnoreCase
                )
                && suffix.StartsWith(@"\LocalState\", StringComparison.OrdinalIgnoreCase)
            )
                return false;
            return suffix.StartsWith(@"\LocalCache\", StringComparison.OrdinalIgnoreCase)
                || suffix.StartsWith(@"\LocalState\", StringComparison.OrdinalIgnoreCase)
                || suffix.StartsWith(@"\AC\", StringComparison.OrdinalIgnoreCase);
        }

        public static void CheckManagedFolder(string path)
        {
            if (
                Directory.Exists(path)
                && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0
            )
                throw new IOException(
                    "Timetrail cannot manage backups or exports through a linked folder."
                );
        }

        public static void Verify()
        {
            string directory = DirectoryPath;
            if (IsRedirected(directory, directory))
                throw RedirectedStorage();
            if (PackageInfo.IsPackaged)
                try
                {
                    ImportHistory(LegacyDirectoryPath, directory);
                }
                catch (Exception ex)
                {
                    throw new IOException(
                        "Could not copy your existing history into the Store version of Timetrail. Quit the downloaded Timetrail from its tray menu and open Timetrail again. Your original files have not been changed. "
                            + ex.Message
                    );
                }
            Directory.CreateDirectory(directory);
            // Directory handles can resolve normally while files are overlaid.
            foreach (
                string path in new[]
                {
                    Path.Combine(directory, "activity.json"),
                    Path.Combine(directory, "activity.sqlite"),
                    Path.Combine(directory, "activity.sqlite.privacy"),
                    Path.Combine(directory, "app", "ScreenTime.exe"),
                }
            )
            {
                if (File.Exists(path))
                    using (
                        var file = File.Open(
                            path,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete
                        )
                    )
                        VerifyHandle(path, file.SafeFileHandle);
            }
            string probe = Path.Combine(
                directory,
                ".storage-" + Guid.NewGuid().ToString("N") + ".probe"
            );
            using (
                var file = new FileStream(
                    probe,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    FileOptions.DeleteOnClose
                )
            )
                VerifyHandle(probe, file.SafeFileHandle);
        }

        // A new Store install starts from a copy of the standalone build's
        // history. The copy is staged and moved into place in one step, and
        // the original folder is never changed.
        public static bool ImportHistory(string legacy, string directory)
        {
            if (Directory.Exists(directory) || !Directory.Exists(legacy))
                return false;
            string staging = directory + ".import-" + Guid.NewGuid().ToString("N");
            try
            {
                CopyFolder(legacy, staging, true);
                Directory.Move(staging, directory);
            }
            finally
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
            return true;
        }

        private static void CopyFolder(string from, string to, bool top)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
            {
                string name = Path.GetFileName(file);
                if (top && name.StartsWith(".storage-", StringComparison.OrdinalIgnoreCase))
                    continue;
                File.Copy(file, Path.Combine(to, name), false);
            }
            foreach (string folder in Directory.GetDirectories(from))
            {
                string name = Path.GetFileName(folder);
                // Skip the standalone program copy and linked folders.
                if (top && String.Equals(name, "app", StringComparison.OrdinalIgnoreCase))
                    continue;
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                    continue;
                CopyFolder(folder, Path.Combine(to, name), false);
            }
        }

        private static void VerifyHandle(string requested, SafeFileHandle handle)
        {
            var resolved = new StringBuilder(32768);
            uint length = GetFinalPathNameByHandle(handle, resolved, (uint)resolved.Capacity, 0);
            if (length == 0 || length >= resolved.Capacity)
                throw new IOException("Could not verify the history folder.");
            if (IsRedirected(requested, resolved.ToString()))
                throw RedirectedStorage();
        }

        private static IOException RedirectedStorage()
        {
            if (PackageInfo.IsPackaged)
                return new IOException(
                    "Windows redirected Timetrail's storage into a private package folder. Reinstall the latest Timetrail from the Microsoft Store. Existing files have not been changed."
                );
            return new IOException(
                "Windows redirected Timetrail's storage into another app's private folder. To keep one history and one set of settings, close this copy and open ScreenTime from the Windows Start menu or File Explorer. Existing files have not been changed."
            );
        }
    }
}

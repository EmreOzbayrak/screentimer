using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ScreenTime
{
    public static class PackageInfo
    {
        private const int AppModelErrorNoPackage = 15700;
        private static readonly Lazy<bool> packaged = new Lazy<bool>(Detect);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentPackageFullName(ref int length, StringBuilder name);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentPackageFamilyName(ref int length, StringBuilder name);

        private static readonly Lazy<string> familyName = new Lazy<string>(ReadFamilyName);

        // True when Windows launched this process from an MSIX package, such
        // as the Microsoft Store build. Startup is then owned by the package.
        public static bool IsPackaged
        {
            get { return packaged.Value; }
        }

        // True when Windows started the Store build through its sign-in startup
        // task. That launch has no command-line arguments, so the activation
        // kind is what tells it apart from opening the app from Start.
        public static bool LaunchedByStartupTask
        {
            get { return startupLaunch.Value; }
        }

        private static readonly Lazy<bool> startupLaunch = new Lazy<bool>(DetectStartupTask);

        private static bool DetectStartupTask()
        {
            if (!IsPackaged)
                return false;
            try
            {
                const string winrt = ", Windows, ContentType=WindowsRuntime";
                var instance = Type.GetType("Windows.ApplicationModel.AppInstance" + winrt);
                var activation = Type.GetType(
                    "Windows.ApplicationModel.Activation.IActivatedEventArgs" + winrt
                );
                if (instance == null || activation == null)
                    return false;
                object args = instance.GetMethod("GetActivatedEventArgs").Invoke(null, null);
                if (args == null)
                    return false;
                object kind = activation.GetProperty("Kind").GetValue(args, null);
                return kind != null && kind.ToString() == "StartupTask";
            }
            catch (Exception)
            {
                return false;
            }
        }

        // The package family name names the folder Windows keeps for the
        // package under %LOCALAPPDATA%\Packages. Null when unpackaged.
        public static string FamilyName
        {
            get { return familyName.Value; }
        }

        private static string ReadFamilyName()
        {
            if (!IsPackaged)
                return null;
            int length = 0;
            GetCurrentPackageFamilyName(ref length, null);
            if (length <= 0)
                return null;
            var name = new StringBuilder(length);
            return GetCurrentPackageFamilyName(ref length, name) == 0 ? name.ToString() : null;
        }

        private static bool Detect()
        {
            try
            {
                int length = 0;
                return GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }
    }
}

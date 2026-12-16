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

        // True when Windows launched this process from an MSIX package, such
        // as the Microsoft Store build. Startup is then owned by the package.
        public static bool IsPackaged
        {
            get { return packaged.Value; }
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

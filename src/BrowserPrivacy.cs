using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation;

namespace ScreenTime
{
    public enum BrowserMode
    {
        Unknown,
        Normal,
        Private,
    }

    public static class BrowserPrivacy
    {
        // A missing private marker never counts as proof of a normal window.
        public static BrowserMode Classify(
            string app,
            IEnumerable<string> toolbarLabels,
            bool regularWindowIndicator = false
        )
        {
            string[] labels = toolbarLabels
                .Where(s => s != null)
                .Select(s => s.Trim().ToLowerInvariant())
                .ToArray();
            if (
                labels.Any(s =>
                    s.Contains("incognito")
                    || s.Contains("inprivate")
                    || s.Contains("private browsing")
                    || s.Contains("gizli")
                    || s.Contains("inkognito")
                    || s.Contains("prywatn")
                    || s.Contains("privat")
                    || s.Contains("gast")
                    || s.Contains("misafir")
                    || s.Contains("gość")
                    || s.Contains("guest")
                )
            )
                return BrowserMode.Private;
            if ((app == "firefox" || app == "librewolf") && regularWindowIndicator)
                return BrowserMode.Normal;
            if (app != "chrome" && app != "msedge")
                return BrowserMode.Unknown;
            if (
                labels.Any(s =>
                    (
                        s.StartsWith("profile:", StringComparison.Ordinal)
                        || s.StartsWith("profil:", StringComparison.Ordinal)
                    ) && !String.IsNullOrWhiteSpace(s.Substring(s.IndexOf(':') + 1))
                )
            )
                return BrowserMode.Normal;
            return BrowserMode.Unknown;
        }

        public static bool MayRecord(BrowserMode mode, bool includePrivate)
        {
            return includePrivate || mode == BrowserMode.Normal;
        }

        public static List<AutomationElement> NativeControls(IntPtr handle)
        {
            var found = new List<AutomationElement>();
            var root = AutomationElement.FromHandle(handle);
            Walk(root, found, 0);
            return found;
        }

        private static void Walk(AutomationElement node, List<AutomationElement> found, int depth)
        {
            if (depth > 12 || found.Count >= 300)
                return;
            var kind = node.Current.ControlType;
            // Never descend into page content (where a website could spoof a profile button).
            if (kind == ControlType.Document)
                return;
            found.Add(node);
            var walker = TreeWalker.ControlViewWalker;
            for (
                var child = walker.GetFirstChild(node);
                child != null && found.Count < 300;
                child = walker.GetNextSibling(child)
            )
                Walk(child, found, depth + 1);
        }

        public static BrowserMode Inspect(string app, List<AutomationElement> controls)
        {
            AutomationElement proof;
            return Inspect(app, controls, out proof);
        }

        // The proof is the toolbar button that alone identifies a normal window, when there is one.
        internal static BrowserMode Inspect(
            string app,
            List<AutomationElement> controls,
            out AutomationElement proof
        )
        {
            proof = null;
            if ((app == "chrome" || app == "msedge") && !controls.Any(IsAddressBar))
                return BrowserMode.Unknown;
            var labels = new List<string>();
            bool regularWindowIndicator = false;
            foreach (var control in controls)
            {
                if (control.Current.ControlType != ControlType.Button)
                    continue;
                // Browser toolbars, not menu items or tabs containing website text.
                bool inToolbar = false;
                var parent = TreeWalker.ControlViewWalker.GetParent(control);
                for (
                    int i = 0;
                    i < 5 && parent != null;
                    i++, parent = TreeWalker.ControlViewWalker.GetParent(parent)
                )
                {
                    if (parent.Current.ControlType == ControlType.Document)
                        break;
                    if (parent.Current.ControlType == ControlType.ToolBar)
                    {
                        inToolbar = true;
                        break;
                    }
                }
                if (!inToolbar)
                    continue;
                if (IsRegularWindowIndicator(control))
                    regularWindowIndicator = true;
                if (proof == null && Judge(app, control) == BrowserMode.Normal)
                    proof = control;
                labels.Add(control.Current.Name);
                labels.Add(control.Current.HelpText);
            }
            return Classify(app, labels, regularWindowIndicator);
        }

        private static bool IsRegularWindowIndicator(AutomationElement control)
        {
            return control.Current.AutomationId == "screentime_emreozbayrak_dev-browser-action"
                && (
                    control.Current.Name == "ScreenTime regular window"
                    || control.Current.HelpText == "ScreenTime regular window"
                );
        }

        // Reads one toolbar button again. Throws when the browser has removed it.
        internal static BrowserMode Judge(string app, AutomationElement control)
        {
            return Classify(
                app,
                new[] { control.Current.Name, control.Current.HelpText },
                IsRegularWindowIndicator(control)
            );
        }

        public static bool IsAddressBar(AutomationElement c)
        {
            if (c.Current.ControlType != ControlType.Edit)
                return false;
            string name = c.Current.Name;
            return c.Current.AutomationId == "urlbar-input"
                || name == "Address and search bar"
                || name == "Search or enter address"
                || name == "Address bar"
                || name == "Adres ve arama çubuğu"
                || name == "Adress- und Suchleiste"
                || name == "Pasek adresu i wyszukiwania";
        }
    }
}

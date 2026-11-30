using System;
using System.Collections.Generic;
using System.Text;

namespace ScreenTime
{
    public static class ReviewExport
    {
        public static string BuildCsv(IEnumerable<Activity> activities)
        {
            var csv = new StringBuilder();
            csv.AppendLine("day,app,domain,title,current_category,reviewed_category,csv_format");

            foreach (var activity in activities)
            {
                var fields = new[]
                {
                    activity.Day,
                    activity.App,
                    activity.Domain,
                    activity.Title,
                    activity.Category,
                    activity.ReviewedCategory,
                    "excel-safe-v1",
                };

                for (int i = 0; i < fields.Length; i++)
                {
                    if (i > 0)
                        csv.Append(",");

                    csv.Append(Quote(fields[i]));
                }

                csv.AppendLine();
            }

            return csv.ToString();
        }

        private static string Quote(string value)
        {
            value = value ?? "";
            if (NeedsGuard(value))
                value = "'" + value;
            return "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";
        }

        public static string RestoreField(string value)
        {
            return value.Length > 1 && value[0] == '\'' && NeedsGuard(value.Substring(1))
                ? value.Substring(1)
                : value;
        }

        private static bool NeedsGuard(string value)
        {
            string trimmed = value.TrimStart();
            return value.Length > 0
                && (
                    "\t\r\n'".IndexOf(value[0]) >= 0
                    || trimmed.Length > 0 && "=+-@".IndexOf(trimmed[0]) >= 0
                );
        }
    }
}

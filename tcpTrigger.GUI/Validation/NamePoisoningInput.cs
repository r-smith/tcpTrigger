using System.Text.RegularExpressions;

namespace tcpTrigger.GUI.Validation
{
    // Validation for the name poisoning settings on the Detect page.
    internal static class NamePoisoningInput
    {
        public const int MinIntervalMinutes = 1;
        public const int MaxIntervalMinutes = 1440; // 24 hours

        // A single-label name, such as FS-BACKUP02: letters, numbers, and hyphens. Up to 63 characters,
        // not starting or ending with a hyphen.
        private static readonly Regex s_lookupName = new Regex("^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?$");

        public static bool IsValidLookupName(string name)
        {
            return name != null && s_lookupName.IsMatch(name.Trim());
        }

        public static bool IsValidInterval(string minutes)
        {
            return int.TryParse(minutes, out int value) && value >= MinIntervalMinutes && value <= MaxIntervalMinutes;
        }
    }
}

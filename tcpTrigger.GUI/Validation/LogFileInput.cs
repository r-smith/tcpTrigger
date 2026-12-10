namespace tcpTrigger.GUI.Validation
{
    // Validation for log file notification fields.
    internal static class LogFileInput
    {
        public const int MinSizeMB = 1;
        public const int MaxSizeMBLimit = 1024;
        public const int MinRotations = 1;
        public const int MaxRotations = 50;

        public static bool IsValidMaxSize(string text)
        {
            return int.TryParse(text, out int megabytes) && megabytes >= MinSizeMB && megabytes <= MaxSizeMBLimit;
        }

        public static bool IsValidRotations(string text)
        {
            return int.TryParse(text, out int rotations) && rotations >= MinRotations && rotations <= MaxRotations;
        }
    }
}

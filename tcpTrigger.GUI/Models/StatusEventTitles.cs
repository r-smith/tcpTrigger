using System.Collections.Generic;

namespace tcpTrigger.GUI.Models
{
    // Short titles for status events, by event ID. An event that isn't listed uses the first line of its message.
    internal static class StatusEventTitles
    {
        // tcpTrigger's events. The IDs match Logger.EventCode in the service.
        private static readonly Dictionary<int, string> s_tcpTrigger = new Dictionary<int, string>
        {
            [1000] = "Service starting",
            [1001] = "Service stopped",
            [1010] = "Settings applied",
            [1011] = "Reloading settings",
            [1012] = "Ignore rule expired",
            [1020] = "Network change detected",
            [1021] = "Monitoring network interfaces",
            [1030] = "Log file rotated",
            [1040] = "Email sent",
            [1041] = "Test email sent",
            [1050] = "Webhook sent",
            [3010] = "Ignore rule has entries that aren't valid",
            [3030] = "Log file notification turned off",
            [3031] = "Log file notification turned off",
            [3032] = "Log file can't be written",
            [3040] = "Email notification turned off",
            [3041] = "Email recipients rejected",
            [3042] = "Microsoft 365 client secret expiring",
            [3043] = "Microsoft 365 certificate expiring",
            [3044] = "Microsoft 365 certificate can't be used",
            [3050] = "Webhook notification turned off",
            [3060] = "Syslog notification turned off",
            [3061] = "Detections missed while syslog was down",
            [3070] = "Command notification turned off",
            [3090] = "Detections left out of a notification",
            [4000] = "Service failed to start",
            [4001] = "Service stopped because of an error",
            [4002] = "Queued detections dropped",
            [4003] = "Detections dropped, queue full",
            [4010] = "Settings failed to reload",
            [4020] = "Network interface couldn't be monitored",
            [4021] = "Network interface monitoring stopped",
            [4022] = "No network interfaces monitored",
            [4023] = "Network check failed",
            [4024] = "Packet couldn't be read",
            [4030] = "Log file write failed",
            [4031] = "Log file rotation failed",
            [4040] = "Email failed",
            [4041] = "Expiry check failed",
            [4042] = "Test email failed",
            [4050] = "Webhook failed",
            [4060] = "Syslog failed",
            [4070] = "Command failed",
            [4080] = "Name poisoning lookup failed",
            [4090] = "Notification failed",
        };

        // Windows startup and shutdown events from the System log.
        private static readonly Dictionary<int, string> s_windows = new Dictionary<int, string>
        {
            [12] = "Windows started",
            [13] = "Windows shut down",
            [1074] = "Windows restart or shutdown requested",
            [6008] = "Windows shut down unexpectedly",
        };

        // Returns the event's short title, or null if it doesn't have one.
        public static string Get(bool isWindowsEvent, int eventId)
        {
            Dictionary<int, string> titles = isWindowsEvent ? s_windows : s_tcpTrigger;
            return titles.TryGetValue(eventId, out string title) ? title : null;
        }
    }
}

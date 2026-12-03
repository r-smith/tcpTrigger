using System.Collections.Generic;

namespace tcpTrigger.GUI.Models
{
    // Short titles for status events, by event ID. An event that isn't listed uses the first line of its message.
    internal static class StatusEventTitles
    {
        // tcpTrigger's events. The IDs match Logger.EventCode in the service.
        private static readonly Dictionary<int, string> s_tcpTrigger = new Dictionary<int, string>
        {
            [90] = "Service starting",
            [91] = "Service stopped",
            [92] = "Service stopped because of an error",
            [100] = "Settings applied",
            [101] = "Network change detected",
            [102] = "Monitoring network interfaces",
            [103] = "Reloading settings",
            [104] = "Log file rotated",
            [110] = "Email sent",
            [111] = "Webhook sent",
            [300] = "Log file notification turned off",
            [301] = "Command notification turned off",
            [302] = "Email notification turned off",
            [303] = "Ignore rule has entries that aren't valid",
            [304] = "Email recipients rejected",
            [305] = "Microsoft 365 client secret expiring",
            [306] = "Webhook notification turned off",
            [307] = "Syslog notification turned off",
            [308] = "Detections missed while syslog was down",
            [400] = "Service failed to start",
            [401] = "Settings failed to reload",
            [402] = "Queued detections dropped",
            [410] = "Network interface couldn't be monitored",
            [411] = "Network interface monitoring stopped",
            [412] = "No network interfaces monitored",
            [413] = "Network check failed",
            [420] = "Log file write failed",
            [421] = "Log file rotation failed",
            [430] = "Email failed",
            [431] = "Webhook failed",
            [432] = "Syslog failed",
            [440] = "Command failed",
            [450] = "Packet couldn't be read",
            [451] = "Notification failed",
            [460] = "Name poison lookup failed",
        };

        // Windows startup and shutdown events from the System log.
        private static readonly Dictionary<int, string> s_windows = new Dictionary<int, string>
        {
            [12] = "Windows started",
            [13] = "Windows shut down",
            [1074] = "Windows restart or shutdown started",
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

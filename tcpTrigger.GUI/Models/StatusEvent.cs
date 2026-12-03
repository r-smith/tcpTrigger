using System;

namespace tcpTrigger.GUI.Models
{
    // An event shown on the Status tab: a tcpTrigger service event, or a Windows startup or shutdown event.
    public class StatusEvent
    {
        public DateTime Timestamp { get; set; }
        public int EventId { get; set; }
        public StatusLevel Level { get; set; }

        // True for a Windows startup or shutdown event from the System log.
        public bool IsWindowsEvent { get; set; }

        public string Message { get; set; }

        // When the event happened, shortened for its row: the time for today's events, the date and time for
        // events earlier this year, and the date for older events.
        public string ShortTimestamp
        {
            get
            {
                DateTime now = DateTime.Now;
                if (Timestamp.Date == now.Date)
                {
                    return Timestamp.ToString("t");
                }
                if (Timestamp.Year == now.Year)
                {
                    return Timestamp.ToString("MMM d") + ", " + Timestamp.ToString("t");
                }
                return Timestamp.ToString("MMM d, yyyy");
            }
        }

        // The event ID for an open row's details, such as "Event 4050" or "Windows event 1074".
        public string EventLabel => (IsWindowsEvent ? "Windows event " : "Event ") + EventId;

        // When the event happened, in full, for an open row's details.
        public string LongTimestamp => Timestamp.ToString("F");

        // The short title shown in the event's row. An event without one uses the first line of its message.
        public string Title
        {
            get
            {
                string title = StatusEventTitles.Get(IsWindowsEvent, EventId);
                if (title != null)
                {
                    return title;
                }
                int end = Message.IndexOfAny(new[] { '\r', '\n' });
                return end < 0 ? Message : Message.Substring(0, end);
            }
        }
    }
}

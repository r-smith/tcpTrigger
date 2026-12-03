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

        // The first line of the message, for the event's row.
        public string Title
        {
            get
            {
                int end = Message.IndexOfAny(new[] { '\r', '\n' });
                return end < 0 ? Message : Message.Substring(0, end);
            }
        }
    }
}

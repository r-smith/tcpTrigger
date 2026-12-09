using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Threading;
using tcpTrigger.GUI.Models;

namespace tcpTrigger.GUI.Services
{
    // Reads recent status events from the Windows event log, then keeps watching for new ones. Status events are
    // tcpTrigger's events from tcpTrigger/Operational, and Windows startup and shutdown events from the System log.
    // EventReceived is raised on a background thread.
    internal sealed class StatusLogWatcher : IDisposable
    {
        // tcpTrigger's status events. Detections are in their own channel.
        private const string TcpTriggerQuery = "*[System[Provider[@Name='tcpTrigger']]]";

        // Windows started (12), Windows shut down (13), a restart or shutdown was started by a user or program (1074),
        // and the last shutdown was unexpected (6008).
        private const string WindowsQuery =
            "*[System[(Provider[@Name='Microsoft-Windows-Kernel-General'] and (EventID=12 or EventID=13))"
            + " or (Provider[@Name='User32'] and EventID=1074)"
            + " or (Provider[@Name='EventLog'] and EventID=6008)]]";

        // How long to wait before watching again after watching stops working.
        private static readonly TimeSpan s_retryInterval = TimeSpan.FromSeconds(30);

        private readonly object _lock = new object();
        private readonly WatchedLog[] _logs;
        private bool _isDisposed;

        public event Action<StatusEvent> EventReceived;

        public StatusLogWatcher()
        {
            _logs = new[]
            {
                new WatchedLog("tcpTrigger/Operational", TcpTriggerQuery, isWindowsLog: false),
                new WatchedLog("System", WindowsQuery, isWindowsLog: true)
            };
            foreach (WatchedLog log in _logs)
            {
                log.Handler = (sender, e) => Watcher_EventRecordWritten(log, (EventLogWatcher)sender, e);
            }
        }

        // Returns up to maxCount of the most recent status events from both logs, newest first. Then starts watching
        // for newer events, which are raised through EventReceived. Throws if the tcpTrigger log can't be read. If
        // the System log can't be read, its events are left out.
        public List<StatusEvent> Start(int maxCount)
        {
            List<StatusEvent> events = new List<StatusEvent>();
            foreach (WatchedLog log in _logs)
            {
                try
                {
                    events.AddRange(ReadRecent(log, maxCount));
                    log.IsReadable = true;
                }
                catch when (log.IsWindowsLog)
                {
                    // Leave out the Windows events.
                }
            }

            lock (_lock)
            {
                foreach (WatchedLog log in _logs)
                {
                    // Don't start watching if this was disposed while reading.
                    if (log.IsReadable && !_isDisposed)
                    {
                        log.RetryTimer = new Timer(Retry, log, Timeout.Infinite, Timeout.Infinite);
                        TryStartWatcher(log);
                    }
                }
            }

            // Mix the two logs by time, and keep the newest.
            events.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
            if (events.Count > maxCount)
            {
                events.RemoveRange(maxCount, events.Count - maxCount);
            }
            return events;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _isDisposed = true;
                foreach (WatchedLog log in _logs)
                {
                    StopWatcher(log);
                    log.RetryTimer?.Dispose();
                    log.RetryTimer = null;
                }
            }
        }

        // Watches for events written after the newest one read, including any written while reading or while
        // watching wasn't working. If the log had no events, watches for new events only. If watching can't start,
        // tries again later.
        private void TryStartWatcher(WatchedLog log)
        {
            try
            {
                EventLogQuery query = new EventLogQuery(log.Name, PathType.LogName, log.Query);
                log.Watcher = new EventLogWatcher(query, log.NewestBookmark, readExistingEvents: log.NewestBookmark != null);
                log.Watcher.EventRecordWritten += log.Handler;
                log.Watcher.Enabled = true;
            }
            catch
            {
                StopWatcher(log);
                log.RetryTimer.Change(s_retryInterval, Timeout.InfiniteTimeSpan);
            }
        }

        private static void StopWatcher(WatchedLog log)
        {
            if (log.Watcher != null)
            {
                log.Watcher.EventRecordWritten -= log.Handler;
                log.Watcher.Enabled = false;
                log.Watcher.Dispose();
                log.Watcher = null;
            }
        }

        // Runs on the log's timer. Replaces the watcher that stopped working with a new one.
        private void Retry(object state)
        {
            WatchedLog log = (WatchedLog)state;
            lock (_lock)
            {
                if (_isDisposed)
                {
                    return;
                }
                StopWatcher(log);
                TryStartWatcher(log);
            }
        }

        // Reads newest first, so reading can stop once maxCount events are found instead of going through the whole
        // log. Also keeps a bookmark for the newest event, so watching can start right after it.
        private static List<StatusEvent> ReadRecent(WatchedLog log, int maxCount)
        {
            List<StatusEvent> events = new List<StatusEvent>();
            EventLogQuery query = new EventLogQuery(log.Name, PathType.LogName, log.Query)
            {
                ReverseDirection = true
            };

            using (EventLogReader reader = new EventLogReader(query))
            {
                while (events.Count < maxCount)
                {
                    using (EventRecord record = reader.ReadEvent())
                    {
                        if (record == null)
                        {
                            break; // No more events.
                        }

                        if (log.NewestBookmark == null)
                        {
                            log.NewestBookmark = record.Bookmark;
                        }
                        events.Add(Parse(record, log.IsWindowsLog));
                    }
                }
            }
            return events;
        }

        private void Watcher_EventRecordWritten(WatchedLog log, EventLogWatcher watcher, EventRecordWrittenEventArgs e)
        {
            if (e.EventException != null)
            {
                // Watching stopped working. Stop listening to this watcher and try again later.
                watcher.EventRecordWritten -= log.Handler;
                log.RetryTimer?.Change(s_retryInterval, Timeout.InfiniteTimeSpan);
                return;
            }

            using (EventRecord record = e.EventRecord)
            {
                if (record == null)
                {
                    return;
                }
                log.NewestBookmark = record.Bookmark;
                EventReceived?.Invoke(Parse(record, log.IsWindowsLog));
            }
        }

        private static StatusEvent Parse(EventRecord record, bool isWindowsEvent)
        {
            string message;
            try
            {
                // tcpTrigger's events carry their message as their one field. Windows' events need formatting.
                if (isWindowsEvent)
                {
                    message = record.FormatDescription();
                }
                else
                {
                    message = record.Properties.Count > 0 ? record.Properties[0].Value as string : null;
                }
            }
            catch
            {
                message = null;
            }

            return new StatusEvent
            {
                Timestamp = record.TimeCreated ?? DateTime.Now,
                EventId = record.Id,
                Level = GetLevel(record.Level),
                IsWindowsEvent = isWindowsEvent,
                Message = string.IsNullOrWhiteSpace(message) ? "The event's description couldn't be read." : message.Trim()
            };
        }

        // The event log's levels: 1 is critical, 2 is error, 3 is warning, and 4 is information.
        private static StatusLevel GetLevel(byte? level)
        {
            switch (level)
            {
                case 1:
                case 2:
                    return StatusLevel.Error;
                case 3:
                    return StatusLevel.Warning;
                default:
                    return StatusLevel.Information;
            }
        }

        // One log being read and watched.
        private sealed class WatchedLog
        {
            public WatchedLog(string name, string query, bool isWindowsLog)
            {
                Name = name;
                Query = query;
                IsWindowsLog = isWindowsLog;
            }

            public string Name { get; }
            public string Query { get; }
            public bool IsWindowsLog { get; }

            // False if the log couldn't be read, so it isn't watched.
            public bool IsReadable { get; set; }

            public EventLogWatcher Watcher { get; set; }
            public EventHandler<EventRecordWrittenEventArgs> Handler { get; set; }
            public Timer RetryTimer { get; set; }

            // The newest event read, so watching can start again right after it.
            public EventBookmark NewestBookmark { get; set; }
        }
    }
}

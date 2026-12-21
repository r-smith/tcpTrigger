using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Net;
using System.Threading;
using tcpTrigger.GUI.Models;

namespace tcpTrigger.GUI.Services
{
    // Reads recent detection events from the tcpTrigger/Detections event log, then keeps
    // watching for new ones. DetectionReceived is raised on a background thread.
    internal sealed class DetectionLogWatcher : IDisposable
    {
        private const string LogName = "tcpTrigger/Detections";
        private const int DetectIcmpEventId = 200;
        private const int DetectTcpEventId = 201;
        private const int DetectUdpEventId = 202;
        private const int DetectNamePoisoningEventId = 203;

        // How long to wait before watching again after watching stops working.
        private static readonly TimeSpan s_retryInterval = TimeSpan.FromSeconds(30);

        private readonly object _lock = new object();
        private string _queryText;
        private EventLogWatcher _watcher;
        private Timer _retryTimer;
        private bool _isDisposed;

        // The newest detection read, so watching can start again right after it.
        private EventBookmark _newestBookmark;

        public event Action<DetectionEvent> DetectionReceived;

        // Returns up to maxExisting of the most recent detection events, newest first.
        // Then starts watching for newer events, which are raised through DetectionReceived.
        // If maxDays > 0, only events from the last maxDays are read.
        // Otherwise, if fromDate (ISO 8601) is set, only events from that date onward are read.
        public List<DetectionEvent> Start(int maxExisting, int maxDays, string fromDate)
        {
            _queryText = BuildQuery(maxDays, fromDate);

            // Read newest first, so reading can stop once maxExisting events are found
            // instead of going through the whole log.
            EventLogQuery recentQuery = new EventLogQuery(LogName, PathType.LogName, _queryText)
            {
                ReverseDirection = true
            };
            List<DetectionEvent> existing = ReadRecent(recentQuery, maxExisting, out _newestBookmark);

            lock (_lock)
            {
                _retryTimer = new Timer(Retry);
                StartWatcher();
            }

            return existing;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _isDisposed = true;
                StopWatcher();
                _retryTimer?.Dispose();
                _retryTimer = null;
            }
        }

        // Watches for events written after the newest one read, including any written while
        // reading or while watching wasn't working. If the log had no events, watches for new events only.
        private void StartWatcher()
        {
            EventLogQuery watchQuery = new EventLogQuery(LogName, PathType.LogName, _queryText);
            _watcher = new EventLogWatcher(watchQuery, _newestBookmark, readExistingEvents: _newestBookmark != null);
            _watcher.EventRecordWritten += Watcher_EventRecordWritten;
            _watcher.Enabled = true;
        }

        private void StopWatcher()
        {
            if (_watcher != null)
            {
                _watcher.Enabled = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }

        // Runs on the timer. Replaces the watcher that stopped working with a new one.
        private void Retry(object state)
        {
            lock (_lock)
            {
                if (_isDisposed)
                {
                    return;
                }

                StopWatcher();
                try
                {
                    StartWatcher();
                }
                catch
                {
                    // The event log still can't be watched. Try again later.
                    StopWatcher();
                    _retryTimer.Change(s_retryInterval, Timeout.InfiniteTimeSpan);
                }
            }
        }

        private static string BuildQuery(int maxDays, string fromDate)
        {
            // TimeCreated filter to include in the query, if any.
            string timeSpan = maxDays > 0
                ? $"and TimeCreated[timediff(@SystemTime) &lt;= {TimeSpan.FromDays(maxDays).TotalMilliseconds}]"
                : !string.IsNullOrWhiteSpace(fromDate)
                    ? $"and TimeCreated[@SystemTime&gt;='{fromDate}']"
                    : string.Empty;

            return "<QueryList>"
                + "<Query Id='0'>"
                + $"  <Select Path='{LogName}'>"
                + "    *[System[Provider[@Name='tcpTrigger']"
                + $"      and (EventID &gt;= {DetectIcmpEventId} and EventID &lt;= {DetectNamePoisoningEventId}) "
                + timeSpan + "]]"
                + "  </Select>"
                + "</Query>"
                + "</QueryList>";
        }

        // Also returns a bookmark for the newest event read, or null if the log has no events.
        private static List<DetectionEvent> ReadRecent(EventLogQuery query, int maxCount, out EventBookmark newestBookmark)
        {
            List<DetectionEvent> detections = new List<DetectionEvent>();
            newestBookmark = null;

            using (EventLogReader reader = new EventLogReader(query))
            {
                while (detections.Count < maxCount)
                {
                    using (EventRecord record = reader.ReadEvent())
                    {
                        if (record == null)
                        {
                            break; // No more events.
                        }

                        if (newestBookmark == null)
                        {
                            newestBookmark = record.Bookmark;
                        }

                        DetectionEvent detection = Parse(record);
                        if (detection != null)
                        {
                            detections.Add(detection);
                        }
                    }
                }
            }

            return detections;
        }

        private void Watcher_EventRecordWritten(object sender, EventRecordWrittenEventArgs e)
        {
            if (e.EventException != null)
            {
                // Watching stopped working. Stop listening to this watcher and try again later.
                ((EventLogWatcher)sender).EventRecordWritten -= Watcher_EventRecordWritten;
                _retryTimer.Change(s_retryInterval, Timeout.InfiniteTimeSpan);
                return;
            }

            using (EventRecord record = e.EventRecord)
            {
                if (record == null)
                {
                    return;
                }

                _newestBookmark = record.Bookmark;

                DetectionEvent detection = Parse(record);
                if (detection != null)
                {
                    DetectionReceived?.Invoke(detection);
                }
            }
        }

        // Returns null if the record isn't a detection event or doesn't have all its fields. Each event's fields are
        // in the order its template declares in the service's tcpTrigger.man.
        private static DetectionEvent Parse(EventRecord record)
        {
            IList<EventProperty> fields = record.Properties;
            DetectionEvent detection = new DetectionEvent
            {
                Timestamp = record.TimeCreated.Value
            };

            switch (record.Id)
            {
                case DetectIcmpEventId:
                    // Source IP, destination IP, TTL, ICMP type.
                    if (fields.Count < 4)
                    {
                        return null;
                    }
                    detection.Type = MatchType.ICMP;
                    detection.SourceIP = GetAddress(fields[0]);
                    detection.DestinationIP = GetAddress(fields[1]);
                    break;
                case DetectTcpEventId:
                case DetectUdpEventId:
                    // Source IP, source port, destination IP, destination port, TTL, and for TCP, the TCP flags.
                    if (fields.Count < 5)
                    {
                        return null;
                    }
                    detection.Type = record.Id == DetectTcpEventId ? MatchType.TCP : MatchType.UDP;
                    detection.SourceIP = GetAddress(fields[0]);
                    detection.SourcePort = GetPort(fields[1]);
                    detection.DestinationIP = GetAddress(fields[2]);
                    detection.DestinationPort = GetPort(fields[3]);
                    break;
                case DetectNamePoisoningEventId:
                    // Protocol, source IP, destination IP, lookup name, answered with, all source IPs, TTL.
                    if (fields.Count < 7)
                    {
                        return null;
                    }
                    detection.Type = MatchType.NamePoisoning;
                    detection.Protocols = fields[0].Value as string;
                    detection.SourceIP = GetAddress(fields[1]);
                    detection.DestinationIP = GetAddress(fields[2]);
                    detection.LookupName = fields[3].Value as string;
                    detection.AnsweredWith = fields[4].Value as string;
                    break;
                default:
                    return null;
            }

            return detection;
        }

        // Returns null if the field isn't an IP address.
        private static IPAddress GetAddress(EventProperty field)
        {
            IPAddress.TryParse(field.Value as string, out IPAddress address);
            return address;
        }

        // Returns 0 if the field isn't a port number.
        private static int GetPort(EventProperty field)
        {
            return field.Value is ushort port ? port : 0;
        }
    }
}

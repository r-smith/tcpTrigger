using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace tcpTrigger
{
    // Writes each detection to the event log and runs its notifications.
    internal static class NotificationRunner
    {
        // How long syslog sends are paused after a failure. A server that can't be reached would otherwise make
        // every detection wait for a timeout, which holds up the detection queue.
        private static readonly TimeSpan s_syslogPause = TimeSpan.FromSeconds(60);

        // How long a syslog connection stays open after its last detection, so detections a few seconds apart share
        // one connection.
        private static readonly TimeSpan s_syslogIdleTime = TimeSpan.FromSeconds(30);

        // The longest gap between messages for a source that keeps going.
        private static readonly TimeSpan s_maxBackoff = TimeSpan.FromHours(2);

        // Each email or webhook notification sends at most this many connection messages an hour, however many
        // sources there are. Name poisoning messages and grouped commands aren't counted or held back.
        private const int MaxMessagesPerHour = 10;
        private static readonly TimeSpan s_capWindow = TimeSpan.FromHours(1);

        // The most sources an email, webhook, or grouped command notification collects detections for at once. Detections
        // from more sources are left out and counted, so a flood of spoofed sources can't use up the service's memory.
        private const int MaxBatchedSources = 1000;

        // Ensures only one thread at a time rotates or writes to the log file.
        private static readonly object s_logFileLock = new object();

        // How long a log file stays open after its last detection. Long enough to stay open through a burst of
        // detections, short enough that it isn't held open between bursts.
        private static readonly TimeSpan s_logFileIdleTime = TimeSpan.FromSeconds(5);

        // What the event log shows for a field with no value, such as the TTL for IPv6. A hyphen, as in Windows' own logs.
        private const string NoValue = "-";

        // Writes the detection to the event log, then runs each notification.
        public static void Run(PacketHeader packetHeader)
        {
            WriteEventLog(packetHeader);

            foreach (Notification notification in Settings.Notifications)
            {
                switch (notification)
                {
                    case NotificationLogFile logFile:
                        WriteLog(packetHeader, logFile);
                        break;
                    case NotificationCommand command when command.Frequency == CommandFrequency.EveryDetection:
                        RunCommand(packetHeader, command);
                        break;
                    case NotificationSyslog syslog:
                        SendSyslog(packetHeader, syslog);
                        break;
                    case BatchedNotification batched:
                        AddToBatch(packetHeader, batched);
                        break;
                }
            }
        }

        // Sends the detection to the syslog server, in the log file's JSON format. Errors are logged, not thrown.
        // Sends are paused for a minute after a failure, and the detections missed are counted.
        private static void SendSyslog(PacketHeader packetHeader, NotificationSyslog syslog)
        {
            if (DateTime.UtcNow < syslog.PausedUntil)
            {
                syslog.MissedCount++;
                return;
            }

            try
            {
                foreach (string message in JsonLogLine.BuildLines(packetHeader))
                {
                    SendSyslogMessage(syslog, packetHeader.Timestamp, message);
                }

                // Sending works again, so report what was missed while it didn't.
                if (syslog.MissedCount > 0)
                {
                    string missed = syslog.MissedCount == 1 ? "1 detection wasn't" : $"{syslog.MissedCount} detections weren't";
                    Logger.WriteWarning(
                        $"{missed} sent to the syslog server {syslog.Server}:{syslog.Port} while it couldn't be reached."
                        + $"{Environment.NewLine}{Environment.NewLine}Notification: {syslog.Name}",
                        Logger.EventCode.SyslogDetectionsMissed);
                    syslog.MissedCount = 0;
                }
            }
            catch (Exception ex)
            {
                CloseSyslogConnection(syslog);
                syslog.PausedUntil = DateTime.UtcNow + s_syslogPause;
                syslog.MissedCount++;
                Logger.WriteError(
                    $"tcpTrigger failed to send a detection to the syslog server {syslog.Server}:{syslog.Port}. "
                    + $"Detections won't be sent to it for the next {s_syslogPause.TotalSeconds} seconds."
                    + $"{Environment.NewLine}{Environment.NewLine}Notification: {syslog.Name}"
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                    Logger.EventCode.SyslogSendFailed);
            }
        }

        // Sends the message over the notification's open connection, opening one first if needed. If a reused
        // connection fails, such as after the server restarted, opens a new one and sends the message once more.
        private static void SendSyslogMessage(NotificationSyslog syslog, DateTime timestamp, string message)
        {
            // The server closed the connection since the last detection.
            if (syslog.Connection != null && syslog.Connection.IsClosedByServer)
            {
                CloseSyslogConnection(syslog);
            }

            if (syslog.Connection != null)
            {
                try
                {
                    syslog.Connection.Send((int)syslog.Facility, "detection", timestamp, message);
                    syslog.LastSendUtc = DateTime.UtcNow;
                    return;
                }
                catch (Exception ex) when (ex is IOException || ex is SocketException)
                {
                    // Try once more below, with a new connection.
                    CloseSyslogConnection(syslog);
                }
            }

            syslog.Connection = OpenSyslogConnection(syslog);
            syslog.Connection.Send((int)syslog.Facility, "detection", timestamp, message);
            syslog.LastSendUtc = DateTime.UtcNow;
        }

        private static SyslogConnection OpenSyslogConnection(NotificationSyslog syslog)
        {
            switch (syslog.Protocol)
            {
                case SyslogProtocol.Tcp:
                    return SyslogConnection.Open(syslog.Server, syslog.Port, useTls: false);
                case SyslogProtocol.Tls:
                    return SyslogConnection.Open(syslog.Server, syslog.Port, useTls: true);
                default:
                    return SyslogConnection.OpenUdp(syslog.Server, syslog.Port);
            }
        }

        private static void CloseSyslogConnection(NotificationSyslog syslog)
        {
            try
            {
                syslog.Connection?.Dispose();
            }
            catch
            {
                // Closing can fail if the connection is already broken. Each message was sent when it was written,
                // so there's nothing left to lose.
            }
            syslog.Connection = null;
        }

        // True if any syslog connection is open. The detection queue thread then checks once a second for idle ones
        // to close.
        public static bool HasOpenSyslogConnections =>
            Settings.Notifications.OfType<NotificationSyslog>().Any(syslog => syslog.Connection != null);

        // Closes each syslog connection that hasn't sent a detection for s_syslogIdleTime.
        public static void CloseIdleSyslogConnections()
        {
            CloseSyslogConnections(s_syslogIdleTime);
        }

        // Closes every open syslog connection. Called when the detection queue stops.
        public static void CloseAllSyslogConnections()
        {
            CloseSyslogConnections(TimeSpan.Zero);
        }

        // Closes each open syslog connection that hasn't sent a detection for at least `idleTime`.
        private static void CloseSyslogConnections(TimeSpan idleTime)
        {
            DateTime now = DateTime.UtcNow;
            foreach (NotificationSyslog syslog in Settings.Notifications.OfType<NotificationSyslog>())
            {
                if (syslog.Connection != null && now - syslog.LastSendUtc >= idleTime)
                {
                    CloseSyslogConnection(syslog);
                }
            }
        }

        // Appends the detection to the notification's log file, rotating if needed. The file is kept open for the
        // next detection, and closed by CloseIdleLogFiles once detections stop.
        private static void WriteLog(PacketHeader packetHeader, NotificationLogFile logFile)
        {
            if (logFile.HasFailed)
            {
                return;
            }

            lock (s_logFileLock)
            {
                try
                {
                    if (logFile.Writer == null)
                    {
                        logFile.Writer = OpenLogFile(logFile.Path);
                    }

                    if (logFile.Writer.BaseStream.Length >= (long)logFile.MaxSizeMB * 1024 * 1024)
                    {
                        // Close the file to rotate it, then open the emptied file for this detection.
                        CloseLogFile(logFile);
                        if (!RotateLogFile(logFile))
                        {
                            return;
                        }
                        logFile.Writer = OpenLogFile(logFile.Path);
                    }

                    foreach (string line in JsonLogLine.BuildLines(packetHeader))
                    {
                        logFile.Writer.WriteLine(line);
                    }
                    logFile.Writer.Flush();
                    logFile.LastWriteUtc = DateTime.UtcNow;
                }
                catch (Exception ex)
                {
                    // Close the file, so the next detection tries again with a newly opened one.
                    CloseLogFile(logFile);
                    Logger.WriteError(
                        $"tcpTrigger failed to write a detection to the log file '{logFile.Path}'."
                        + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                        Logger.EventCode.LogWriteFailed);
                }
            }
        }

        // Moves the log file's contents to a .1 copy and empties the log file. Older copies move up one, to .2 and so
        // on, keeping logFile.Rotations copies. The oldest is replaced. Copies above that count, such as those left
        // after the count was lowered, are never touched. Returns false if rotating fails, after turning off logging
        // to the file. The file must be closed first.
        private static bool RotateLogFile(NotificationLogFile logFile)
        {
            try
            {
                // Move each copy up one, starting with the oldest kept, so none is overwritten before it moves.
                for (int i = logFile.Rotations - 1; i >= 1; i--)
                {
                    string copy = $"{logFile.Path}.{i}";
                    if (File.Exists(copy))
                    {
                        string nextCopy = $"{logFile.Path}.{i + 1}";
                        File.Delete(nextCopy);
                        File.Move(copy, nextCopy);
                    }
                }

                File.Copy(logFile.Path, logFile.Path + ".1", true);
                using (FileStream fileStream = File.Open(logFile.Path, FileMode.Open))
                {
                    fileStream.SetLength(0);
                }

                string copies = logFile.Rotations == 1
                    ? ", replacing any previous copy."
                    : $". Older copies moved up one number, keeping the newest {logFile.Rotations}.";
                Logger.Write(
                    $"The log file '{logFile.Path}' reached its {logFile.MaxSizeMB} MB limit. "
                    + $"Its contents were moved to '{logFile.Path}.1'{copies}",
                    Logger.EventCode.LogRotated);
                return true;
            }
            catch (Exception ex)
            {
                logFile.HasFailed = true;
                Logger.WriteError(
                    $"Logging to the file '{logFile.Path}' has been disabled because it "
                    + $"reached its {logFile.MaxSizeMB} MB limit and failed to rotate."
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                    Logger.EventCode.LogRotationFailed);
                return false;
            }
        }

        // Opens the log file for appending, creating it if needed. Others can still read, write, and delete it while
        // it's open, so the log can be viewed or tailed during a burst of detections.
        internal static StreamWriter OpenLogFile(string path)
        {
            FileStream stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return new StreamWriter(stream);
        }

        private static void CloseLogFile(NotificationLogFile logFile)
        {
            try
            {
                logFile.Writer?.Dispose();
            }
            catch
            {
                // Each detection was flushed when it was written, so there's nothing left to lose.
            }
            logFile.Writer = null;
        }

        // True if any log file is open. The detection queue thread then checks once a second for idle ones to close.
        public static bool HasOpenLogFiles =>
            Settings.Notifications.OfType<NotificationLogFile>().Any(logFile => logFile.Writer != null);

        // Closes each log file that hasn't been written to for s_logFileIdleTime.
        public static void CloseIdleLogFiles()
        {
            CloseLogFiles(s_logFileIdleTime);
        }

        // Closes every open log file. Called when the detection queue stops.
        public static void CloseAllLogFiles()
        {
            CloseLogFiles(TimeSpan.Zero);
        }

        // Closes each open log file that hasn't been written to for at least `idleTime`.
        private static void CloseLogFiles(TimeSpan idleTime)
        {
            lock (s_logFileLock)
            {
                DateTime now = DateTime.UtcNow;
                foreach (NotificationLogFile logFile in Settings.Notifications.OfType<NotificationLogFile>())
                {
                    if (logFile.Writer != null && now - logFile.LastWriteUtc >= idleTime)
                    {
                        CloseLogFile(logFile);
                    }
                }
            }
        }

        // Writes a detection that matched an ignore rule to the tcpTrigger/Ignored event log. Called on the packet
        // threads, and only while that log is enabled.
        public static void WriteIgnoredEventLog(PacketHeader packetHeader, IgnoreRule rule)
        {
            WriteEventLog(packetHeader, string.IsNullOrEmpty(rule.Name) ? NoValue : rule.Name);
        }

        // Writes the detection to the tcpTrigger/Detections event log, with each detail in its own field. With
        // `ignoreRule`, writes it to tcpTrigger/Ignored instead, with the rule's name.
        private static void WriteEventLog(PacketHeader packetHeader, string ignoreRule = null)
        {
            string sourceIp = packetHeader.SourceIP.ToString();
            string destinationIp = packetHeader.DestinationIP.ToString();

            switch (packetHeader.MatchType)
            {
                case PacketMatch.IcmpRequest:
                    Logger.WriteIcmpDetection(
                        sourceIp, destinationIp, GetTtl(packetHeader), packetHeader.IcmpTypeName, ignoreRule);
                    break;
                case PacketMatch.TcpConnect:
                    Logger.WriteTcpDetection(
                        sourceIp, packetHeader.SourcePort, destinationIp, packetHeader.DestinationPort,
                        GetTtl(packetHeader), packetHeader.TcpFlagNames, ignoreRule);
                    break;
                case PacketMatch.UdpCommunication:
                    Logger.WriteUdpDetection(
                        sourceIp, packetHeader.SourcePort, destinationIp, packetHeader.DestinationPort, GetTtl(packetHeader),
                        ignoreRule);
                    break;
                case PacketMatch.NamePoisoning:
                    List<NamePoisoningAnswer> answers = packetHeader.NamePoisoningAnswers;
                    IEnumerable<IPAddress> answeredAddresses = answers.SelectMany(answer => answer.Addresses).Distinct();
                    IEnumerable<IPAddress> sourceIps = new[] { packetHeader.SourceIP }.Concat(answers.Select(answer => answer.Source)).Distinct();
                    byte? ttl = packetHeader.NamePoisoningSourceTtl;
                    Logger.WriteNamePoisoningDetection(
                        string.Join(", ", packetHeader.NamePoisoningProtocolNames),
                        sourceIp,
                        destinationIp,
                        packetHeader.NamePoisoningLookupName,
                        string.Join(", ", answeredAddresses),
                        string.Join(", ", sourceIps),
                        ttl.HasValue ? ttl.Value.ToString() : NoValue,
                        ignoreRule);
                    break;
            }
        }

        // The TTL as text. NoValue for IPv6, since the hop limit isn't captured.
        private static string GetTtl(PacketHeader packetHeader)
        {
            return packetHeader.IsIPv6 ? NoValue : packetHeader.Ttl.ToString();
        }

        // Runs the command, with any variables in its arguments replaced.
        private static void RunCommand(PacketHeader packetHeader, NotificationCommand command)
        {
            try
            {
                Process.Start(
                    command.Path,
                    UserVariableExpansion.GetExpandedString(command.Arguments ?? string.Empty, packetHeader));
            }
            catch (Exception ex)
            {
                Logger.WriteError(
                    $"tcpTrigger failed to run the command '{command.Path}' for a detection."
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                    Logger.EventCode.CommandFailed);
            }
        }

        // Runs the command once for a batch of detections from one source IP, with any variables in its arguments
        // replaced.
        private static void RunCommand(IPAddress sourceIp, DetectionSummary summary, NotificationCommand command)
        {
            try
            {
                Process.Start(
                    command.Path,
                    UserVariableExpansion.GetExpandedString(command.Arguments ?? string.Empty, sourceIp, summary));
            }
            catch (Exception ex)
            {
                Logger.WriteError(
                    $"tcpTrigger failed to run the command '{command.Path}' for detections from {sourceIp}."
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                    Logger.EventCode.CommandFailed);
            }
        }

        // Adds the detection to the notification's batch for its source IP and kind. SendDueBatches sends it later.
        private static void AddToBatch(PacketHeader packetHeader, BatchedNotification notification)
        {
            (IPAddress SourceIP, bool IsNamePoisoning) key = (packetHeader.SourceIP, packetHeader.MatchType == PacketMatch.NamePoisoning);
            if (!notification.Batches.TryGetValue(key, out DetectionBatch batch))
            {
                if (notification.Batches.Count >= MaxBatchedSources)
                {
                    notification.SkippedCount++;
                    return;
                }
                batch = new DetectionBatch();
                notification.Batches.Add(key, batch);
            }

            if (batch.Summary.Count == 0)
            {
                batch.FirstDetection = DateTime.UtcNow;
            }
            batch.Summary.Add(packetHeader);
        }

        // True if any batched notification still has batches to send or a rate limit to wait out.
        public static bool HasBatches =>
            Settings.Notifications.OfType<BatchedNotification>().Any(notification => notification.Batches.Count > 0);

        // Sends the batches that are due, and removes the ones whose source has gone quiet.
        // A batch is due once two things have passed: the wait time since its first detection, and its gap since
        // it was last sent. If the gap passes with nothing new, the source has gone quiet, so the batch is removed.
        // A name poisoning source has gone quiet once a lookup goes unanswered instead. The source's next detection
        // starts a new batch at the normal rate limit. Due connection batches are then sent within the hourly cap.
        public static void SendDueBatches()
        {
            DateTime now = DateTime.UtcNow;
            foreach (BatchedNotification notification in Settings.Notifications.OfType<BatchedNotification>())
            {
                List<KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch>> dueConnections =
                    new List<KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch>>();

                foreach (KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch> pair in notification.Batches.ToList())
                {
                    DetectionBatch batch = pair.Value;
                    bool isWaitOver = now >= batch.FirstDetection.AddSeconds(notification.WaitSeconds);
                    bool isGapOver = now >= batch.LastSent + GetGap(notification, batch);
                    bool isQuiet = pair.Key.IsNamePoisoning ? IsLookupMissed(batch, now) : isGapOver;

                    if (batch.Summary.Count > 0 && isWaitOver && isGapOver)
                    {
                        // Name poisoning batches and commands skip the hourly cap.
                        if (pair.Key.IsNamePoisoning || notification is NotificationCommand)
                        {
                            SendBatch(notification, pair.Key.SourceIP, batch);
                        }
                        else
                        {
                            dueConnections.Add(pair);
                        }
                    }
                    else if (batch.Summary.Count == 0 && isQuiet)
                    {
                        notification.Batches.Remove(pair.Key);
                    }
                }

                SendConnections(notification, dueConnections, now);

                // Report any detections left out, once the notification has room for new sources again.
                if (notification.Batches.Count < MaxBatchedSources)
                {
                    ReportSkipped(notification);
                }
            }
        }

        // Sends the due connection batches within the hourly cap. Each is sent on its own while there are enough
        // messages left this hour. If there are more batches than that, they're all sent together in one message.
        // With none left, they wait, still collecting detections, until the oldest message of the hour expires.
        private static void SendConnections(
            BatchedNotification notification, List<KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch>> due,
            DateTime now)
        {
            if (due.Count == 0)
            {
                return;
            }

            // Forget messages sent more than an hour ago.
            while (notification.RecentSends.Count > 0 && notification.RecentSends.Peek() <= now - s_capWindow)
            {
                notification.RecentSends.Dequeue();
            }

            int messagesLeft = MaxMessagesPerHour - notification.RecentSends.Count;
            if (messagesLeft <= 0)
            {
                return;
            }

            if (due.Count <= messagesLeft)
            {
                foreach (KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch> pair in due)
                {
                    SendBatch(notification, pair.Key.SourceIP, pair.Value);
                    notification.RecentSends.Enqueue(now);
                }
            }
            else
            {
                SendCombined(notification, due.ConvertAll(item => item.Value));
                notification.RecentSends.Enqueue(now);
            }
        }

        // Sends every batch that's waiting, due or not, so stopping or reloading doesn't lose them. Connection batches
        // are sent separately if the hourly cap has room for all of them. If not, they're sent together in one
        // message, even when the cap has already been reached. Returns the sends, so the caller can wait for them.
        public static Task[] SendAllBatches()
        {
            DateTime now = DateTime.UtcNow;
            List<Task> sends = new List<Task>();
            foreach (BatchedNotification notification in Settings.Notifications.OfType<BatchedNotification>())
            {
                ReportSkipped(notification);

                List<KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch>> connections =
                    new List<KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch>>();

                foreach (KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch> pair in notification.Batches)
                {
                    if (pair.Value.Summary.Count == 0)
                    {
                        continue;
                    }
                    // Name poisoning batches and commands skip the hourly cap.
                    if (pair.Key.IsNamePoisoning || notification is NotificationCommand)
                    {
                        sends.Add(SendBatch(notification, pair.Key.SourceIP, pair.Value));
                    }
                    else
                    {
                        connections.Add(pair);
                    }
                }

                if (connections.Count == 0)
                {
                    continue;
                }
                int messagesLeft = MaxMessagesPerHour - notification.RecentSends.Count(sent => sent > now - s_capWindow);
                if (connections.Count <= messagesLeft)
                {
                    foreach (KeyValuePair<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch> pair in connections)
                    {
                        sends.Add(SendBatch(notification, pair.Key.SourceIP, pair.Value));
                    }
                }
                else
                {
                    sends.Add(SendCombined(notification, connections.ConvertAll(item => item.Value)));
                }
            }
            return sends.ToArray();
        }

        // Logs how many detections were left out of the notification, if any, and resets the count.
        private static void ReportSkipped(BatchedNotification notification)
        {
            if (notification.SkippedCount == 0)
            {
                return;
            }

            string detections = notification.SkippedCount == 1 ? "1 detection was" : $"{notification.SkippedCount:N0} detections were";
            Logger.WriteWarning(
                $"{detections} left out of a notification because detections from {MaxBatchedSources:N0} sources "
                + "were already waiting. They were still written to the event log."
                + $"{Environment.NewLine}{Environment.NewLine}Notification: {notification.Name}",
                Logger.EventCode.NotificationSourcesSkipped);
            notification.SkippedCount = 0;
        }

        // Starts sending the batch on another thread, then empties the batch. Each sender logs its own errors.
        private static Task SendBatch(BatchedNotification notification, IPAddress sourceIp, DetectionBatch batch)
        {
            // The summary being sent is replaced with an empty one below, so it isn't changed while it's still being sent.
            Task send = StartSend(notification, sourceIp, batch.Summary);
            MarkSent(batch);
            return send;
        }

        // Starts sending several sources' batches together in one message, then empties them. The template's source
        // variables list the sources, and the detections are in time order.
        private static Task SendCombined(BatchedNotification notification, List<DetectionBatch> batches)
        {
            DetectionSummary summary = DetectionSummary.Combine(batches.ConvertAll(batch => batch.Summary));
            Task send = StartSend(notification, null, summary);
            foreach (DetectionBatch batch in batches)
            {
                MarkSent(batch);
            }
            return send;
        }

        // Starts sending the detections on a thread-pool thread, so a slow DNS lookup or server doesn't hold up the
        // detection queue. sourceIp is null for a message that covers several sources.
        private static Task StartSend(BatchedNotification notification, IPAddress sourceIp, DetectionSummary summary)
        {
            switch (notification)
            {
                case NotificationEmail email:
                    return Task.Run(() => EmailNotifier.Send(email, sourceIp, summary));
                case NotificationWebhook webhook:
                    return Task.Run(() => WebhookNotifier.Send(webhook, sourceIp, summary));
                case NotificationCommand command:
                    return Task.Run(() => RunCommand(sourceIp, summary, command));
                default:
                    return Task.CompletedTask;
            }
        }

        // Empties a batch that was just sent, and counts the send for its backoff.
        private static void MarkSent(DetectionBatch batch)
        {
            batch.Summary = new DetectionSummary();
            batch.LastSent = DateTime.UtcNow;
            batch.SendCount++;
        }

        // True if a name poisoning lookup has gone unanswered since the batch was last sent. Name poisoning answers only
        // come with lookups, so a gap can pass with nothing new while the source is still answering. A lookup always
        // runs within the max interval of the last one. The extra minute covers the lookup itself.
        private static bool IsLookupMissed(DetectionBatch batch, DateTime now)
        {
            return now >= batch.LastSent.AddMinutes(Settings.NamePoisoningMaxIntervalMinutes + 1);
        }

        // Returns how long a batch waits after it's sent. It starts at the rate limit and doubles with each send after
        // the first, up to 2 hours. A rate limit of 2 hours or more is used as it is.
        private static TimeSpan GetGap(BatchedNotification notification, DetectionBatch batch)
        {
            TimeSpan gap = TimeSpan.FromMinutes(notification.RateLimitMinutes);
            if (gap >= s_maxBackoff)
            {
                return gap;
            }

            // The loop stops at the cap, so the gap can't overflow.
            for (int send = 1; send < batch.SendCount && gap < s_maxBackoff; send++)
            {
                gap = TimeSpan.FromTicks(gap.Ticks * 2);
            }
            return gap < s_maxBackoff ? gap : s_maxBackoff;
        }
    }
}

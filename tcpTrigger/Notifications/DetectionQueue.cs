using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace tcpTrigger
{
    // Runs the notifications for detections on a single background thread,
    // so slow notifications don't delay packet capture.
    internal class DetectionQueue
    {
        // Maximum time Stop waits for queued detections to finish. After that, the rest are only written to the event
        // log.
        private static readonly TimeSpan s_stopTimeout = TimeSpan.FromSeconds(10);

        // How often the thread checks for batches that are due, and log files and syslog connections that are idle,
        // while any batches are waiting or any log files or syslog connections are open.
        private static readonly TimeSpan s_checkInterval = TimeSpan.FromSeconds(1);

        // Maximum time to wait for the last batches to send when stopping. Less than s_stopTimeout.
        private static readonly TimeSpan s_lastBatchesTimeout = TimeSpan.FromSeconds(5);

        // The most detections that can wait in the queue. Detections that arrive while the queue is full are dropped,
        // so a flood can't use up the service's memory.
        private const int MaxQueuedDetections = 100000;

        // Detections waiting for their notifications to run.
        private readonly BlockingCollection<PacketHeader> _detections = new BlockingCollection<PacketHeader>(MaxQueuedDetections);
        private Thread _worker;

        // The number of detections dropped because the queue was full. Reported once the queue empties.
        private int _droppedCount;

        // Set when Stop has waited long enough. The detections left are written to the event log without running their
        // notifications, so the thread ends soon after.
        private volatile bool _isSkippingNotifications;

        // Starts the background thread that runs notifications.
        public void Start()
        {
            _worker = new Thread(RunNotifications)
            {
                IsBackground = true,
                Name = "tcpTrigger notifications"
            };
            _worker.Start();
        }

        // Queues a detection. Called by the packet listeners. If the queue is full, the detection is dropped and counted.
        public void Add(PacketHeader header)
        {
            try
            {
                if (!_detections.TryAdd(header))
                {
                    Interlocked.Increment(ref _droppedCount);
                }
            }
            catch (InvalidOperationException)
            {
                // The queue has been stopped. A detection that arrives while the service is stopping is dropped.
            }
        }

        // Stops accepting detections, then waits for the queued ones to finish. Doesn't return until the thread has ended,
        // so the old thread is never still running when new settings are loaded.
        public void Stop()
        {
            _detections.CompleteAdding();
            if (!_worker.Join(s_stopTimeout))
            {
                _isSkippingNotifications = true;
                _worker.Join();
                Logger.WriteError(
                    $"tcpTrigger stopped before all queued detections finished. Notifications for detections still queued after {s_stopTimeout.TotalSeconds} seconds were not run.",
                    Logger.EventCode.QueuedDetectionsDropped);
            }
        }

        // Runs the notifications for each detection (on the background thread) in the order they were queued.
        // Also sends the batches that are due and closes idle log files and syslog connections, checking once a
        // second while any batches are waiting or any log files or syslog connections are open.
        private void RunNotifications()
        {
            // The loop ends once Stop is called and the queue is empty.
            while (!_detections.IsCompleted)
            {
                try
                {
                    // Wait for the next detection. If batches are waiting or log files or syslog connections are open,
                    // wake at least once a second, so batches go out on time and idle ones are closed.
                    bool hasWork = NotificationRunner.HasBatches
                        || NotificationRunner.HasOpenLogFiles
                        || NotificationRunner.HasOpenSyslogConnections;
                    TimeSpan timeout = hasWork ? s_checkInterval : Timeout.InfiniteTimeSpan;
                    if (_detections.TryTake(out PacketHeader detection, timeout))
                    {
                        if (_isSkippingNotifications)
                        {
                            NotificationRunner.WriteEventLog(detection);
                        }
                        else
                        {
                            NotificationRunner.Run(detection);
                        }
                    }
                    if (_detections.Count == 0)
                    {
                        ReportDropped();
                    }
                    NotificationRunner.SendDueBatches();
                    NotificationRunner.CloseIdleLogFiles();
                    NotificationRunner.CloseIdleSyslogConnections();
                }
                catch (Exception ex)
                {
                    Logger.WriteError(
                        "tcpTrigger failed to run the notifications for a detection."
                        + $"{Environment.NewLine}{Environment.NewLine}{ex.GetType().Name}: {ex.Message}",
                        Logger.EventCode.NotificationFailed);
                }
            }

            // Send the batches still waiting, so stopping or reloading doesn't lose them.
            Task.WaitAll(NotificationRunner.SendAllBatches(), s_lastBatchesTimeout);
            NotificationRunner.CloseAllLogFiles();
            NotificationRunner.CloseAllSyslogConnections();
        }

        // Logs how many detections were dropped because the queue was full, if any, and resets the count.
        private void ReportDropped()
        {
            int dropped = Interlocked.Exchange(ref _droppedCount, 0);
            if (dropped == 0)
            {
                return;
            }

            string detections = dropped == 1 ? "1 detection was" : $"{dropped:N0} detections were";
            Logger.WriteError(
                $"{detections} dropped because {MaxQueuedDetections:N0} detections were already waiting for their notifications. "
                + "Dropped detections weren't written to the event log or sent to any notification.",
                Logger.EventCode.DetectionQueueFull);
        }
    }
}

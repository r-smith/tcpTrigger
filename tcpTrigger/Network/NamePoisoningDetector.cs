using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;

namespace tcpTrigger
{
    // Runs name poisoning lookups on a background thread. Waits a random time between the min and max interval,
    // runs a lookup on the network interfaces being monitored, and queues a detection for each network adapter
    // that got answers, unless an ignore rule matches it. Then repeats.
    internal class NamePoisoningDetector
    {
        private static readonly Random s_random = new Random();

        // Detections are queued here for their notifications to run.
        private readonly DetectionQueue _detectionQueue;

        // Set when stopping. Also ends a lookup that's running.
        private readonly ManualResetEvent _stopSignal = new ManualResetEvent(false);

        // The network interfaces being monitored. Replaced when the listeners restart after a network change,
        // so the wait for the next lookup carries on rather than starting over.
        private List<TcpTriggerInterface> _interfaces = new List<TcpTriggerInterface>();
        private readonly object _interfacesLock = new object();

        private Thread _worker;

        public NamePoisoningDetector(DetectionQueue detectionQueue)
        {
            _detectionQueue = detectionQueue;
        }

        // The lookup that's running, or null between lookups.
        private volatile NamePoisoningLookup _currentLookup;

        // True while a lookup is running. The packet listeners only pass on packets then.
        public bool IsLookupRunning => _currentLookup != null;

        // Starts the background thread that runs the lookups.
        public void Start()
        {
            _worker = new Thread(RunLookups)
            {
                IsBackground = true,
                Name = "tcpTrigger name poisoning"
            };
            _worker.Start();
        }

        // Stops the thread, ending a lookup that's running.
        public void Stop()
        {
            _stopSignal.Set();
            _worker?.Join();
            _stopSignal.Dispose();
        }

        // Sets the network interfaces to send lookups on. Called whenever the listeners start.
        public void SetInterfaces(List<TcpTriggerInterface> interfaces)
        {
            lock (_interfacesLock)
            {
                _interfaces = interfaces;
            }
        }

        // Checks a packet from a packet listener, sent from the NetBIOS or mDNS port, for an answer to the lookup
        // that's running. ttl is the packet's TTL, or null for IPv6. receivedOn is the listener's network interface.
        // Returns true if it's an answer, and false between lookups.
        public bool CheckPacket(int sourcePort, byte[] buffer, int offset, int length, IPAddress source, byte? ttl,
            TcpTriggerInterface receivedOn)
        {
            NamePoisoningLookup lookup = _currentLookup;
            return lookup != null && lookup.CheckListenerPacket(sourcePort, buffer, offset, length, source, ttl, receivedOn);
        }

        private void RunLookups()
        {
            while (!_stopSignal.WaitOne(GetRandomWait()))
            {
                List<TcpTriggerInterface> interfaces;
                lock (_interfacesLock)
                {
                    interfaces = _interfaces;
                }

                try
                {
                    using (NamePoisoningLookup lookup = new NamePoisoningLookup(interfaces, Settings.NamePoisoningLookupName, _stopSignal))
                    {
                        _currentLookup = lookup;
                        try
                        {
                            lookup.Run();
                        }
                        finally
                        {
                            _currentLookup = null;
                        }

                        // One detection for each network adapter that got answers. An adapter's IPv4 and IPv6
                        // interfaces have the same GUID, so their answers go in the same detection.
                        List<NamePoisoningAnswer> answers = lookup.GetAnswers();
                        foreach (IGrouping<string, NamePoisoningAnswer> adapterAnswers in answers.GroupBy(answer => answer.Interface.Guid))
                        {
                            PacketHeader detection = new PacketHeader(Settings.NamePoisoningLookupName, adapterAnswers.ToList());
                            IgnoreRule ignoreRule = PacketMatcher.FindIgnoreRule(detection);
                            if (ignoreRule == null)
                            {
                                _detectionQueue.Add(detection);
                            }
                            else if (Logger.IsIgnoredLogEnabled)
                            {
                                NotificationRunner.WriteIgnoredEventLog(detection, ignoreRule);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.WriteError(
                        "tcpTrigger failed to run a name poisoning lookup."
                        + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                        Logger.EventCode.NamePoisoningLookupFailed);
                }
            }
        }

        // A random wait between the min and max interval.
        private static TimeSpan GetRandomWait()
        {
            int minSeconds = Settings.NamePoisoningMinIntervalMinutes * 60;
            int maxSeconds = Settings.NamePoisoningMaxIntervalMinutes * 60;
            return TimeSpan.FromSeconds(s_random.Next(minSeconds, maxSeconds + 1));
        }
    }
}

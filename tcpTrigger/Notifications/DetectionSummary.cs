using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace tcpTrigger
{
    // The detections in a batch, for an email or webhook message. Only the first detections are kept, so a source that
    // keeps sending can't use up the service's memory. Totals for every detection are kept for the variables that
    // need them, such as {DETECTION_COUNT} and {DESTINATION_SERVICES}.
    internal class DetectionSummary
    {
        // The most detections kept. {DETECTION_LOG} lists these, then counts the rest.
        public const int MaxKeptDetections = 100;

        // The first detections, in the order they arrived.
        public List<PacketHeader> Detections { get; } = new List<PacketHeader>();

        // How many detections there are, including the ones that weren't kept.
        public int Count { get; private set; }

        // Each value is listed once, in the order it was first seen.
        public List<IPAddress> SourceIps { get; } = new List<IPAddress>();
        public List<IPAddress> DestinationIps { get; } = new List<IPAddress>();
        public List<string> DestinationMacs { get; } = new List<string>();
        public List<string> SourceOsGuesses { get; } = new List<string>();
        public List<string> LookupNames { get; } = new List<string>();
        public List<IPAddress> AnsweredAddresses { get; } = new List<IPAddress>();

        // The destination ports of the TCP and UDP detections, and whether there are any ICMP detections.
        public HashSet<ushort> TcpPorts { get; } = new HashSet<ushort>();
        public HashSet<ushort> UdpPorts { get; } = new HashSet<ushort>();
        public bool HasIcmp { get; private set; }

        // The answered addresses already listed. A name poisoning detection can have many answers, so they're
        // looked up here rather than searched for in the list.
        private readonly HashSet<IPAddress> _answeredAddressSet = new HashSet<IPAddress>();

        // Adds the detection to the totals. Keeps it if fewer than MaxKeptDetections are kept.
        public void Add(PacketHeader detection)
        {
            Count++;
            if (Detections.Count < MaxKeptDetections)
            {
                Detections.Add(detection);
            }

            AddDistinct(SourceIps, detection.SourceIP);
            AddDistinct(DestinationIps, detection.DestinationIP);
            AddDistinct(DestinationMacs, detection.DestinationMacAsString);
            AddDistinct(SourceOsGuesses, UserVariableExpansion.GetSourceOsGuess(detection));

            switch (detection.MatchType)
            {
                case PacketMatch.TcpConnect:
                    TcpPorts.Add(detection.DestinationPort);
                    break;
                case PacketMatch.UdpCommunication:
                    UdpPorts.Add(detection.DestinationPort);
                    break;
                case PacketMatch.IcmpRequest:
                    HasIcmp = true;
                    break;
                case PacketMatch.NamePoisoning:
                    AddDistinct(LookupNames, detection.NamePoisoningLookupName);
                    foreach (IPAddress address in detection.NamePoisoningAnswers.SelectMany(answer => answer.Addresses))
                    {
                        AddAnsweredAddress(address);
                    }
                    break;
            }
        }

        // Combines several sources' summaries into one, for a message that covers all of them. The kept detections
        // are the earliest across all the summaries, in time order.
        public static DetectionSummary Combine(List<DetectionSummary> summaries)
        {
            DetectionSummary combined = new DetectionSummary();
            foreach (DetectionSummary summary in summaries.OrderBy(item => item.Detections[0].Timestamp))
            {
                combined.Count += summary.Count;
                AddAllDistinct(combined.SourceIps, summary.SourceIps);
                AddAllDistinct(combined.DestinationIps, summary.DestinationIps);
                AddAllDistinct(combined.DestinationMacs, summary.DestinationMacs);
                AddAllDistinct(combined.SourceOsGuesses, summary.SourceOsGuesses);
                AddAllDistinct(combined.LookupNames, summary.LookupNames);
                foreach (IPAddress address in summary.AnsweredAddresses)
                {
                    combined.AddAnsweredAddress(address);
                }
                combined.TcpPorts.UnionWith(summary.TcpPorts);
                combined.UdpPorts.UnionWith(summary.UdpPorts);
                combined.HasIcmp |= summary.HasIcmp;
            }

            combined.Detections.AddRange(summaries
                .SelectMany(summary => summary.Detections)
                .OrderBy(detection => detection.Timestamp)
                .Take(MaxKeptDetections));
            return combined;
        }

        // Adds the address to AnsweredAddresses, unless it's already there.
        private void AddAnsweredAddress(IPAddress address)
        {
            if (_answeredAddressSet.Add(address))
            {
                AnsweredAddresses.Add(address);
            }
        }

        // Adds the value to the list, unless it's already there. These lists are short.
        private static void AddDistinct<T>(List<T> list, T value)
        {
            if (!list.Contains(value))
            {
                list.Add(value);
            }
        }

        // Adds each value to the list, unless it's already there.
        private static void AddAllDistinct<T>(List<T> list, List<T> values)
        {
            foreach (T value in values)
            {
                AddDistinct(list, value);
            }
        }
    }
}

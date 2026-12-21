using System;
using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;

namespace tcpTrigger.GUI.Models
{
    public class DetectionEvent : INotifyPropertyChanged
    {
        public DateTime Timestamp { get; set; }
        public MatchType Type { get; set; }
        public string Action
        {
            get
            {
                switch (Type)
                {
                    case MatchType.ICMP:
                        return "ICMP request";
                    case MatchType.TCP:
                        return "TCP connection";
                    case MatchType.UDP:
                        return "UDP connection";
                    case MatchType.NamePoisoning:
                        return "Name poisoning";
                    default:
                        return string.Empty;
                }
            }
        }
        public IPAddress SourceIP { get; set; }
        public IPAddress DestinationIP { get; set; }
        public int SourcePort { get; set; }
        public int DestinationPort { get; set; }

        // For name poisoning detections: the protocols that answered, such as "LLMNR, mDNS", the name that
        // was looked up, and the addresses it was answered with. Null for other detections.
        public string Protocols { get; set; }
        public string LookupName { get; set; }
        public string AnsweredWith { get; set; }

        // The name of a well-known destination port, such as "SMB", or null.
        public string PortName
        {
            get { return PortNames.Get(Type, DestinationPort); }
        }

        // For the detailed view's Service column: "Name poisoning" for name poisoning detections, otherwise
        // the port's name.
        public string ServiceName
        {
            get { return Type == MatchType.NamePoisoning ? "Name poisoning" : PortName; }
        }

        // For the detailed view's Protocol column: TCP, ICMP, or UDP. Blank for name poisoning detections.
        public string Protocol
        {
            get { return Type == MatchType.NamePoisoning ? null : Type.ToString(); }
        }

        // String showing the full source and destination endpoints ("10.0.0.8:51234 ➝ 10.0.0.3:445")
        public string Endpoints
        {
            get
            {
                if (SourceIP == null || DestinationIP == null)
                {
                    return string.Empty;
                }
                if (Type == MatchType.ICMP)
                {
                    return $"{SourceIP} ➝ {DestinationIP}";
                }
                if (Type == MatchType.NamePoisoning)
                {
                    return $"{SourceIP} ➝ {DestinationIP}, answered with {AnsweredWith}";
                }
                return $"{new IPEndPoint(SourceIP, SourcePort)} ➝ {new IPEndPoint(DestinationIP, DestinationPort)}";
            }
        }

        // UI state for MonitorView: whether this detection's details are open.
        private bool _showDetails;
        public bool ShowDetails
        {
            get { return _showDetails; }
            set
            {
                _showDetails = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

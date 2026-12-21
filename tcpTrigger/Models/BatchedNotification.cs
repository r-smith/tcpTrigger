using System;
using System.Collections.Generic;
using System.Net;

namespace tcpTrigger
{
    // A notification that sends detections in batches, one batch per source IP and kind. Detections are collected for
    // the wait time and sent together, at most once per rate limit.
    internal abstract class BatchedNotification : Notification
    {
        public int RateLimitMinutes { get; set; }
        public int WaitSeconds { get; set; }

        // Detections waiting to be sent, one batch per source IP and kind. A source's name poisoning detections are
        // batched apart from its other detections, so they're sent separately. Only used on the detection queue thread.
        public Dictionary<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch> Batches { get; }
            = new Dictionary<(IPAddress SourceIP, bool IsNamePoisoning), DetectionBatch>();

        // When each connection message was sent in the last hour, oldest first, in UTC. The hourly cap counts these.
        // Only used on the detection queue thread.
        public Queue<DateTime> RecentSends { get; } = new Queue<DateTime>();

        // Detections left out of this notification's messages because too many sources were already waiting.
        // Only used on the detection queue thread.
        public int SkippedCount { get; set; }
    }
}

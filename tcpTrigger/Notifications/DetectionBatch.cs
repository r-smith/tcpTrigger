using System;

namespace tcpTrigger
{
    // Detections of one kind from one source IP, waiting to be sent together.
    internal class DetectionBatch
    {
        // The detections waiting to be sent. Replaced with an empty summary each time the batch is sent.
        public DetectionSummary Summary { get; set; } = new DetectionSummary();

        // When the first waiting detection arrived, in UTC.
        public DateTime FirstDetection { get; set; }

        // When this batch was last sent, in UTC.
        public DateTime LastSent { get; set; }

        // How many times this batch has been sent since its source became active. Each send after the first doubles
        // the time until the next one. The batch is removed once its source goes quiet, which starts the count over.
        public int SendCount { get; set; }
    }
}

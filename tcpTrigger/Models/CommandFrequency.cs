namespace tcpTrigger
{
    // How often a command notification runs: for each detection, or once per source IP, batched like an email.
    internal enum CommandFrequency
    {
        EachDetection,
        PerSource
    }
}

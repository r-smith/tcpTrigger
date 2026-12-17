namespace tcpTrigger
{
    // How often a command notification runs: for every detection, or grouped by source IP, batched like an email.
    internal enum CommandFrequency
    {
        EveryDetection,
        GroupedBySource
    }
}

namespace tcpTrigger.GUI.Models
{
    // How often a command notification runs: for every detection, or grouped by source IP, batched like an email.
    public enum CommandFrequency
    {
        EveryDetection,
        GroupedBySource
    }
}

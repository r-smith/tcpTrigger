namespace tcpTrigger.GUI.Models
{
    // How often a command notification runs: for each detection, or once per source IP, batched like an email.
    public enum CommandFrequency
    {
        EachDetection,
        PerSource
    }
}

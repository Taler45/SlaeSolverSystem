namespace LoadBalancer.API.Options;

public class AutoScalingOptions
{
    public bool Enabled { get; set; } = false;
    public List<string> ExtraServers { get; set; } = new();
    public int ScaleUpAfterSeconds { get; set; } = 10;
    public int ScaleDownAfterSeconds { get; set; } = 60;
    public int CooldownSeconds { get; set; } = 30;
}
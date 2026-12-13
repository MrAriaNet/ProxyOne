namespace ProxyOne.Core.Models;

public sealed class PortMapRule
{
    public int Id { get; set; }
    public bool Enabled { get; set; } = true;
    public string Name { get; set; } = string.Empty;
    public string BindAddress { get; set; } = "0.0.0.0";
    public int LocalPort { get; set; }
    public string RemoteHost { get; set; } = string.Empty;
    public int RemotePort { get; set; }
}

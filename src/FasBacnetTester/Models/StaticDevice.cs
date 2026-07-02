namespace FasBacnetTester.Models;

/// <summary>
/// A statically-declared device (from a known topology, e.g. a partner's YABE export)
/// to read directly, bypassing broadcast Who-Is discovery.
/// </summary>
public sealed class StaticDevice
{
    /// <summary>Device object instance number (e.g. 15000 for Panel_N-001).</summary>
    public uint DeviceId { get; set; }

    /// <summary>BACnet/IP address as "IP" or "IP:port" (port defaults to 47808).</summary>
    public string Address { get; set; } = string.Empty;
}

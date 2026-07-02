using System.IO.BACnet;

namespace FasBacnetTester.Models;

/// <summary>
/// A BACnet device found via Who-Is / I-Am, plus the objects read from its object-list.
/// </summary>
public sealed class DiscoveredDevice
{
    public uint DeviceId { get; init; }

    public BacnetAddress Address { get; init; } = null!;

    /// <summary>Objects reported by the device's object-list property.</summary>
    public List<BacnetObjectId> Objects { get; } = new();

    /// <summary>
    /// Per-object interpretation metadata (Alarm_Values / Fault_Values), read once at
    /// discovery for multi-state objects. Keyed by object id. Absent = no state tables.
    /// </summary>
    public Dictionary<BacnetObjectId, ObjectMetadata> Metadata { get; } = new();

    public override string ToString() => $"Device {DeviceId} @ {Address} ({Objects.Count} objects)";
}

using System.Collections.Concurrent;
using System.IO.BACnet;
using FasBacnetTester.Models;

namespace FasBacnetTester.Services;

/// <summary>
/// Broadcasts Who-Is, collects I-Am replies, then reads each device's object-list.
/// Read-only: never writes to any device (fire-alarm safety).
/// </summary>
public sealed class DeviceDiscoveryService
{
    private readonly BacnetClient _client;
    private readonly ConcurrentDictionary<uint, DiscoveredDevice> _devices = new();

    public DeviceDiscoveryService(BacnetClient client)
    {
        _client = client;
    }

    public async Task<IReadOnlyList<DiscoveredDevice>> DiscoverAsync(AppConfig config)
    {
        _client.OnIam += OnIam;
        try
        {
            if (!string.IsNullOrWhiteSpace(config.BbmdAddress))
                await RemoteWhoIsAsync(config);
            else if (config.StaticDevices.Count > 0)
                await ProbeStaticDevicesAsync(config);
            else
                await BroadcastWhoIsAsync(config);
        }
        finally
        {
            _client.OnIam -= OnIam;
        }

        var devices = _devices.Values.ToList();

        // Any static device that never answered I-Am: fall back to direct reads by IP:port.
        if (config.StaticDevices.Count > 0)
            AddUnresolvedStaticDevices(config, devices);

        // Apply optional device whitelist.
        if (config.TargetDeviceIds.Count > 0)
            devices = devices.Where(d => config.TargetDeviceIds.Contains(d.DeviceId)).ToList();

        Console.WriteLine($"[discovery] {devices.Count} device(s) to read ({_devices.Count} answered I-Am).");

        foreach (var device in devices)
        {
            ReadObjectList(device);
            ReadMultiStateMetadata(device);
        }

        return devices;
    }

    /// <summary>
    /// Discover across subnets: ask the BBMD to distribute a Who-Is on its network. Replies
    /// return via the BBMD because we registered as a Foreign Device. I-Am carries each device's
    /// (possibly routed) address, so subsequent unicast reads reach it.
    /// </summary>
    private async Task RemoteWhoIsAsync(AppConfig config)
    {
        var (ip, port) = SplitIpPort(config.BbmdAddress);
        Console.WriteLine($"[discovery] Foreign-device Remote Who-Is via BBMD {ip}:{port}...");
        _client.RemoteWhoIs(ip, port);
        await Task.Delay(TimeSpan.FromSeconds(config.DiscoverySeconds));
    }

    /// <summary>Broadcast (or directed-to-gateway) Who-Is and wait for I-Am replies.</summary>
    private async Task BroadcastWhoIsAsync(AppConfig config)
    {
        var receiver = BuildReceiver(config.GatewayAddress);
        if (receiver != null)
            Console.WriteLine($"[discovery] Directed global-broadcast Who-Is to gateway {config.GatewayAddress} (routes to devices behind it)...");
        else
            Console.WriteLine("[discovery] Broadcasting Who-Is on local subnet...");

        _client.WhoIs(receiver: receiver);
        await Task.Delay(TimeSpan.FromSeconds(config.DiscoverySeconds));
    }

    /// <summary>
    /// Send a targeted, instance-limited Who-Is to each static device's IP. This reaches
    /// routed devices (net=0xFFFF forces the router to forward) and lets us learn the
    /// correct routed BacnetAddress from the I-Am reply. Falls back to direct reads later.
    /// </summary>
    private async Task ProbeStaticDevicesAsync(AppConfig config)
    {
        foreach (var sd in config.StaticDevices)
        {
            var receiver = BuildDirected(sd.Address);
            Console.WriteLine($"[discovery] Targeted Who-Is for device {sd.DeviceId} via {sd.Address}...");
            _client.WhoIs((int)sd.DeviceId, (int)sd.DeviceId, receiver);
        }
        await Task.Delay(TimeSpan.FromSeconds(config.DiscoverySeconds));
    }

    /// <summary>Add static devices that never answered I-Am, addressed directly by IP:port.</summary>
    private static void AddUnresolvedStaticDevices(AppConfig config, List<DiscoveredDevice> devices)
    {
        foreach (var sd in config.StaticDevices)
        {
            if (devices.Any(d => d.DeviceId == sd.DeviceId)) continue; // already learned via I-Am
            devices.Add(new DiscoveredDevice { DeviceId = sd.DeviceId, Address = BuildDirect(sd.Address) });
            Console.WriteLine($"[discovery] Device {sd.DeviceId}: no I-Am, will read directly at {sd.Address}.");
        }
    }

    /// <summary>Directed receiver (net=0xFFFF) so a router forwards the Who-Is to routed nets.</summary>
    private static BacnetAddress BuildDirected(string address)
    {
        var receiver = new BacnetAddress(BacnetAddressTypes.IP, Normalize(address));
        receiver.net = 0xFFFF;
        return receiver;
    }

    /// <summary>Plain unicast address for direct ReadProperty (no routing).</summary>
    private static BacnetAddress BuildDirect(string address)
        => new(BacnetAddressTypes.IP, Normalize(address));

    /// <summary>Ensure an "IP:port" string; append the BACnet default port if missing.</summary>
    private static string Normalize(string address)
    {
        var a = address.Trim();
        return a.Contains(':') ? a : $"{a}:47808";
    }

    /// <summary>Split "IP" or "IP:port" into parts; default to BACnet port 47808.</summary>
    private static (string ip, int port) SplitIpPort(string address)
    {
        var a = address.Trim();
        var i = a.LastIndexOf(':');
        if (i > 0 && int.TryParse(a[(i + 1)..], out var p)) return (a[..i], p);
        return (a, 47808);
    }

    /// <summary>
    /// Build a directed receiver for the gateway, or null for a local broadcast.
    /// The UDP packet goes unicast to the gateway IP, but net=0xFFFF marks it a global
    /// broadcast so the gateway/router FORWARDS the Who-Is to the routed devices behind
    /// it (e.g. the fire panel on a remote network). Works across subnets too.
    /// </summary>
    private static BacnetAddress? BuildReceiver(string gatewayAddress)
    {
        if (string.IsNullOrWhiteSpace(gatewayAddress))
            return null;

        var receiver = new BacnetAddress(BacnetAddressTypes.IP, gatewayAddress.Trim());
        receiver.net = 0xFFFF; // global broadcast DNET -> router forwards to remote networks
        return receiver;
    }

    private void OnIam(BacnetClient sender, BacnetAddress adr, uint deviceId, uint maxApdu,
        BacnetSegmentations segmentation, ushort vendorId)
    {
        _devices.TryAdd(deviceId, new DiscoveredDevice { DeviceId = deviceId, Address = adr });
        Console.WriteLine($"[discovery] I-Am from device {deviceId} @ {adr} (vendor {vendorId}).");
    }

    private void ReadObjectList(DiscoveredDevice device)
    {
        var deviceObj = new BacnetObjectId(BacnetObjectTypes.OBJECT_DEVICE, device.DeviceId);
        try
        {
            if (_client.ReadPropertyRequest(device.Address, deviceObj,
                    BacnetPropertyIds.PROP_OBJECT_LIST, out var values) && values != null)
            {
                foreach (var v in values)
                {
                    if (v.Value is BacnetObjectId objId)
                        device.Objects.Add(objId);
                }
                Console.WriteLine($"[discovery] Device {device.DeviceId}: {device.Objects.Count} objects.");
            }
            else
            {
                Console.WriteLine($"[discovery] Device {device.DeviceId}: object-list read returned nothing.");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[discovery] Device {device.DeviceId}: object-list read failed: {ex.Message}");
        }
    }

    /// <summary>
    /// For each multi-state object, read Alarm_Values / Fault_Values so present-value can
    /// later be classified. These properties are optional; missing ones are ignored.
    /// </summary>
    private void ReadMultiStateMetadata(DiscoveredDevice device)
    {
        var count = 0;
        foreach (var obj in device.Objects)
        {
            if (obj.type is not (BacnetObjectTypes.OBJECT_MULTI_STATE_INPUT
                or BacnetObjectTypes.OBJECT_MULTI_STATE_OUTPUT
                or BacnetObjectTypes.OBJECT_MULTI_STATE_VALUE))
                continue;

            var meta = new ObjectMetadata();
            ReadStateSet(device, obj, BacnetPropertyIds.PROP_ALARM_VALUES, meta.AlarmValues);
            ReadStateSet(device, obj, BacnetPropertyIds.PROP_FAULT_VALUES, meta.FaultValues);
            if (meta.HasStateTables)
            {
                device.Metadata[obj] = meta;
                count++;
            }
        }

        if (count > 0)
            Console.WriteLine($"[discovery] Device {device.DeviceId}: cached alarm/fault tables for {count} multi-state object(s).");
    }

    /// <summary>Read a state-list property (unsigned values) into the target set.</summary>
    private void ReadStateSet(DiscoveredDevice device, BacnetObjectId obj,
        BacnetPropertyIds property, HashSet<uint> target)
    {
        try
        {
            if (_client.ReadPropertyRequest(device.Address, obj, property, out var values) && values != null)
            {
                foreach (var v in values)
                {
                    try { target.Add(Convert.ToUInt32(v.Value)); }
                    catch { /* skip non-numeric entries */ }
                }
            }
        }
        catch
        {
            // Property is optional (not all multi-state objects define it) — ignore.
        }
    }
}

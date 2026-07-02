using System.IO.BACnet;
using FasBacnetTester.Models;

namespace FasBacnetTester.Services;

/// <summary>
/// Subscribes to change-of-value (COV) notifications for every monitorable object and
/// writes pushed updates as they arrive. Resubscribes before the lifetime expires.
/// Read-only apart from the (required) SubscribeCOV control request.
/// </summary>
public sealed class CovSubscriptionService
{
    private readonly BacnetClient _client;
    private readonly DecodedMessageWriter _writer;
    private uint _processId;
    private IReadOnlyList<DiscoveredDevice> _devices = Array.Empty<DiscoveredDevice>();

    public CovSubscriptionService(BacnetClient client, DecodedMessageWriter writer)
    {
        _client = client;
        _writer = writer;
    }

    public async Task RunAsync(IReadOnlyList<DiscoveredDevice> devices, AppConfig config, CancellationToken token)
    {
        _devices = devices;
        _client.OnCOVNotification += OnCovNotification;
        Console.WriteLine($"[cov] Started (lifetime {config.CovLifetimeSeconds}s).");

        try
        {
            while (!token.IsCancellationRequested)
            {
                SubscribeAll(devices, config, cancel: false);

                // Renew before expiry (half the lifetime, min 5s).
                var renew = Math.Max(5, config.CovLifetimeSeconds / 2);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(renew), token);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            SubscribeAll(devices, config, cancel: true); // best-effort unsubscribe
            _client.OnCOVNotification -= OnCovNotification;
        }
    }

    private void SubscribeAll(IReadOnlyList<DiscoveredDevice> devices, AppConfig config, bool cancel)
    {
        foreach (var device in devices)
        {
            foreach (var obj in device.Objects)
            {
                if (!BacnetObjectHelper.IsMonitorable(obj)) continue;
                try
                {
                    _client.SubscribeCOVRequest(device.Address, obj, _processId++, cancel,
                        issueConfirmedNotifications: false, lifetime: (uint)config.CovLifetimeSeconds);
                }
                catch (Exception ex)
                {
                    if (!cancel)
                        Console.WriteLine($"[cov] subscribe {device.DeviceId}/{obj} failed: {ex.Message}");
                }
            }
        }
    }

    private void OnCovNotification(BacnetClient sender, BacnetAddress adr, byte invokeId,
        uint subscriberProcessIdentifier, BacnetObjectId initiatingDeviceIdentifier,
        BacnetObjectId monitoredObjectIdentifier, uint timeRemaining, bool needConfirm,
        ICollection<BacnetPropertyValue> values, BacnetMaxSegments maxSegments)
    {
        foreach (var pv in values)
        {
            var propId = (BacnetPropertyIds)pv.property.propertyIdentifier;
            var value = BacnetObjectHelper.FormatValues(pv.value);

            // Only present-value carries an interpretable alarm state.
            string? status = null;
            if (propId == BacnetPropertyIds.PROP_PRESENT_VALUE)
            {
                var meta = FindMetadata(initiatingDeviceIdentifier.instance, monitoredObjectIdentifier);
                var st = AlarmInterpreter.Interpret(monitoredObjectIdentifier, pv.value, meta);
                status = st.ToString();
                if (st is not (FasStatus.Normal or FasStatus.Unknown))
                    Console.WriteLine($"[cov] {initiatingDeviceIdentifier.instance}/{monitoredObjectIdentifier} => {st} (pv={value})");
            }

            _writer.Write("cov", initiatingDeviceIdentifier.instance,
                monitoredObjectIdentifier.ToString(), propId.ToString(), value, status);
        }

        if (needConfirm)
            sender.SimpleAckResponse(adr, BacnetConfirmedServices.SERVICE_CONFIRMED_COV_NOTIFICATION, invokeId);
    }

    /// <summary>Look up cached alarm/fault tables for a monitored object, or null.</summary>
    private ObjectMetadata? FindMetadata(uint deviceInstance, BacnetObjectId obj)
    {
        var device = _devices.FirstOrDefault(d => d.DeviceId == deviceInstance);
        if (device != null && device.Metadata.TryGetValue(obj, out var meta))
            return meta;
        return null;
    }
}

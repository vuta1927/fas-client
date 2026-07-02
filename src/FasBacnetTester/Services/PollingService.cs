using System.IO.BACnet;
using FasBacnetTester.Models;

namespace FasBacnetTester.Services;

/// <summary>
/// Periodically reads present-value from every monitorable object of every device.
/// Read-only. Errors per object are swallowed so one bad object doesn't stop the loop.
/// </summary>
public sealed class PollingService
{
    private readonly BacnetClient _client;
    private readonly DecodedMessageWriter _writer;

    public PollingService(BacnetClient client, DecodedMessageWriter writer)
    {
        _client = client;
        _writer = writer;
    }

    public async Task RunAsync(IReadOnlyList<DiscoveredDevice> devices, AppConfig config, CancellationToken token)
    {
        Console.WriteLine($"[polling] Started (interval {config.PollIntervalSeconds}s).");
        while (!token.IsCancellationRequested)
        {
            foreach (var device in devices)
            {
                foreach (var obj in device.Objects)
                {
                    if (token.IsCancellationRequested) return;
                    if (!BacnetObjectHelper.IsMonitorable(obj)) continue;
                    PollOne(device, obj);
                }
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(config.PollIntervalSeconds), token);
            }
            catch (TaskCanceledException)
            {
                return;
            }
        }
    }

    private void PollOne(DiscoveredDevice device, BacnetObjectId obj)
    {
        try
        {
            if (!_client.ReadPropertyRequest(device.Address, obj,
                    BacnetPropertyIds.PROP_PRESENT_VALUE, out var values))
                return;

            var eventState = TryReadEventState(device, obj);
            device.Metadata.TryGetValue(obj, out var meta);
            var status = AlarmInterpreter.Interpret(obj, values, meta, eventState);

            var value = BacnetObjectHelper.FormatValues(values);
            _writer.Write("polling", device.DeviceId, obj.ToString(), "present-value", value, status.ToString());

            // Surface anything that is not plainly normal so it stands out in the console.
            if (status is not (FasStatus.Normal or FasStatus.Unknown))
                Console.WriteLine($"[polling] {device.DeviceId}/{obj} => {status} (pv={value})");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[polling] {device.DeviceId}/{obj}: {ex.Message}");
        }
    }

    /// <summary>Read Event_State (enumerated) as an unsigned code, or null if unavailable.</summary>
    private uint? TryReadEventState(DiscoveredDevice device, BacnetObjectId obj)
    {
        try
        {
            if (_client.ReadPropertyRequest(device.Address, obj,
                    BacnetPropertyIds.PROP_EVENT_STATE, out var values) &&
                values != null && values.Count > 0)
            {
                return Convert.ToUInt32(values[0].Value);
            }
        }
        catch
        {
            // Event_State is standard on these objects but tolerate devices that reject it.
        }
        return null;
    }
}

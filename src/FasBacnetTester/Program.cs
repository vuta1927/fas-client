using FasBacnetTester.Models;
using FasBacnetTester.Services;

// FAS-EIH BACnet/IP connectivity tester.
// Discovers fire-alarm BACnet devices, then captures data via polling and/or COV.
// READ-ONLY: never writes to any device.

var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
var config = AppConfig.Load(configPath);

var outputDir = Path.IsPathRooted(config.OutputDirectory)
    ? config.OutputDirectory
    : Path.Combine(Directory.GetCurrentDirectory(), config.OutputDirectory);

Console.WriteLine("=== FAS-EIH BACnet Tester ===");
Console.WriteLine($"Output: {outputDir}");
Console.WriteLine($"Polling: {config.EnablePolling} | COV: {config.EnableCov}");

using var rawLogger = new RawMessageLogger(outputDir);
using var decodedWriter = new DecodedMessageWriter(outputDir);
using var connection = new BacnetConnectionService(rawLogger);

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // let us shut down gracefully
    Console.WriteLine("\n[main] Ctrl+C received, stopping...");
    cts.Cancel();
};

try
{
    connection.Start(config);

    var discovery = new DeviceDiscoveryService(connection.Client);
    var devices = await discovery.DiscoverAsync(config);

    if (devices.Count == 0)
    {
        Console.WriteLine("[main] No devices found. Check network / firewall (UDP 47808) and NIC binding.");
        return;
    }

    var tasks = new List<Task>();
    if (config.EnablePolling)
        tasks.Add(new PollingService(connection.Client, decodedWriter).RunAsync(devices, config, cts.Token));
    if (config.EnableCov)
        tasks.Add(new CovSubscriptionService(connection.Client, decodedWriter).RunAsync(devices, config, cts.Token));

    if (tasks.Count == 0)
    {
        Console.WriteLine("[main] Both polling and COV disabled. Nothing to do.");
        return;
    }

    Console.WriteLine("[main] Capturing. Press Ctrl+C to stop.");
    await Task.WhenAll(tasks);
}
catch (Exception ex)
{
    Console.WriteLine($"[main] Fatal: {ex.Message}");
}
finally
{
    Console.WriteLine("[main] Stopped. Capture files are in: " + outputDir);
}

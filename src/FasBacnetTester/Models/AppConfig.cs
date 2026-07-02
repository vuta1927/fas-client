using System.Text.Json;

namespace FasBacnetTester.Models;

/// <summary>
/// Runtime configuration loaded from appsettings.json.
/// All values have safe defaults so the app can run without a config file.
/// </summary>
public sealed class AppConfig
{
    /// <summary>Local UDP port to bind. BACnet default is 47808 (0xBAC0).</summary>
    public int LocalPort { get; set; } = 47808;

    /// <summary>
    /// Bind the socket exclusively so send AND receive share LocalPort (source port = LocalPort).
    /// Recommended true for a client so replies return to the port we listen on. Set false only
    /// to co-exist with another BACnet app on the same host/port.
    /// </summary>
    public bool UseExclusivePort { get; set; } = true;

    /// <summary>Optional local NIC IP to bind (e.g. "172.20.35.11"). Empty = auto/all interfaces.</summary>
    public string LocalEndpointIp { get; set; } = string.Empty;

    /// <summary>
    /// BBMD address ("IP" or "IP:port") to register with as a Foreign Device (FDR). Enables
    /// BACnet across subnets: the BBMD relays broadcasts/replies to us. Empty = disabled.
    /// </summary>
    public string BbmdAddress { get; set; } = string.Empty;

    /// <summary>Foreign-Device registration lease (seconds). Auto-renewed at half this interval.</summary>
    public int ForeignDeviceTtlSeconds { get; set; } = 60;

    /// <summary>
    /// IP (or IP:port) of the BACnet card/gateway for a directed (unicast) Who-Is.
    /// Use when the card is on another subnet or broadcast is blocked.
    /// Empty = broadcast Who-Is on the local subnet. Example: "192.168.1.50" or "192.168.1.50:47808".
    /// </summary>
    public string GatewayAddress { get; set; } = string.Empty;

    /// <summary>How long to wait for I-Am replies after broadcasting Who-Is.</summary>
    public int DiscoverySeconds { get; set; } = 5;

    /// <summary>Enable periodic ReadProperty(present-value) polling loop.</summary>
    public bool EnablePolling { get; set; } = true;

    /// <summary>Enable SubscribeCOV change-of-value push notifications.</summary>
    public bool EnableCov { get; set; } = true;

    /// <summary>Seconds between polling passes.</summary>
    public int PollIntervalSeconds { get; set; } = 10;

    /// <summary>COV subscription lifetime in seconds (device auto-renews via resubscribe).</summary>
    public int CovLifetimeSeconds { get; set; } = 300;

    /// <summary>Directory (relative or absolute) where capture files are written.</summary>
    public string OutputDirectory { get; set; } = "captures";

    /// <summary>Optional whitelist of device instance IDs. Empty = capture all discovered.</summary>
    public List<uint> TargetDeviceIds { get; set; } = new();

    /// <summary>
    /// Statically-declared devices to read directly, bypassing broadcast Who-Is.
    /// Use when discovery returns nothing but the topology is known (e.g. YABE export).
    /// Non-empty = skip broadcast; probe/read only these. Empty = normal Who-Is discovery.
    /// </summary>
    public List<StaticDevice> StaticDevices { get; set; } = new();

    /// <summary>Load config from a JSON file, falling back to defaults if missing/invalid.</summary>
    public static AppConfig Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                Console.WriteLine($"[config] {path} not found, using defaults.");
                return new AppConfig();
            }

            var json = File.ReadAllText(path);
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            return JsonSerializer.Deserialize<AppConfig>(json, options) ?? new AppConfig();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[config] Failed to parse {path}: {ex.Message}. Using defaults.");
            return new AppConfig();
        }
    }
}

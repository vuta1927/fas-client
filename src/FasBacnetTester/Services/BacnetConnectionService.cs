using System.IO.BACnet;
using FasBacnetTester.Models;

namespace FasBacnetTester.Services;

/// <summary>
/// Owns the BACnet/IP UDP transport and client. Tees every received datagram to the
/// RawMessageLogger via the transport's MessageRecieved event (pre-decode bytes).
/// </summary>
public sealed class BacnetConnectionService : IDisposable
{
    private readonly RawMessageLogger _rawLogger;
    private BacnetIpUdpProtocolTransport? _transport;
    private Timer? _fdrRenewTimer;

    public BacnetClient Client { get; private set; } = null!;

    public BacnetConnectionService(RawMessageLogger rawLogger)
    {
        _rawLogger = rawLogger;
    }

    /// <summary>Bind the UDP socket and start listening. Must be called before discovery.</summary>
    public void Start(AppConfig config)
    {
        _transport = new BacnetIpUdpProtocolTransport(
            config.LocalPort, config.UseExclusivePort, dontFragment: false,
            maxPayload: 1472, localEndpointIp: config.LocalEndpointIp ?? string.Empty);

        // Raw capture hook: fires for every inbound frame before the stack decodes it.
        _transport.MessageRecieved += OnRawMessage;

        Client = new BacnetClient(_transport);
        Client.Start();
        Console.WriteLine($"[bacnet] Listening on UDP {config.LocalPort} (exclusive={config.UseExclusivePort}).");

        if (!string.IsNullOrWhiteSpace(config.BbmdAddress))
            StartForeignDeviceRegistration(config);
    }

    /// <summary>
    /// Register as a Foreign Device with a BBMD so cross-subnet BACnet works, then keep the
    /// lease alive by re-registering at half the TTL (the BBMD drops us when the lease expires).
    /// </summary>
    private void StartForeignDeviceRegistration(AppConfig config)
    {
        var (ip, port) = ParseIpPort(config.BbmdAddress);
        var ttl = (short)Math.Max(10, config.ForeignDeviceTtlSeconds);

        void Register()
        {
            try { Client.RegisterAsForeignDevice(ip, ttl, port); }
            catch (Exception ex) { Console.WriteLine($"[bacnet] FDR to {ip}:{port} failed: {ex.Message}"); }
        }

        Register();
        Console.WriteLine($"[bacnet] Registered as Foreign Device with BBMD {ip}:{port} (ttl {ttl}s).");

        var renewMs = Math.Max(5, config.ForeignDeviceTtlSeconds / 2) * 1000;
        _fdrRenewTimer = new Timer(_ => Register(), null, renewMs, renewMs);
    }

    /// <summary>Split "IP" or "IP:port" into parts; default to BACnet port 47808.</summary>
    private static (string ip, int port) ParseIpPort(string address)
    {
        var a = address.Trim();
        var i = a.LastIndexOf(':');
        if (i > 0 && int.TryParse(a[(i + 1)..], out var p)) return (a[..i], p);
        return (a, 47808);
    }

    private void OnRawMessage(IBacnetTransport sender, byte[] buffer, int offset, int msgLength, BacnetAddress remoteAddress)
    {
        try
        {
            _rawLogger.Log(buffer, offset, msgLength, remoteAddress);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[bacnet] raw log error: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _fdrRenewTimer?.Dispose();

        if (_transport != null)
            _transport.MessageRecieved -= OnRawMessage;

        Client?.Dispose();
        _transport?.Dispose();
    }
}

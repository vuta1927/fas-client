using System.IO.BACnet;
using System.Text;

namespace FasBacnetTester.Services;

/// <summary>
/// Writes raw (pre-decode) BACnet datagram bytes as hex dumps to a daily log file.
/// Fed directly from the UDP transport's MessageRecieved event so we capture the
/// wire bytes before the stack decodes them.
/// </summary>
public sealed class RawMessageLogger : IDisposable
{
    private readonly string _outputDir;
    private readonly object _lock = new();
    private StreamWriter? _writer;
    private string _currentDate = string.Empty;

    public RawMessageLogger(string outputDir)
    {
        _outputDir = outputDir;
        Directory.CreateDirectory(_outputDir);
    }

    /// <summary>Append one raw frame as a timestamped hex line.</summary>
    public void Log(byte[] buffer, int offset, int length, BacnetAddress remote)
    {
        var timestamp = DateTime.Now;
        var hex = ToHex(buffer, offset, length);
        var line = $"{timestamp:yyyy-MM-dd HH:mm:ss.fff}  {remote}  len={length}  {hex}";

        lock (_lock)
        {
            EnsureWriter(timestamp);
            _writer!.WriteLine(line);
            _writer.Flush();
        }
    }

    private void EnsureWriter(DateTime timestamp)
    {
        var date = timestamp.ToString("yyyyMMdd");
        if (_writer != null && date == _currentDate)
            return;

        _writer?.Dispose();
        _currentDate = date;
        var path = Path.Combine(_outputDir, $"raw-{date}.log");
        _writer = new StreamWriter(path, append: true, Encoding.UTF8);
    }

    private static string ToHex(byte[] buffer, int offset, int length)
    {
        var sb = new StringBuilder(length * 3);
        for (var i = 0; i < length; i++)
        {
            sb.Append(buffer[offset + i].ToString("X2"));
            if (i < length - 1) sb.Append(' ');
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}

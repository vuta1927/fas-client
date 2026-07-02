using System.Text;
using System.Text.Json;

namespace FasBacnetTester.Services;

/// <summary>
/// Writes decoded BACnet values as one JSON object per line (JSON Lines) to a daily file.
/// Used by both polling and COV so all decoded samples land in one place.
/// </summary>
public sealed class DecodedMessageWriter : IDisposable
{
    private readonly string _outputDir;
    private readonly object _lock = new();
    private readonly JsonSerializerOptions _json = new() { WriteIndented = false };
    private StreamWriter? _writer;
    private string _currentDate = string.Empty;

    public DecodedMessageWriter(string outputDir)
    {
        _outputDir = outputDir;
        Directory.CreateDirectory(_outputDir);
    }

    /// <summary>
    /// Append a decoded sample.
    /// </summary>
    /// <param name="source">"polling" or "cov".</param>
    /// <param name="status">Interpreted fire-alarm status (e.g. Normal/Alarm/Fault); null if N/A.</param>
    public void Write(string source, uint deviceId, string objectId, string property, string value,
        string? status = null)
    {
        var record = new
        {
            timestamp = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"),
            source,
            deviceId,
            objectId,
            property,
            value,
            status
        };
        var line = JsonSerializer.Serialize(record, _json);

        lock (_lock)
        {
            EnsureWriter(DateTime.Now);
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
        var path = Path.Combine(_outputDir, $"decoded-{date}.jsonl");
        _writer = new StreamWriter(path, append: true, Encoding.UTF8);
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

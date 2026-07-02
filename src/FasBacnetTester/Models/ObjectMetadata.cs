namespace FasBacnetTester.Models;

/// <summary>
/// Per-object interpretation metadata read once at discovery.
///
/// Multi-state objects do NOT have a fixed "alarm = state N" rule: the panel
/// declares which present-value states are alarm vs fault via the Alarm_Values /
/// Fault_Values properties. Observed on Panel_N-001 (YABE): MSV "MASTER ALARM 2"
/// has Alarm_Values={3}, Fault_Values={2,4}, so Present_Value=1 => normal.
/// We cache those sets here to interpret each poll/COV sample correctly.
/// </summary>
public sealed class ObjectMetadata
{
    /// <summary>Present-value states that mean an alarm condition (multi-state).</summary>
    public HashSet<uint> AlarmValues { get; } = new();

    /// <summary>Present-value states that mean a fault condition (multi-state).</summary>
    public HashSet<uint> FaultValues { get; } = new();

    /// <summary>True once at least one state table was read from the device.</summary>
    public bool HasStateTables => AlarmValues.Count > 0 || FaultValues.Count > 0;
}

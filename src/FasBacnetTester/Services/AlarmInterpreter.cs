using System.IO.BACnet;
using FasBacnetTester.Models;

namespace FasBacnetTester.Services;

/// <summary>Fire-alarm status derived from an object's Present_Value / Event_State.</summary>
public enum FasStatus { Normal, PreAlarm, Alarm, Fault, Supervisory, Active, Unknown }

/// <summary>
/// Interprets a monitorable object's Present_Value (with optional Event_State) into a
/// <see cref="FasStatus"/>. Handles the three object families Panel_N-001 exposes:
///   - Life Safety Point/Zone : Present_Value = BACnetLifeSafetyState enum (ASHRAE 135 codes)
///   - Multi-State *          : Present_Value compared to cached Alarm_Values / Fault_Values
///   - Binary *               : Present_Value = BinaryPV (1 = active)
/// </summary>
public static class AlarmInterpreter
{
    // BACnetLifeSafetyState codes (ASHRAE 135). quiet(0) + active(7) handled separately.
    private static readonly HashSet<uint> LsAlarm = new() { 2, 5, 9, 12, 15, 20, 21 }; // alarm/*-alarm
    private static readonly HashSet<uint> LsPreAlarm = new() { 1, 4 };                 // pre-alarm variants
    private static readonly HashSet<uint> LsFault = new() { 3 };                        // fault
    private static readonly HashSet<uint> LsSupervisory = new() { 22, 23 };             // supervisory

    /// <summary>
    /// Decide the fire-alarm status. Present_Value drives the fine-grained result; a
    /// non-normal Event_State acts as a safety net catching anything Present_Value missed.
    /// </summary>
    public static FasStatus Interpret(
        BacnetObjectId obj,
        IEnumerable<BacnetValue>? presentValue,
        ObjectMetadata? meta,
        uint? eventState = null)
    {
        var byPv = InterpretPresentValue(obj, presentValue, meta);

        // Event_State is the panel's own flag (0=normal,1=fault,2=offnormal,5=life-safety-alarm).
        // Only override when Present_Value was inconclusive, so we never downgrade a real alarm.
        if (eventState is uint es && es != 0 &&
            (byPv is FasStatus.Normal or FasStatus.Unknown))
        {
            return es == 1 ? FasStatus.Fault : FasStatus.Alarm;
        }

        return byPv;
    }

    private static FasStatus InterpretPresentValue(
        BacnetObjectId obj, IEnumerable<BacnetValue>? presentValue, ObjectMetadata? meta)
    {
        if (!TryGetState(presentValue, out var pv))
            return FasStatus.Unknown;

        switch (obj.type)
        {
            case BacnetObjectTypes.OBJECT_LIFE_SAFETY_POINT:
            case BacnetObjectTypes.OBJECT_LIFE_SAFETY_ZONE:
                if (LsAlarm.Contains(pv)) return FasStatus.Alarm;
                if (LsFault.Contains(pv)) return FasStatus.Fault;
                if (LsPreAlarm.Contains(pv)) return FasStatus.PreAlarm;
                if (LsSupervisory.Contains(pv)) return FasStatus.Supervisory;
                if (pv == 7) return FasStatus.Active;   // active but not an alarm state
                return FasStatus.Normal;                // quiet(0) and other benign states

            case BacnetObjectTypes.OBJECT_MULTI_STATE_INPUT:
            case BacnetObjectTypes.OBJECT_MULTI_STATE_OUTPUT:
            case BacnetObjectTypes.OBJECT_MULTI_STATE_VALUE:
                if (meta != null && meta.HasStateTables)
                {
                    if (meta.AlarmValues.Contains(pv)) return FasStatus.Alarm;
                    if (meta.FaultValues.Contains(pv)) return FasStatus.Fault;
                    return FasStatus.Normal; // state known-good (not in either table)
                }
                return FasStatus.Unknown;   // no Alarm_Values read -> can't decide from PV alone

            case BacnetObjectTypes.OBJECT_BINARY_INPUT:
            case BacnetObjectTypes.OBJECT_BINARY_OUTPUT:
            case BacnetObjectTypes.OBJECT_BINARY_VALUE:
                return pv == 1 ? FasStatus.Alarm : FasStatus.Normal; // assumes normal polarity

            default:
                return FasStatus.Unknown;
        }
    }

    /// <summary>Extract the first present-value as an unsigned state code.</summary>
    private static bool TryGetState(IEnumerable<BacnetValue>? values, out uint state)
    {
        state = 0;
        var first = values?.FirstOrDefault().Value;
        if (first == null) return false;
        try { state = Convert.ToUInt32(first); return true; }
        catch { return false; }
    }
}

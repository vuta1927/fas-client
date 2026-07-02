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
    // LifeSafetyState codes emitted by the HON-CGW-MBB gateway (per its BACnet PICS,
    // "Life Safety Point/Zone" table). The gateway uses ONLY these six values:
    //   0 IssQuiet=Normal  1 IssPreAlarm  2 IssAlarm  3 IssFault  7 IssActive  22 IssSupervisory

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
                // Direct LifeSafetyState -> status map, exactly per the gateway PICS.
                return pv switch
                {
                    2 => FasStatus.Alarm,        // IssAlarm (fire/security/process/medical/panic)
                    1 => FasStatus.PreAlarm,     // IssPreAlarm
                    3 => FasStatus.Fault,        // IssFault (trouble / disabled)
                    22 => FasStatus.Supervisory, // IssSupervisory
                    7 => FasStatus.Active,       // IssActive (non-fire activation) — not an alarm
                    _ => FasStatus.Normal        // 0 IssQuiet + any unexpected code
                };

            case BacnetObjectTypes.OBJECT_MULTI_STATE_INPUT:
            case BacnetObjectTypes.OBJECT_MULTI_STATE_OUTPUT:
            case BacnetObjectTypes.OBJECT_MULTI_STATE_VALUE:
                // Prefer the object's own Alarm_Values/Fault_Values (authoritative, and the
                // ONLY correct source for special MSVs like MASTER ALARM whose encoding differs
                // from the generic table, e.g. Alarm_Values={3}, Fault_Values={2,4}).
                if (meta != null && meta.HasStateTables)
                {
                    if (meta.AlarmValues.Contains(pv)) return FasStatus.Alarm;
                    if (meta.FaultValues.Contains(pv)) return FasStatus.Fault;
                    return FasStatus.Normal; // known-good (not in either table)
                }
                // No tables read -> fall back to the gateway's generic multi-state PV semantics
                // (PICS "Multi-State" table): 1=Normal, 2=Alarm, 3=Fault(trouble), 4=Disabled.
                return pv switch
                {
                    2 => FasStatus.Alarm,
                    3 => FasStatus.Fault,
                    4 => FasStatus.Fault, // device/zone disabled (out-of-service) — treat as trouble
                    _ => FasStatus.Normal // 1 = Normal
                };

            case BacnetObjectTypes.OBJECT_BINARY_OUTPUT:
            case BacnetObjectTypes.OBJECT_BINARY_VALUE:
                // Per PICS: active = "Non-Fire Activation" / "Activation" — an output/relay firing,
                // NOT a fire alarm. Report Active so it doesn't masquerade as a detector alarm.
                return pv == 1 ? FasStatus.Active : FasStatus.Normal;

            case BacnetObjectTypes.OBJECT_BINARY_INPUT:
                // Not emitted by this gateway; defensive generic mapping (1 = active/alarm).
                return pv == 1 ? FasStatus.Alarm : FasStatus.Normal;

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

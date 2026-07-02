using System.IO.BACnet;

namespace FasBacnetTester.Services;

/// <summary>
/// Shared helpers for filtering monitorable objects and formatting BACnet values.
/// </summary>
public static class BacnetObjectHelper
{
    // Object types that expose a present-value worth polling / subscribing for COV.
    private static readonly HashSet<BacnetObjectTypes> Monitorable = new()
    {
        BacnetObjectTypes.OBJECT_ANALOG_INPUT,
        BacnetObjectTypes.OBJECT_ANALOG_OUTPUT,
        BacnetObjectTypes.OBJECT_ANALOG_VALUE,
        BacnetObjectTypes.OBJECT_BINARY_INPUT,
        BacnetObjectTypes.OBJECT_BINARY_OUTPUT,
        BacnetObjectTypes.OBJECT_BINARY_VALUE,
        BacnetObjectTypes.OBJECT_MULTI_STATE_INPUT,
        BacnetObjectTypes.OBJECT_MULTI_STATE_OUTPUT,
        BacnetObjectTypes.OBJECT_MULTI_STATE_VALUE,
        BacnetObjectTypes.OBJECT_LIFE_SAFETY_POINT,
        BacnetObjectTypes.OBJECT_LIFE_SAFETY_ZONE
    };

    public static bool IsMonitorable(BacnetObjectId obj) => Monitorable.Contains(obj.type);

    /// <summary>Render a list of BACnet values into a single readable string.</summary>
    public static string FormatValues(IEnumerable<BacnetValue>? values)
    {
        if (values == null) return string.Empty;
        return string.Join(", ", values.Select(v => v.Value?.ToString() ?? "null"));
    }
}

using System.Runtime.InteropServices;

namespace BudsSwitch;

/// <summary>Reads the battery percentage Windows caches on Bluetooth device and profile nodes.</summary>
internal static unsafe class BluetoothBattery
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }
    private static readonly PropertyKey BatteryKey = new() { Format = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Id = 2 };
    private const uint PRESENT_ENUMERATOR = 0x101, BYTE_PROPERTY = 3;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, char* buffer, uint size, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string deviceId, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, byte* value, ref uint size, uint flags);

    public static int? Read(ulong address)
    {
        if (address == 0) return null;
        string wanted = address.ToString("X12");
        int? battery = null;
        foreach (string enumerator in (string[])["BTHENUM", "BTHLE"])
        {
            if (CM_Get_Device_ID_List_SizeW(out uint length, enumerator, PRESENT_ENUMERATOR) != 0 || length is 0 or > 1_000_000) continue;
            char[] ids = new char[length];
            fixed (char* buffer = ids)
                if (CM_Get_Device_ID_ListW(enumerator, buffer, length, PRESENT_ENUMERATOR) != 0) continue;
            foreach (string id in new string(ids).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!ContainsAddress(id, wanted) || CM_Locate_DevNodeW(out uint node, id, 0) != 0) continue;
                PropertyKey key = BatteryKey;
                byte value = 0;
                uint size = 1;
                if (CM_Get_DevNode_PropertyW(node, ref key, out uint type, &value, ref size, 0) != 0 || type != BYTE_PROPERTY || size != 1 || value > 100) continue;
                if (battery is int existing && existing != value) return null;
                battery = value;
            }
        }
        return battery;
    }

    internal static bool ContainsAddress(string id, string address)
    {
        int at = id.IndexOf(address, StringComparison.OrdinalIgnoreCase);
        return at >= 0 && (at == 0 || !Uri.IsHexDigit(id[at - 1]))
            && (at + address.Length == id.Length || !Uri.IsHexDigit(id[at + address.Length]));
    }
}

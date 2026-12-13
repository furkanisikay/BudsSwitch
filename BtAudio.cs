using System.Runtime.InteropServices;
using static BudsSwitch.Native;

namespace BudsSwitch;

/// <summary>
/// Asks Windows' Bluetooth audio drivers to connect a paired device, as Connect in Windows Settings does.
/// Source: Microsoft Learn, "KSPROPERTY_ONESHOT_RECONNECT" and "Using the IKsControl Interface to Access Audio Properties".
/// </summary>
internal static unsafe class BtAudio
{
    private const uint CLSCTX_ALL = 23, COINIT_MULTITHREADED = 0, DEVICE_STATEMASK_ALL = 15, STGM_READ = 0;
    private const uint KSPROPERTY_ONESHOT_RECONNECT = 0, KSPROPERTY_TYPE_GET = 1, PKEY_FRIENDLY_NAME_ID = 14;
    private const int DATA_FLOW_ALL = 2, VT_LPWSTR = 31;
    // A method's place in its interface, after IUnknown's three (mmdeviceapi.h, propsys.h, devicetopology.h, ks.h).
    private const int RELEASE = 2, ENUM_ENDPOINTS = 3, GET_DEVICE = 5, GET_COUNT = 3, ITEM = 4, ACTIVATE = 3, OPEN_PROPERTY_STORE = 4,
        GET_VALUE = 5, GET_CONNECTOR = 4, GET_DEVICE_ID_CONNECTED_TO = 10, KS_PROPERTY = 3;

    private static readonly Guid CLSID_DEVICE_ENUMERATOR = new("BCDE0395-E52F-467C-8E3D-C4579291692E"),
        IID_DEVICE_ENUMERATOR = new("A95664D2-9614-4F35-A746-DE8DB63617E6"), IID_DEVICE_TOPOLOGY = new("2A07407E-6497-4A18-9787-32F79BD0D98F"),
        IID_KS_CONTROL = new("28F54685-06FD-11D2-B27A-00A0C9223196"), KSPROPSETID_BT_AUDIO = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"),
        PKEY_FRIENDLY_NAME_FORMAT = new("A45C254E-DF1C-4EFD-8020-67D146A850E0");

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Type, Reserved1, Reserved2, Reserved3; public nint Value, More; }
    [StructLayout(LayoutKind.Sequential)] private struct KsProperty { public Guid Set; public uint Id, Flags; }

    /// <summary>Sends the connect request to every audio driver of the device with this name.</summary>
    /// <param name="deviceName">The Bluetooth device's name; Windows puts it in the names of the device's audio endpoints.</param>
    /// <returns>How many drivers took the request. Taking it is not connecting: the link comes up later, or not at all.</returns>
    public static int RequestConnect(string deviceName)
    {
        // An error here means the thread already has COM in its other mode, which serves as well.
        bool initialized = CoInitializeEx(0, COINIT_MULTITHREADED) >= 0;
        nint enumerator = 0, endpoints = 0;
        var asked = new HashSet<string>();
        try
        {
            Guid enumeratorClass = CLSID_DEVICE_ENUMERATOR, enumeratorId = IID_DEVICE_ENUMERATOR, topologyId = IID_DEVICE_TOPOLOGY, controlId = IID_KS_CONTROL;
            uint count = 0;
            if (CoCreateInstance(&enumeratorClass, 0, CLSCTX_ALL, &enumeratorId, &enumerator) < 0
                // Every state: the endpoints of a device that is not connected are "unplugged".
                || Call(enumerator, ENUM_ENDPOINTS, DATA_FLOW_ALL, (nint)DEVICE_STATEMASK_ALL, (nint)(&endpoints)) < 0
                || Call(endpoints, GET_COUNT, (nint)(&count)) < 0) return 0;

            int taken = 0;
            for (uint i = 0; i < count; i++)
            {
                nint endpoint = 0, topology = 0, connector = 0, id = 0, adapter = 0, control = 0;
                try
                {
                    if (Call(endpoints, ITEM, (nint)i, (nint)(&endpoint)) < 0
                        || !MatchesEndpoint(Name(endpoint), deviceName)
                        || Call(endpoint, ACTIVATE, (nint)(&topologyId), (nint)CLSCTX_ALL, 0, (nint)(&topology)) < 0
                        || Call(topology, GET_CONNECTOR, 0, (nint)(&connector)) < 0
                        || Call(connector, GET_DEVICE_ID_CONNECTED_TO, (nint)(&id)) < 0
                        // The call audio and the microphone are two endpoints of one driver.
                        || !asked.Add(Marshal.PtrToStringUni(id) ?? "")
                        || Call(enumerator, GET_DEVICE, id, (nint)(&adapter)) < 0
                        || Call(adapter, ACTIVATE, (nint)(&controlId), (nint)CLSCTX_ALL, 0, (nint)(&control)) < 0) continue;

                    var property = new KsProperty { Set = KSPROPSETID_BT_AUDIO, Id = KSPROPERTY_ONESHOT_RECONNECT, Flags = KSPROPERTY_TYPE_GET };
                    uint returned = 0;
                    if (Call(control, KS_PROPERTY, (nint)(&property), sizeof(KsProperty), 0, 0, (nint)(&returned)) >= 0) taken++;
                }
                finally
                {
                    CoTaskMemFree(id);
                    Release(control, adapter, connector, topology, endpoint);
                }
            }
            return taken;
        }
        finally
        {
            Release(endpoints, enumerator);
            if (initialized) CoUninitialize();
        }
    }

    internal static bool MatchesEndpoint(string endpoint, string deviceName) =>
        !string.IsNullOrWhiteSpace(deviceName) && (endpoint.Equals(deviceName, StringComparison.OrdinalIgnoreCase)
            || endpoint.EndsWith($"({deviceName})", StringComparison.OrdinalIgnoreCase));

    private static string Name(nint endpoint)
    {
        nint store = 0;
        if (Call(endpoint, OPEN_PROPERTY_STORE, (nint)STGM_READ, (nint)(&store)) < 0) return "";
        var key = new PropertyKey { Format = PKEY_FRIENDLY_NAME_FORMAT, Id = PKEY_FRIENDLY_NAME_ID };
        PropVariant value = default;
        string name = Call(store, GET_VALUE, (nint)(&key), (nint)(&value)) >= 0 && value.Type == VT_LPWSTR ? Marshal.PtrToStringUni(value.Value) ?? "" : "";
        PropVariantClear(&value);
        Release(store);
        return name;
    }

    private static void Release(params ReadOnlySpan<nint> instances)
    {
        foreach (nint instance in instances)
            if (instance != 0) Call(instance, RELEASE);
    }

    // ponytail: one call shape for every COM method used here. It holds on x64 and ARM64, where the caller cleans up
    // and a method ignores arguments it does not take; a 32-bit build needs a function pointer type per method.
    private static int Call(nint instance, int slot, nint a = 0, nint b = 0, nint c = 0, nint d = 0, nint e = 0) =>
        ((delegate* unmanaged<nint, nint, nint, nint, nint, nint, int>)(*(nint**)instance)[slot])(instance, a, b, c, d, e);
}

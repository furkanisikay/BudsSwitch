namespace BudsSwitch;

/// <summary>
/// macOS: nothing yet. The program starts, draws and shows its windows there, and behaves as on a
/// computer without Bluetooth.
/// </summary>
// ponytail: IOBluetooth is where this goes (paired devices, connect notifications, an RFCOMM channel by
// service UUID), in an app bundle whose Info.plist names why it uses Bluetooth. Not started: there is no
// Mac to run it on, and a build machine has no earbuds.
internal sealed class MacBluetooth : IBluetooth
{
    private const int ENODEV = 19;

    public void Start(Action<ulong, bool> linkChanged, Action<bool> radioChanged) { }

    public ulong? RadioAddress => null;

    public (ulong Address, string Name, bool Connected)[] PairedDevices() => [];

    public IBluetoothChannel? Open(ulong address, Guid service, out int error)
    {
        error = ENODEV;
        return null;
    }

    public bool Connect(string deviceName) => false;
}

using System.Runtime.InteropServices;

namespace OptiLorz.Infrastructure;

public static partial class ShellNotifier
{
    /// <summary>Prévient Windows que des réglages d'apparence ont changé, pour un effet immédiat lorsque c'est possible.</summary>
    public static void SettingsChanged()
    {
        const nint broadcast = 0xFFFF;
        const uint settingChange = 0x001A;
        SendNotifyMessage(broadcast, settingChange, 0, "ImmersiveColorSet");
    }

    [LibraryImport("user32.dll", EntryPoint = "SendNotifyMessageW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SendNotifyMessage(nint window, uint message, nuint wParam, string lParam);
}

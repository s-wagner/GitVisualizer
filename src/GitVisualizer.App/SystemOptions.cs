using System.Runtime.InteropServices;

namespace GitVisualizer.App;

/// <summary>Settings of the operating system that Avalonia does not provide.</summary>
internal static partial class SystemOptions
{
    private const uint GetClientAreaAnimation = 0x1042;

    /// <summary>True if the user has switched off animations. This is only known on Windows, elsewhere the result is false.</summary>
    public static bool PrefersReducedMotion()
    {
        if (!OperatingSystem.IsWindows()) return false;
        var isEnabled = 1;
        return SystemParametersInfo(GetClientAreaAnimation, 0, ref isEnabled, 0) && isEnabled == 0;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, ref int value, uint flags);
}

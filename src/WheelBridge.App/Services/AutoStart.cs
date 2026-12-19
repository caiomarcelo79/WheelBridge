using Microsoft.Win32;

namespace WheelBridge.App.Services;

/// <summary>Registers the app under HKCU\...\Run so it starts with Windows.</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WheelBridge";
    private const string LegacyValueName = "KalganBridge";

    public static void Apply(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null)
            return;

        key.DeleteValue(LegacyValueName, throwOnMissingValue: false);

        if (enabled && Environment.ProcessPath is string exe)
            key.SetValue(ValueName, $"\"{exe}\" --autostart");
        else if (key.GetValue(ValueName) is not null)
            key.DeleteValue(ValueName);
    }
}

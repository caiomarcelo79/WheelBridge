using Microsoft.Win32;

namespace KalganBridge.App.Services;

/// <summary>Registers the app under HKCU\...\Run so it starts with Windows.</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "KalganBridge";

    public static void Apply(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key is null)
            return;

        if (enabled && Environment.ProcessPath is string exe)
            key.SetValue(ValueName, $"\"{exe}\" --autostart");
        else if (key.GetValue(ValueName) is not null)
            key.DeleteValue(ValueName);
    }
}

namespace WheelBridge.Infrastructure.SystemTools;

/// <summary>
/// Resolves filesystem paths reliably both during development and when published as a single-file .exe.
/// </summary>
public static class AppPaths
{
    public static string ExecutablePath =>
        Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "WheelBridge.exe");

    public static string ExecutableDirectory =>
        Path.GetDirectoryName(ExecutablePath) ?? AppContext.BaseDirectory;

    public static string BundledDriversDirectory =>
        Path.Combine(ExecutableDirectory, "drivers");

    public static string DriversCacheDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WheelBridge",
            "Drivers");
}

using System.Diagnostics;
using System.Text.RegularExpressions;

namespace KalganBridge.Infrastructure.SystemTools;

/// <summary>Locates and invokes usbip-win2's usbip.exe to attach/detach our local virtual Logitech wheel.</summary>
public static class UsbIpCliHelper
{
    public const string DownloadUrl = "https://github.com/vadimgrn/usbip-win2/releases/latest";

    public static string? FindUsbIpExe()
    {
        string[] candidates =
        {
            Path.Combine(AppPaths.ExecutableDirectory, "usbip.exe"),
            Path.Combine(AppContext.BaseDirectory, "usbip.exe"),
            @"C:\Program Files\USBip\usbip.exe",
            @"C:\Program Files\usbip-win2\usbip.exe",
            @"C:\Program Files (x86)\USBip\usbip.exe",
            @"C:\Program Files (x86)\usbip-win2\usbip.exe",
        };
        foreach (string p in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(p))
                return p;
        }

        // Check PATH
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Path.Combine(dir.Trim(), "usbip.exe");
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        return null;
    }

    public static bool IsInstalled() => FindUsbIpExe() is not null;

    public static bool IsDeviceAttached()
    {
        if (!IsInstalled())
            return false;
        var list = Run("port");
        return list.Ok && Regex.IsMatch(list.Output, @"Port\s+\d+", RegexOptions.IgnoreCase);
    }

    public static (bool Ok, string Output) AttachLocal(string busId = "1-1")
    {
        bool hadAttached = false;
        try
        {
            var prev = Run("port");
            if (prev.Ok && Regex.IsMatch(prev.Output, @"Port\s+\d+", RegexOptions.IgnoreCase))
            {
                hadAttached = true;
                DetachAll();
            }
        }
        catch { }

        if (hadAttached)
            Thread.Sleep(150);

        return Run($"attach -r 127.0.0.1 -b {busId}");
    }

    public static (bool Ok, string Output) DetachPort(int port = 0)
    {
        return Run($"detach -p {port}");
    }

    public static (bool Ok, string Output) DetachAll()
    {
        var list = Run("port");
        if (!list.Ok)
            return list;

        var ports = Regex.Matches(list.Output, @"Port\s+(\d+)", RegexOptions.IgnoreCase)
            .Select(m => int.TryParse(m.Groups[1].Value, out int p) ? p : -1)
            .Where(p => p >= 0)
            .Distinct()
            .ToList();

        foreach (int p in ports)
            Run($"detach -p {p}");

        return (true, ports.Count > 0
            ? $"Desconectada(s) {ports.Count} porta(s) USB/IP."
            : "Nenhuma porta USB/IP estava conectada.");
    }

    private static (bool Ok, string Output) Run(string args)
    {
        string? exe = FindUsbIpExe();
        if (exe is null)
            return (false, "usbip.exe (usbip-win2) não encontrado.");

        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (proc is null)
                return (false, "Falha ao iniciar usbip.exe.");

            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            string combined = (stdout + "\n" + stderr).Trim();
            return (proc.ExitCode == 0, combined);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}

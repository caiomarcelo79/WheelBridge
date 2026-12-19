using System.Diagnostics;
using System.Text.RegularExpressions;

namespace KalganBridge.Infrastructure.SystemTools;

/// <summary>Integrates with Nefarius HidHide CLI to cloak the physical steering wheel from games and avoid double input.</summary>
public static class HidHideService
{
    public const string DownloadUrl = "https://github.com/nefarius/HidHide/releases/latest";

    public static string? FindCliExe()
    {
        string[] candidates =
        {
            @"C:\Program Files\Nefarius Software Solutions\HidHide\HidHideCLI.exe",
            @"C:\Program Files\HidHide\HidHideCLI.exe",
            Path.Combine(AppPaths.ExecutableDirectory, "HidHideCLI.exe"),
            Path.Combine(AppContext.BaseDirectory, "HidHideCLI.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool IsInstalled() => FindCliExe() is not null;

    public static (bool Ok, string Message) EnsureAppWhitelisted()
    {
        string? exe = AppPaths.ExecutablePath;
        if (string.IsNullOrEmpty(exe))
            return (false, "Caminho do executável não encontrado.");
        return Run($"--app-reg \"{exe}\"");
    }

    public static (bool Ok, string Message) SetDeviceHiddenForHardware(bool hide, ushort vid, ushort pid, bool allowElevation = true)
    {
        if (vid is 0x045E or 0x1234 || vid == 0)
            return (false, "Selecione ou conecte primeiro um volante físico válido (não virtual).");

        string match = pid != 0 ? $"VID_{vid:X4}&PID_{pid:X4}" : $"VID_{vid:X4}";
        var result = SetDeviceHidden(hide, match);
        if (!result.Ok && allowElevation && result.Message.Contains("Administrador", StringComparison.OrdinalIgnoreCase))
        {
            return SetDeviceHiddenElevated(hide, match);
        }
        return result;
    }

    public static void DisableCloakSafe()
    {
        if (!IsInstalled())
            return;
        try { Run("--cloak-off"); } catch { }
    }

    public static (bool Ok, string Message) SetDeviceHidden(bool hide, string? vidPidMatch = "VID_11FF&PID_2355")
    {
        if (!IsInstalled())
            return (false, "HidHideCLI.exe não encontrado.");

        if (hide)
            EnsureAppWhitelisted();

        var (okList, output) = Run("--dev-all");
        if (!okList)
            return (false, $"Falha ao listar dispositivos HidHide (execute como Administrador): {output}");

        var matches = Regex.Matches(output, "\"([^\"]*HID\\\\[^\"]*)\"", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value)
            .Where(path => path.Contains(vidPidMatch ?? "VID_11FF", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (matches.Count == 0)
            return (false, $"Nenhum dispositivo HID {vidPidMatch} encontrado no HidHide.");

        foreach (string instancePath in matches)
        {
            string flag = hide ? "--dev-hide" : "--dev-unhide";
            var res = Run($"{flag} \"{instancePath}\"");
            if (!res.Ok)
                return res;
        }

        var cloak = Run(hide ? "--cloak-on" : "--cloak-off");
        return cloak.Ok
            ? (true, hide ? $"Volante físico ({vidPidMatch}) ocultado dos jogos ({matches.Count} interface)." : $"Volante físico ({vidPidMatch}) visível novamente.")
            : cloak;
    }

    private static (bool Ok, string Message) SetDeviceHiddenElevated(bool hide, string vidPidMatch)
    {
        string? cli = FindCliExe();
        if (cli is null)
            return (false, "HidHideCLI.exe não encontrado.");

        try
        {
            static string EscapePs(string s) => s.Replace("'", "''");
            string exe = AppPaths.ExecutablePath;
            string cliEsc = EscapePs(cli);
            string exeEsc = EscapePs(exe);
            string matchEsc = EscapePs(vidPidMatch);

            string psScript = hide
                ? $@"$cli = '{cliEsc}'; & $cli --app-reg '{exeEsc}' | Out-Null; $all = & $cli --dev-all | Out-String; $paths = [regex]::Matches($all, '""([^""]*HID\\[^""]*)""') | ForEach-Object {{ $_.Groups[1].Value }} | Where-Object {{ $_ -imatch [regex]::Escape('{matchEsc}') }} | Select-Object -Unique; foreach ($p in $paths) {{ & $cli --dev-hide ""$p"" | Out-Null }}; & $cli --cloak-on | Out-Null"
                : $@"$cli = '{cliEsc}'; $all = & $cli --dev-all | Out-String; $paths = [regex]::Matches($all, '""([^""]*HID\\[^""]*)""') | ForEach-Object {{ $_.Groups[1].Value }} | Where-Object {{ $_ -imatch [regex]::Escape('{matchEsc}') }} | Select-Object -Unique; foreach ($p in $paths) {{ & $cli --dev-unhide ""$p"" | Out-Null }}; & $cli --cloak-off | Out-Null";

            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(psScript));
            using var proc = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            proc?.WaitForExit(10000);
            if (proc?.ExitCode == 0)
            {
                return (true, hide
                    ? $"Volante físico ({vidPidMatch}) ocultado dos jogos via HidHide."
                    : $"Volante físico ({vidPidMatch}) visível novamente.");
            }
            return (false, "Permissão de Administrador recusada ou HidHideCLI falhou.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private static (bool Ok, string Output) Run(string args)
    {
        string? cli = FindCliExe();
        if (cli is null)
            return (false, "HidHide não instalado.");
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = cli,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (proc is null)
                return (false, "Falha ao executar HidHideCLI.");
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            return (proc.ExitCode == 0, (stdout + "\n" + stderr).Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}

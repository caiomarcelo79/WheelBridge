using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using KalganBridge.Infrastructure.Output;

namespace KalganBridge.Infrastructure.SystemTools;

public enum VirtualDriverKind
{
    ViGEmBus,
    UsbIpWin2,
    HidHide,
    VJoy,
}

public sealed record DriverPackageInfo(
    VirtualDriverKind Kind,
    string DisplayName,
    string FileName,
    string LocalSearchPattern,
    string DownloadUrl,
    string SilentArgs,
    string Summary);

/// <summary>
/// One-click installer for virtual driver prerequisites (ViGEmBus, usbip-win2, HidHide, vJoy).
/// Resolves local installers next to the executable, extracts offline installers embedded in All-in-One builds,
/// or falls back to downloading from official GitHub releases.
/// </summary>
public static class DriverInstallerService
{
    public const string EmbeddedResourcePrefix = "KalganBridge.EmbeddedDrivers.";
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("KalganBridge/2.0");
        return client;
    }

    private static readonly Dictionary<VirtualDriverKind, DriverPackageInfo> Packages = new()
    {
        [VirtualDriverKind.ViGEmBus] = new(
            VirtualDriverKind.ViGEmBus,
            "ViGEmBus (Controle Xbox 360 Plug & Play)",
            "ViGEmBus_1.22.0_x64_x86_arm64.exe",
            "*ViGEmBus*.exe",
            "https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe",
            "/exenoui /qn /norestart",
            "Driver oficial da Microsoft/Nefarius para controle Xbox 360 virtual (Plug & Play sem reiniciar)."),

        [VirtualDriverKind.UsbIpWin2] = new(
            VirtualDriverKind.UsbIpWin2,
            "usbip-win2 (Volante USB Real Logitech G29/G27/G25/DFGT)",
            "USBip-0.9.7.8-x64.exe",
            "*USBip*.exe",
            "https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.7.8/USBip-0.9.7.8-x64.exe",
            "/SP- /SILENT /SUPPRESSMSGBOXES /NORESTART",
            "Permite ao Windows enxergar um volante Logitech G29/G27/G25/DFGT USB genuíno com 900° e FFB."),

        [VirtualDriverKind.HidHide] = new(
            VirtualDriverKind.HidHide,
            "HidHide (Ocultar volante físico e evitar duplo input)",
            "HidHide_1.5.230_x64.exe",
            "*HidHide*.exe",
            "https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe",
            "/exenoui /qn /norestart",
            "Esconde o volante físico dos jogos quando usar G29/vJoy para evitar comandos duplicados."),

        [VirtualDriverKind.VJoy] = new(
            VirtualDriverKind.VJoy,
            "njz3 vJoy 2.2.1 (DirectInput + Force Feedback)",
            "vJoySetup-2.2.1-signed.exe",
            "*vJoySetup*.exe",
            "https://github.com/njz3/vJoy/releases/download/v2.2.1.1/vJoySetup-2.2.1-signed.exe",
            "/SILENT /SUPPRESSMSGBOXES /NORESTART",
            "Driver DirectInput opcional com 32 botões e Force Feedback para simuladores."),
    };

    public static DriverPackageInfo GetPackage(VirtualDriverKind kind) => Packages[kind];

    public static bool IsDriverInstalled(VirtualDriverKind kind) => kind switch
    {
        VirtualDriverKind.ViGEmBus => ViGEmXboxOutput.IsBusInstalled(),
        VirtualDriverKind.UsbIpWin2 => UsbIpCliHelper.IsInstalled(),
        VirtualDriverKind.HidHide => HidHideService.IsInstalled(),
        VirtualDriverKind.VJoy => VJoyWheelOutput.IsDriverInstalled(),
        _ => false,
    };

    public static string? FindLocalInstaller(VirtualDriverKind kind)
    {
        var pkg = Packages[kind];
        string[] searchDirs =
        {
            AppPaths.BundledDriversDirectory,
            AppPaths.ExecutableDirectory,
            AppPaths.DriversCacheDirectory,
            Path.Combine(AppContext.BaseDirectory, "drivers"),
        };

        foreach (string dir in searchDirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir))
                continue;

            string exact = Path.Combine(dir, pkg.FileName);
            if (File.Exists(exact))
                return exact;

            var match = Directory.EnumerateFiles(dir, pkg.LocalSearchPattern, SearchOption.TopDirectoryOnly)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (match is not null)
                return match;
        }
        return null;
    }

    public static bool MatchesWildcard(string fileName, string pattern)
    {
        string regexPattern = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return Regex.IsMatch(fileName, regexPattern, RegexOptions.IgnoreCase);
    }

    public static string? FindEmbeddedResourceName(VirtualDriverKind kind, Assembly? assembly = null)
    {
        foreach (var asm in EnumerateCandidateAssemblies(assembly))
        {
            var pkg = Packages[kind];
            string[] names = asm.GetManifestResourceNames();

            string? exact = names.FirstOrDefault(n =>
                n.Equals(EmbeddedResourcePrefix + pkg.FileName, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                return exact;

            string? wildcard = names.FirstOrDefault(n =>
                n.StartsWith(EmbeddedResourcePrefix, StringComparison.OrdinalIgnoreCase)
                && MatchesWildcard(n[EmbeddedResourcePrefix.Length..], pkg.LocalSearchPattern));
            if (wildcard is not null)
                return wildcard;
        }
        return null;
    }

    private static IEnumerable<Assembly> EnumerateCandidateAssemblies(Assembly? explicitAssembly)
    {
        if (explicitAssembly is not null)
        {
            yield return explicitAssembly;
            yield break;
        }

        var seen = new HashSet<Assembly>();
        var entry = Assembly.GetEntryAssembly();
        if (entry is not null && seen.Add(entry))
            yield return entry;

        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!loaded.IsDynamic && seen.Add(loaded))
                yield return loaded;
        }
    }

    public static bool IsOfflineInstallerAvailable(VirtualDriverKind kind, Assembly? assembly = null) =>
        FindLocalInstaller(kind) is not null || FindEmbeddedResourceName(kind, assembly) is not null;

    public static int GetOfflineDriverCount(Assembly? assembly = null) =>
        Enum.GetValues<VirtualDriverKind>().Count(k => IsOfflineInstallerAvailable(k, assembly));

    public static string? TryExtractEmbeddedInstaller(
        VirtualDriverKind kind,
        IProgress<(string Stage, double Percent)>? progress = null,
        Assembly? assembly = null)
    {
        var pkg = Packages[kind];
        foreach (var asm in EnumerateCandidateAssemblies(assembly))
        {
            string? resourceName = FindEmbeddedResourceName(kind, asm);
            if (resourceName is null)
                continue;

            string fileName = resourceName[EmbeddedResourcePrefix.Length..];
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null)
                continue;

            Directory.CreateDirectory(AppPaths.DriversCacheDirectory);
            string destPath = Path.Combine(AppPaths.DriversCacheDirectory, fileName);

            if (File.Exists(destPath))
            {
                var info = new FileInfo(destPath);
                if (info.Length == stream.Length)
                    return destPath;
            }

            progress?.Report(($"Extraindo instalador embutido (All-in-One): {fileName}...", 35));
            string tmpPath = destPath + ".tmp";
            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.CopyTo(fs);
            }
            File.Move(tmpPath, destPath, overwrite: true);
            return destPath;
        }

        _ = pkg;
        return null;
    }

    public static async Task<(bool Ok, string Message)> InstallDriverAsync(
        VirtualDriverKind kind,
        IProgress<(string Stage, double Percent)>? progress = null,
        CancellationToken ct = default)
    {
        var pkg = Packages[kind];
        if (IsDriverInstalled(kind))
            return (true, $"{pkg.DisplayName} já está instalado e pronto.");

        try
        {
            string? installerPath = FindLocalInstaller(kind);
            if (installerPath is not null)
            {
                progress?.Report(($"Instalador local encontrado: {Path.GetFileName(installerPath)}", 40));
            }
            else
            {
                installerPath = TryExtractEmbeddedInstaller(kind, progress);
            }

            if (installerPath is null)
            {
                installerPath = await DownloadInstallerAsync(pkg, progress, ct).ConfigureAwait(false);
            }

            progress?.Report(($"Instalando {pkg.DisplayName} (confirme a janela de Administrador / UAC)...", 70));
            var (exitCode, runErr) = await RunElevatedInstallerAsync(installerPath, pkg.SilentArgs, ct).ConfigureAwait(false);

            if (exitCode is 3010 or 1641)
            {
                return (true, $"{pkg.DisplayName} instalado! O Windows pode pedir reinicialização para ativar o driver por completo.");
            }

            if (exitCode != 0 && !IsDriverInstalled(kind))
            {
                // Fallback to interactive installer if silent flags were rejected
                progress?.Report(($"Tentando modo assistido para {pkg.DisplayName}...", 80));
                var (interactiveCode, intErr) = await RunElevatedInstallerAsync(installerPath, string.Empty, ct).ConfigureAwait(false);
                if (interactiveCode != 0 && !IsDriverInstalled(kind))
                {
                    string detail = string.IsNullOrWhiteSpace(intErr) ? $"código {interactiveCode}" : intErr;
                    return (false, $"Instalação de {pkg.DisplayName} não concluiu ({detail}). {(string.IsNullOrEmpty(runErr) ? "" : runErr)}");
                }
            }

            if (kind == VirtualDriverKind.VJoy && IsDriverInstalled(VirtualDriverKind.VJoy))
            {
                progress?.Report(("Configurando vJoy #1 (32 botões + POV + 12 efeitos FFB)...", 92));
                VJoyWheelOutput.ConfigureVJoyWheelDevice(1, allowElevation: true);
            }

            progress?.Report(($"{pkg.DisplayName} pronto!", 100));
            bool okNow = IsDriverInstalled(kind);
            return okNow
                ? (true, $"{pkg.DisplayName} instalado e pronto para uso!")
                : (true, $"Instalador de {pkg.DisplayName} finalizado. Se o driver não aparecer imediatamente, clique em Atualizar ou reinicie o PC.");
        }
        catch (OperationCanceledException)
        {
            return (false, $"Instalação de {pkg.DisplayName} cancelada.");
        }
        catch (Exception ex)
        {
            return (false, $"Erro ao instalar {pkg.DisplayName}: {ex.Message}");
        }
    }

    public static async Task<(bool AllOk, string Summary)> InstallAllMissingDriversAsync(
        IProgress<(string Stage, double Percent)>? progress = null,
        CancellationToken ct = default)
    {
        VirtualDriverKind[] order =
        {
            VirtualDriverKind.ViGEmBus,
            VirtualDriverKind.HidHide,
            VirtualDriverKind.UsbIpWin2,
            VirtualDriverKind.VJoy,
        };

        var already = new List<string>();
        var installed = new List<string>();
        var failed = new List<string>();

        for (int i = 0; i < order.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var kind = order[i];
            var pkg = Packages[kind];
            double basePct = i * (100.0 / order.Length);
            double spanPct = 100.0 / order.Length;

            if (IsDriverInstalled(kind))
            {
                already.Add(pkg.DisplayName);
                progress?.Report(($"{pkg.DisplayName} já instalado.", basePct + spanPct));
                continue;
            }

            var subProgress = new Progress<(string Stage, double Percent)>(u =>
            {
                double mapped = basePct + Math.Clamp(u.Percent / 100.0, 0.0, 1.0) * spanPct;
                progress?.Report(($"[{i + 1}/{order.Length}] {u.Stage}", mapped));
            });

            var (ok, msg) = await InstallDriverAsync(kind, subProgress, ct).ConfigureAwait(false);
            if (ok)
                installed.Add(pkg.DisplayName);
            else
                failed.Add($"{pkg.DisplayName}: {msg}");
        }

        progress?.Report(("Instalação All-in-One finalizada.", 100));

        if (failed.Count == 0)
        {
            string summary = installed.Count == 0
                ? "Todos os 4 drivers virtuais já estavam instalados e prontos!"
                : $"Drivers instalados: {installed.Count} | Já presentes: {already.Count}. Tudo pronto para usar!";
            return (true, summary);
        }

        string failDetail = string.Join(" | ", failed);
        return (false, $"Instalados: {installed.Count} | Já presentes: {already.Count} | Falhas: {failDetail}");
    }

    private static async Task<string> DownloadInstallerAsync(
        DriverPackageInfo pkg,
        IProgress<(string Stage, double Percent)>? progress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(AppPaths.DriversCacheDirectory);
        string destPath = Path.Combine(AppPaths.DriversCacheDirectory, pkg.FileName);
        string tmpPath = destPath + ".part";

        progress?.Report(($"Baixando {pkg.DisplayName}...", 5));

        using var response = await Http.GetAsync(pkg.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        long totalBytes = response.Content.Headers.ContentLength ?? -1;
        await using (var remote = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var local = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buffer = new byte[81920];
            long downloaded = 0;
            int read;
            while ((read = await remote.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await local.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                downloaded += read;
                if (totalBytes > 0)
                {
                    double pct = Math.Clamp(5.0 + (downloaded / (double)totalBytes) * 55.0, 5.0, 60.0);
                    double mbDone = downloaded / (1024.0 * 1024.0);
                    double mbTotal = totalBytes / (1024.0 * 1024.0);
                    progress?.Report(($"Baixando {pkg.FileName}: {mbDone:0.0} / {mbTotal:0.0} MB", pct));
                }
            }
        }

        File.Move(tmpPath, destPath, overwrite: true);
        return destPath;
    }

    private static Task<(int ExitCode, string Error)> RunElevatedInstallerAsync(string exePath, string args, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo(exePath, args)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                };
                using var proc = Process.Start(psi);
                if (proc is null)
                    return (-1, "Não foi possível iniciar o instalador.");

                while (!proc.WaitForExit(250))
                {
                    if (ct.IsCancellationRequested)
                    {
                        try { proc.Kill(entireProcessTree: true); } catch { }
                        ct.ThrowIfCancellationRequested();
                    }
                }
                return (proc.ExitCode, string.Empty);
            }
            catch (Exception ex)
            {
                return (-1, ex.Message);
            }
        }, ct);
    }
}

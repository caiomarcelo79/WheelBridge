using System.Diagnostics;
using KalganBridge.Core.Config;

namespace KalganBridge.Infrastructure.SystemTools;

/// <summary>Detects running racing games by executable name so profiles can switch automatically.</summary>
public static class GameProcessWatcher
{
    public static BridgeProfile? FindMatchingProfile(
        WorkspaceConfig workspace,
        Func<OutputBackendKind, bool>? isBackendReady = null)
    {
        if (!workspace.AutoSwitchByGame || workspace.Profiles.Count == 0)
            return null;

        HashSet<string> running;
        try
        {
            running = Process.GetProcesses()
                .Select(p =>
                {
                    try { return p.ProcessName; }
                    catch { return string.Empty; }
                    finally { p.Dispose(); }
                })
                .Where(n => !string.IsNullOrEmpty(n))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return null;
        }

        return FindMatchingProfileForRunningProcesses(workspace, running, isBackendReady);
    }

    public static BridgeProfile? FindMatchingProfileForRunningProcesses(
        WorkspaceConfig workspace,
        IReadOnlySet<string> runningProcesses,
        Func<OutputBackendKind, bool>? isBackendReady = null)
    {
        if (!workspace.AutoSwitchByGame || workspace.Profiles.Count == 0)
            return null;

        // Keep active profile if it explicitly targets a running game.
        // Universal profiles (ProcessNames.Count == 0) must yield when a specific game starts!
        var active = workspace.GetActiveProfile();
        if (active.ProcessNames.Count > 0 && MatchesAny(active, runningProcesses))
            return active;

        var candidates = workspace.Profiles
            .Where(p => p.ProcessNames.Count > 0 && MatchesAny(p, runningProcesses))
            .ToList();
        if (candidates.Count == 0)
            return null;

        return candidates.FirstOrDefault(p => p.OutputBackend == active.OutputBackend && (isBackendReady is null || isBackendReady(p.OutputBackend)))
            ?? candidates.FirstOrDefault(p => isBackendReady is null || isBackendReady(p.OutputBackend))
            ?? candidates[0];
    }

    private static bool MatchesAny(BridgeProfile p, IReadOnlySet<string> running)
    {
        foreach (string proc in p.ProcessNames)
        {
            string clean = proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? proc[..^4]
                : proc;
            if (running.Contains(clean))
                return true;
        }
        return false;
    }
}

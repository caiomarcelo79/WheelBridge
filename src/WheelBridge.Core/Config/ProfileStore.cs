using System.Text.Json;
using System.Text.Json.Serialization;
using WheelBridge.Core.Output;

namespace WheelBridge.Core.Config;

public static class ProfileSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(BridgeProfile profile) => JsonSerializer.Serialize(profile, Options);

    public static BridgeProfile Deserialize(string json) =>
        JsonSerializer.Deserialize<BridgeProfile>(json, Options) ?? new BridgeProfile();

    public static BridgeProfile Clone(BridgeProfile profile) => Deserialize(Serialize(profile));

    public static string SerializeWorkspace(WorkspaceConfig workspace) => JsonSerializer.Serialize(workspace, Options);

    public static WorkspaceConfig DeserializeWorkspace(string json) =>
        JsonSerializer.Deserialize<WorkspaceConfig>(json, Options) ?? new WorkspaceConfig();
}

/// <summary>Multi-profile workspace persisted as %AppData%\WheelBridge\workspace.json.</summary>
public sealed class WorkspaceConfig
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; }
    public string ActiveProfileId { get; set; } = "g29-universal";
    public string ActiveRigId { get; set; } = "kalkan-g500";
    public PhysicalRigCalibration Rig { get; set; } = BuiltInPresets.CreateKalkanG500DefaultRig();
    public List<PhysicalRigCalibration> SavedRigs { get; set; } = new();
    public List<BridgeProfile> Profiles { get; set; } = new();
    public bool AutoSwitchByGame { get; set; } = true;
    public bool AutoSelectPhysicalWheel { get; set; } = true;
    public bool VirtualDevicePlugged { get; set; } = true;
    public bool GlobalHotkeysEnabled { get; set; } = true;
    public bool AutoUncloakOnExitOrUnplug { get; set; } = true;

    public BridgeProfile GetActiveProfile()
    {
        EnsurePopulated();
        return Profiles.FirstOrDefault(p => p.Id == ActiveProfileId) ?? Profiles[0];
    }

    public PhysicalRigCalibration GetActiveRig()
    {
        EnsurePopulated();
        return SavedRigs.FirstOrDefault(r => string.Equals(r.Id, ActiveRigId, StringComparison.OrdinalIgnoreCase))
            ?? SavedRigs[0];
    }

    public void EnsurePopulated()
    {
        if (string.IsNullOrWhiteSpace(Rig.Id))
            Rig.Id = "kalkan-g500";
        if (string.IsNullOrWhiteSpace(Rig.Name))
            Rig.Name = string.IsNullOrWhiteSpace(Rig.Device.InstanceName) ? "Kalkan G500 (Padrão)" : Rig.Device.InstanceName;

        BackfillMissingButtons(Rig);

        if (SavedRigs.Count == 0)
        {
            SavedRigs.Add(Rig.Clone());
            ActiveRigId = Rig.Id;
        }
        else
        {
            foreach (var r in SavedRigs)
            {
                if (string.IsNullOrWhiteSpace(r.Id))
                    r.Id = $"rig-{Guid.NewGuid().ToString("N")[..6]}";
                if (string.IsNullOrWhiteSpace(r.Name))
                    r.Name = r.Device.InstanceName ?? "Volante Salvo";
                BackfillMissingButtons(r);
            }

            if (!SavedRigs.Any(r => string.Equals(r.Id, ActiveRigId, StringComparison.OrdinalIgnoreCase)))
                ActiveRigId = SavedRigs[0].Id;
        }

        if (Profiles.Count == 0)
        {
            Profiles = BuiltInPresets.CreateDefaultCatalog(Rig);
            SchemaVersion = CurrentSchemaVersion;
            return;
        }

        if (SchemaVersion < CurrentSchemaVersion)
        {
            MigrateV1ToV2();
            SchemaVersion = CurrentSchemaVersion;
        }

        var defaultCatalog = BuiltInPresets.CreateDefaultCatalog(Rig);
        foreach (string requiredId in new[] { "xbox-universal", "g29-universal", "vjoy-universal", "g920-universal", "t300-universal" })
        {
            if (!Profiles.Any(p => string.Equals(p.Id, requiredId, StringComparison.OrdinalIgnoreCase)))
            {
                var preset = defaultCatalog.FirstOrDefault(p => p.Id == requiredId);
                if (preset is not null)
                    Profiles.Insert(0, preset);
            }
        }

        foreach (var p in Profiles)
            BackfillMissingButtons(p);
    }

    private void MigrateV1ToV2()
    {
        if (IsKalkanRig(Rig))
        {
            if (Math.Abs(Rig.PhysicalRotationDegrees - 900) < 0.5)
                Rig.PhysicalRotationDegrees = 1080;
            MigrateKalkanShifterExtras(Rig);
        }

        foreach (var saved in SavedRigs)
        {
            if (IsKalkanRig(saved))
            {
                if (Math.Abs(saved.PhysicalRotationDegrees - 900) < 0.5)
                    saved.PhysicalRotationDegrees = 1080;
                MigrateKalkanShifterExtras(saved);
            }
        }

        foreach (var p in Profiles)
        {
            bool isKalkanProfile = IsKalkanProfile(p);
            if (isKalkanProfile)
            {
                if (Math.Abs(p.Steering.WheelRotationDegrees - 900) < 0.5)
                    p.Steering.WheelRotationDegrees = 1080;
                MigrateKalkanShifterExtras(p);
            }

            if (p.Effects.SoftLockStrength >= 0.84 && p.Effects.SoftLockStrength <= 0.86)
                p.Effects.SoftLockStrength = 1.0;

            if (p.Steering.SoftLockEnabled && p.Steering.LockMode == RotationLockMode.Off)
                p.Steering.LockMode = RotationLockMode.Hard;
        }
    }

    private static bool IsKalkanRig(PhysicalRigCalibration rig) =>
        string.Equals(rig.Id, "kalkan-g500", StringComparison.OrdinalIgnoreCase)
        || (rig.Device.VendorId == 0x11FF && rig.Device.ProductId is 0x2355 or 0xF201);

    private static bool IsKalkanProfile(BridgeProfile p) =>
        (p.Device.VendorId == 0x11FF && p.Device.ProductId is 0x2355 or 0xF201)
        || (p.Device.VendorId is null && p.Device.ProductId is null && p.Effects.InvertFfb);

    private static void MigrateKalkanShifterExtras(PhysicalRigCalibration rig)
    {
        if (rig.HShifter.ResyncButton == 23)
            rig.HShifter.ResyncButton = -1;

        var b23Horn = rig.LogicalButtons.FirstOrDefault(x => x.PhysicalButton == 23 && x.Target == WheelLogicalButtons.Horn);
        if (b23Horn is not null && !rig.LogicalButtons.Any(x => x.Target == WheelLogicalButtons.ShifterExtra1))
            b23Horn.Target = WheelLogicalButtons.ShifterExtra1;

        var b15Guide = rig.LogicalButtons.FirstOrDefault(x => x.PhysicalButton == 15 && x.Target == WheelLogicalButtons.Guide);
        if (b15Guide is not null && !rig.LogicalButtons.Any(x => x.Target == WheelLogicalButtons.ShifterExtra2))
        {
            b15Guide.Target = WheelLogicalButtons.ShifterExtra2;
            rig.Buttons.RemoveAll(b => b.PhysicalButton == 15 && b.Target == XboxButtons.Guide);
        }
    }

    private static void MigrateKalkanShifterExtras(BridgeProfile p)
    {
        if (p.HShifter.ResyncButton == 23)
            p.HShifter.ResyncButton = -1;

        var b23Horn = p.LogicalButtons.FirstOrDefault(x => x.PhysicalButton == 23 && x.Target == WheelLogicalButtons.Horn);
        if (b23Horn is not null && !p.LogicalButtons.Any(x => x.Target == WheelLogicalButtons.ShifterExtra1))
            b23Horn.Target = WheelLogicalButtons.ShifterExtra1;

        var b15Guide = p.LogicalButtons.FirstOrDefault(x => x.PhysicalButton == 15 && x.Target == WheelLogicalButtons.Guide);
        if (b15Guide is not null && !p.LogicalButtons.Any(x => x.Target == WheelLogicalButtons.ShifterExtra2))
        {
            b15Guide.Target = WheelLogicalButtons.ShifterExtra2;
            p.Buttons.RemoveAll(b => b.PhysicalButton == 15 && b.Target == XboxButtons.Guide);
        }
    }

    private static void BackfillMissingButtons(PhysicalRigCalibration rig)
    {
        bool isKalkan = string.Equals(rig.Id, "kalkan-g500", StringComparison.OrdinalIgnoreCase)
            || (rig.Device.VendorId == 0x11FF && rig.Device.ProductId is 0x2355 or 0xF201);
        if (!isKalkan || rig.LogicalButtons.Count > 0)
            return;

        var defaults = BuiltInPresets.CreateKalkanG500DefaultRig();
        var usedPhys = new HashSet<int>();
        if (rig.Paddles.ShiftUpButton >= 0) usedPhys.Add(rig.Paddles.ShiftUpButton);
        if (rig.Paddles.ShiftDownButton >= 0) usedPhys.Add(rig.Paddles.ShiftDownButton);
        if (rig.HShifter.ResyncButton >= 0) usedPhys.Add(rig.HShifter.ResyncButton);
        foreach (var g in rig.HShifter.Gears) usedPhys.Add(g.Button);
        foreach (var lb in rig.LogicalButtons) usedPhys.Add(lb.PhysicalButton);

        foreach (var defLb in defaults.LogicalButtons)
        {
            if (!usedPhys.Contains(defLb.PhysicalButton) && !rig.LogicalButtons.Any(x => x.Target == defLb.Target))
            {
                rig.LogicalButtons.Add(new WheelButtonBinding { PhysicalButton = defLb.PhysicalButton, Target = defLb.Target });
                usedPhys.Add(defLb.PhysicalButton);
            }
        }

        foreach (var defXb in defaults.Buttons)
        {
            if (!rig.Buttons.Any(x => x.PhysicalButton == defXb.PhysicalButton || x.Target == defXb.Target))
                rig.Buttons.Add(new ButtonBinding { PhysicalButton = defXb.PhysicalButton, Target = defXb.Target });
        }
    }

    private static void BackfillMissingButtons(BridgeProfile p)
    {
        bool isKalkan = p.Device.VendorId == 0x11FF && p.Device.ProductId is 0x2355 or 0xF201;
        if (!isKalkan || p.LogicalButtons.Count > 0)
            return;

        var defaults = BuiltInPresets.CreateKalkanG500DefaultRig();
        var usedPhys = new HashSet<int>();
        if (p.Paddles.ShiftUpButton >= 0) usedPhys.Add(p.Paddles.ShiftUpButton);
        if (p.Paddles.ShiftDownButton >= 0) usedPhys.Add(p.Paddles.ShiftDownButton);
        if (p.HShifter.ResyncButton >= 0) usedPhys.Add(p.HShifter.ResyncButton);
        foreach (var g in p.HShifter.Gears) usedPhys.Add(g.Button);
        foreach (var lb in p.LogicalButtons) usedPhys.Add(lb.PhysicalButton);

        foreach (var defLb in defaults.LogicalButtons)
        {
            if (!usedPhys.Contains(defLb.PhysicalButton) && !p.LogicalButtons.Any(x => x.Target == defLb.Target))
            {
                p.LogicalButtons.Add(new WheelButtonBinding { PhysicalButton = defLb.PhysicalButton, Target = defLb.Target });
                usedPhys.Add(defLb.PhysicalButton);
            }
        }

        foreach (var defXb in defaults.Buttons)
        {
            if (!p.Buttons.Any(x => x.PhysicalButton == defXb.PhysicalButton || x.Target == defXb.Target))
                p.Buttons.Add(new ButtonBinding { PhysicalButton = defXb.PhysicalButton, Target = defXb.Target });
        }
    }

    /// <summary>Copies the shared physical rig calibration onto all profiles so changing games preserves calibration.</summary>
    public void SyncRigAcrossProfiles(BridgeProfile calibratedSource)
    {
        EnsurePopulated();
        var activeRig = SavedRigs.FirstOrDefault(r => string.Equals(r.Id, ActiveRigId, StringComparison.OrdinalIgnoreCase));
        string keepId = activeRig?.Id ?? (string.IsNullOrWhiteSpace(ActiveRigId) ? "kalkan-g500" : ActiveRigId);
        string keepName = activeRig?.Name ?? Rig.Name;

        Rig = PhysicalRigCalibration.FromProfile(calibratedSource, keepId, keepName);
        ActiveRigId = Rig.Id;

        int idx = SavedRigs.FindIndex(r => string.Equals(r.Id, Rig.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            SavedRigs[idx] = Rig.Clone();
        else
            SavedRigs.Add(Rig.Clone());

        foreach (var p in Profiles)
            Rig.ApplyTo(p);
    }

    /// <summary>Switches the active physical wheel rig calibration and applies it across all game profiles.</summary>
    public bool ActivateSavedRig(string rigId)
    {
        EnsurePopulated();
        var rig = SavedRigs.FirstOrDefault(r => string.Equals(r.Id, rigId, StringComparison.OrdinalIgnoreCase));
        if (rig is null)
            return false;

        ActiveRigId = rig.Id;
        Rig = rig.Clone();
        foreach (var p in Profiles)
            Rig.ApplyTo(p);
        return true;
    }

    /// <summary>
    /// Finds an existing saved rig matching the physical DirectInput wheel (or creates one from an appropriate template)
    /// and applies it across all game profiles.
    /// </summary>
    public PhysicalRigCalibration ActivateOrCreateRigForDevice(
        Guid? instanceGuid,
        Guid? productGuid,
        ushort vid,
        ushort pid,
        string instanceName)
    {
        EnsurePopulated();

        PhysicalRigCalibration? match =
            (instanceGuid.HasValue ? SavedRigs.FirstOrDefault(r => r.Device.InstanceGuid == instanceGuid) : null)
            ?? (productGuid.HasValue ? SavedRigs.FirstOrDefault(r => r.Device.ProductGuid == productGuid) : null)
            ?? (vid != 0 ? SavedRigs.FirstOrDefault(r => r.Device.VendorId == vid && r.Device.ProductId == pid) : null)
            ?? SavedRigs.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Device.InstanceName)
                && instanceName.Contains(r.Device.InstanceName, StringComparison.OrdinalIgnoreCase));

        if (match is null)
        {
            var templates = BuiltInPresets.CreateRigTemplates();
            string templateId = BuiltInPresets.SelectTemplateIdForDevice(vid, pid, instanceName);
            var template = (templates.FirstOrDefault(t => t.Id == templateId) ?? templates[0]).Clone();
            string cleanName = string.IsNullOrWhiteSpace(instanceName) ? $"Volante {vid:X4}:{pid:X4}" : instanceName.Trim();
            string slug = new string(cleanName.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
            if (string.IsNullOrEmpty(slug))
                slug = "wheel";
            template.Id = $"{slug}-{vid:x4}{pid:x4}-{Guid.NewGuid().ToString("N")[..4]}";
            template.Name = vid != 0 ? $"{cleanName} ({vid:X4}:{pid:X4})" : cleanName;
            template.UpdatedAtUtc = DateTime.UtcNow;
            SavedRigs.Add(template);
            match = template;
        }

        match.Device.InstanceGuid = instanceGuid ?? match.Device.InstanceGuid;
        match.Device.ProductGuid = productGuid ?? match.Device.ProductGuid;
        if (vid != 0) match.Device.VendorId = vid;
        if (pid != 0) match.Device.ProductId = pid;
        if (!string.IsNullOrWhiteSpace(instanceName))
            match.Device.InstanceName = instanceName;

        ActiveRigId = match.Id;
        Rig = match.Clone();
        foreach (var p in Profiles)
            Rig.ApplyTo(p);

        return match;
    }

    /// <summary>Applies a built-in hardware template onto the currently active rig while optionally keeping the physical device identity.</summary>
    public bool ApplyTemplateToActiveRig(string templateId, bool preserveDeviceSelector = true)
    {
        EnsurePopulated();
        var template = BuiltInPresets.CreateRigTemplates()
            .FirstOrDefault(t => string.Equals(t.Id, templateId, StringComparison.OrdinalIgnoreCase));
        if (template is null)
            return false;

        var current = GetActiveRig();
        var applied = template.Clone();
        applied.Id = current.Id;
        applied.Name = preserveDeviceSelector && !string.IsNullOrWhiteSpace(current.Name) ? current.Name : template.Name;
        applied.UpdatedAtUtc = DateTime.UtcNow;
        if (preserveDeviceSelector)
            applied.Device = current.Device;

        int idx = SavedRigs.FindIndex(r => string.Equals(r.Id, applied.Id, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            SavedRigs[idx] = applied.Clone();
        else
            SavedRigs.Add(applied.Clone());

        ActiveRigId = applied.Id;
        Rig = applied.Clone();
        foreach (var p in Profiles)
            Rig.ApplyTo(p);

        return true;
    }
}

/// <summary>Loads/saves the profile from %AppData%\WheelBridge\profile.json (with automatic migration from legacy %AppData%\KalganBridge).</summary>
public sealed class ProfileStore
{
    public const string LegacyFolderName = "KalganBridge";

    public ProfileStore(string? directory = null, string? legacyDirectory = null)
    {
        if (directory is null)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            Directory = Path.Combine(appData, "WheelBridge");
            LegacyDirectory = legacyDirectory ?? Path.Combine(appData, LegacyFolderName);
        }
        else
        {
            Directory = directory;
            LegacyDirectory = legacyDirectory;
        }
    }

    public string Directory { get; }
    public string? LegacyDirectory { get; }
    public string FilePath => Path.Combine(Directory, "profile.json");
    public string WorkspaceFilePath => Path.Combine(Directory, "workspace.json");

    public BridgeProfile Load()
    {
        if (!File.Exists(FilePath))
            return new BridgeProfile();
        try
        {
            return ProfileSerializer.Deserialize(File.ReadAllText(FilePath));
        }
        catch (JsonException)
        {
            File.Copy(FilePath, FilePath + ".corrompido", overwrite: true);
            return new BridgeProfile();
        }
    }

    public void Save(BridgeProfile profile)
    {
        System.IO.Directory.CreateDirectory(Directory);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, ProfileSerializer.Serialize(profile));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public WorkspaceConfig LoadWorkspace()
    {
        if (File.Exists(WorkspaceFilePath))
        {
            try
            {
                var ws = ProfileSerializer.DeserializeWorkspace(File.ReadAllText(WorkspaceFilePath));
                ws.EnsurePopulated();
                return ws;
            }
            catch (JsonException)
            {
                File.Copy(WorkspaceFilePath, WorkspaceFilePath + ".corrompido", overwrite: true);
            }
        }

        // Auto-migrate existing %AppData%\KalganBridge\workspace.json when WheelBridge has no workspace yet.
        if (!string.IsNullOrEmpty(LegacyDirectory))
        {
            string legacyWorkspacePath = Path.Combine(LegacyDirectory, "workspace.json");
            if (File.Exists(legacyWorkspacePath))
            {
                try
                {
                    var migratedWs = ProfileSerializer.DeserializeWorkspace(File.ReadAllText(legacyWorkspacePath));
                    migratedWs.EnsurePopulated();
                    SaveWorkspace(migratedWs);
                    return migratedWs;
                }
                catch (JsonException)
                {
                    // Fall through to profile migration / defaults if legacy workspace is corrupt.
                }
            }
        }

        // Migrate legacy profile.json (current folder first, then legacy %AppData%\KalganBridge) to preserve user calibration.
        string? profileToMigrate = File.Exists(FilePath)
            ? FilePath
            : (!string.IsNullOrEmpty(LegacyDirectory) && File.Exists(Path.Combine(LegacyDirectory, "profile.json"))
                ? Path.Combine(LegacyDirectory, "profile.json")
                : null);

        PhysicalRigCalibration migratedRig;
        if (profileToMigrate is not null)
        {
            try
            {
                migratedRig = PhysicalRigCalibration.FromProfile(
                    ProfileSerializer.Deserialize(File.ReadAllText(profileToMigrate)));
            }
            catch (JsonException)
            {
                migratedRig = BuiltInPresets.CreateKalkanG500DefaultRig();
            }
        }
        else
        {
            migratedRig = BuiltInPresets.CreateKalkanG500DefaultRig();
        }

        var fresh = new WorkspaceConfig
        {
            SchemaVersion = WorkspaceConfig.CurrentSchemaVersion,
            ActiveProfileId = "g29-universal",
            Rig = migratedRig,
            Profiles = BuiltInPresets.CreateDefaultCatalog(migratedRig),
        };
        if (profileToMigrate is not null)
            SaveWorkspace(fresh);
        return fresh;
    }

    public void SaveWorkspace(WorkspaceConfig workspace)
    {
        workspace.EnsurePopulated();
        System.IO.Directory.CreateDirectory(Directory);
        string tmp = WorkspaceFilePath + ".tmp";
        File.WriteAllText(tmp, ProfileSerializer.SerializeWorkspace(workspace));
        File.Move(tmp, WorkspaceFilePath, overwrite: true);
    }

    public void ExportProfile(BridgeProfile profile, string filePath)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            System.IO.Directory.CreateDirectory(dir);
        File.WriteAllText(filePath, ProfileSerializer.Serialize(profile));
    }

    public BridgeProfile ImportProfile(string filePath)
    {
        string json = File.ReadAllText(filePath);
        var profile = ProfileSerializer.Deserialize(json);
        if (string.IsNullOrWhiteSpace(profile.Id))
            profile.Id = $"imported-{Guid.NewGuid().ToString("N")[..6]}";
        return profile;
    }
}

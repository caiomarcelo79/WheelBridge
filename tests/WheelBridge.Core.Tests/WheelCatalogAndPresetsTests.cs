using WheelBridge.Core.Config;
using WheelBridge.Core.Input;
using WheelBridge.Core.Mapping;
using WheelBridge.Core.Output;
using WheelBridge.Core.UsbIp;

namespace WheelBridge.Core.Tests;

public class WheelCatalogAndPresetsTests
{
    [Theory]
    [InlineData(WheelModel.LogitechG29, 0x046D, 0xC24F, 900, true, true)]
    [InlineData(WheelModel.LogitechG923, 0x046D, 0xC266, 900, true, true)]
    [InlineData(WheelModel.LogitechG920, 0x046D, 0xC262, 900, true, true)]
    [InlineData(WheelModel.LogitechG27, 0x046D, 0xC29B, 900, true, true)]
    [InlineData(WheelModel.LogitechG25, 0x046D, 0xC299, 900, true, true)]
    [InlineData(WheelModel.LogitechDrivingForceGT, 0x046D, 0xC29A, 900, false, false)]
    [InlineData(WheelModel.ThrustmasterT300RS, 0x044F, 0xB66E, 1080, true, true)]
    [InlineData(WheelModel.ThrustmasterT150, 0x044F, 0xB677, 1080, true, true)]
    [InlineData(WheelModel.ThrustmasterT500RS, 0x044F, 0xB65E, 1080, true, true)]
    [InlineData(WheelModel.ThrustmasterTX, 0x044F, 0xB669, 900, true, true)]
    [InlineData(WheelModel.DirectInputGenericWheel, 0x1234, 0xBEAD, 1080, true, true)]
    [InlineData(WheelModel.Xbox360, 0x045E, 0x028E, 270, false, false)]
    public void CatalogMatchesRealHardwareIds(
        WheelModel model, ushort vid, ushort pid, int defaultRot, bool hasClutch, bool hasShifter)
    {
        var spec = WheelCatalog.Get(model);
        Assert.Equal(vid, spec.VendorId);
        Assert.Equal(pid, spec.ProductId);
        Assert.Equal(defaultRot, spec.DefaultRotationDegrees);
        Assert.Equal(hasClutch, spec.HasClutchPedal);
        Assert.Equal(hasShifter, spec.HasHShifter);
    }

    [Fact]
    public void DefaultRigMatchesKalkanG500DirectInputLayout()
    {
        var rig = BuiltInPresets.CreateKalkanG500DefaultRig();
        Assert.Equal(1080, rig.PhysicalRotationDegrees);
        Assert.Equal(AxisId.X, rig.SteeringAxis.Axis);
        Assert.Equal(AxisId.Z, rig.ThrottleAxis.Axis);
        Assert.Equal(0, rig.ThrottleAxis.Released);
        Assert.Equal(RawInputState.AxisMax, rig.ThrottleAxis.Pressed);
        Assert.Equal(AxisId.RotationZ, rig.BrakeAxis.Axis);
        Assert.Equal(AxisId.Slider0, rig.ClutchAxis.Axis);
        Assert.True(rig.ClutchEnabled);
        Assert.True(rig.HShifter.Enabled);
        Assert.Equal(-1, rig.HShifter.ResyncButton);
        Assert.Equal(7, rig.HShifter.Gears.Count);
        Assert.Contains(rig.LogicalButtons, b => b.PhysicalButton == 23 && b.Target == WheelLogicalButtons.ShifterExtra1);
        Assert.Contains(rig.LogicalButtons, b => b.PhysicalButton == 15 && b.Target == WheelLogicalButtons.ShifterExtra2);
        Assert.DoesNotContain(rig.Buttons, b => b.PhysicalButton == 15 && b.Target == XboxButtons.Guide);
    }

    [Fact]
    public void BuiltInCatalogCoversForzaHorizon3And4PlusMajorSims()
    {
        var catalog = BuiltInPresets.CreateDefaultCatalog();
        var g29 = catalog.First(p => p.Id == "g29-universal");
        Assert.Equal(WheelModel.LogitechG29, g29.TargetWheel);
        Assert.Equal(OutputBackendKind.UsbIpLogitech, g29.OutputBackend);
        Assert.Equal(ShifterOutputMode.DirectGearButtons, g29.ShifterMode);
        Assert.Equal(0.0, g29.Steering.CenterDeadzone);
        Assert.Equal(0.0, g29.Steering.AntiDeadzone);
        Assert.Equal(1.0, g29.Steering.CurveExponent);
        Assert.Equal(0.0, g29.Throttle.LowerDeadzone);
        Assert.Equal(0.0, g29.Brake.LowerDeadzone);
        Assert.Equal(0.0, g29.Clutch.LowerDeadzone);

        Assert.Contains(catalog, p => p.Id == "fh3-xbox" && p.ProcessNames.Contains("forza_x64_release_final"));
        Assert.Contains(catalog, p => p.Id == "fh3-g29" && p.TargetWheel == WheelModel.LogitechG29);
        Assert.Contains(catalog, p => p.Id == "fh4-xbox" && p.ProcessNames.Contains("ForzaHorizon4"));
        Assert.Contains(catalog, p => p.Id == "fh4-g29" && p.TargetWheel == WheelModel.LogitechG29);
        Assert.Contains(catalog, p => p.TargetWheel == WheelModel.LogitechG27);
        Assert.Contains(catalog, p => p.TargetWheel == WheelModel.LogitechG25);
        Assert.Contains(catalog, p => p.TargetWheel == WheelModel.LogitechDrivingForceGT);
        Assert.True(catalog.Count >= 10);
    }

    [Fact]
    public void WorkspaceRoundTripsAndMigratesLegacyProfile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "wheelbridge-ws-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProfileStore(dir);

            // Seed legacy profile.json without workspace.json
            var legacy = new BridgeProfile
            {
                Steering = new SteeringSettings { EffectiveAngleDegrees = 360 },
            };
            legacy.Throttle.Axis = new PedalAxisBinding { Axis = AxisId.Y, Released = 0, Pressed = 65535 };
            store.Save(legacy);

            var migrated = store.LoadWorkspace();
            Assert.NotEmpty(migrated.Profiles);
            Assert.Equal(AxisId.Y, migrated.Rig.ThrottleAxis.Axis);

            // Sync rig calibration across all profiles
            var calibrated = ProfileSerializer.Clone(migrated.GetActiveProfile());
            calibrated.Paddles.ShiftUpButton = 9;
            migrated.SyncRigAcrossProfiles(calibrated);
            store.SaveWorkspace(migrated);
            Assert.True(File.Exists(store.WorkspaceFilePath));

            var reloaded = store.LoadWorkspace();
            Assert.All(reloaded.Profiles, p => Assert.Equal(9, p.Paddles.ShiftUpButton));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void UniversalMapperSwitchesBetweenDirectAndSequentialShifting()
    {
        var rig = BuiltInPresets.CreateKalkanG500DefaultRig();
        var raw = new RawInputState();
        raw.Axes[(int)AxisId.X] = 32768;
        raw.Axes[(int)AxisId.Z] = 65535; // full throttle
        raw.Buttons[16] = true;       // 1st gear
        raw.Buttons[0] = true;        // Primary / A

        // USB/IP G29 with AutoByModel -> direct gears
        var g29Profile = new BridgeProfile
        {
            TargetWheel = WheelModel.LogitechG29,
            OutputBackend = OutputBackendKind.UsbIpLogitech,
            ShifterMode = ShifterOutputMode.AutoByModel,
        };
        rig.ApplyTo(g29Profile);

        var mapper = new UniversalMapper();
        var wG29 = mapper.MapWheel(raw, g29Profile, 1000);
        Assert.True(wG29.EmitDirectGears);
        Assert.Equal(1, wG29.EngagedGear);
        Assert.Equal(1.0, wG29.Throttle, 2);
        Assert.True(wG29.Has(WheelLogicalButtons.Primary));

        // Xbox 360 with AutoByModel -> sequential translation
        var xboxProfile = new BridgeProfile
        {
            TargetWheel = WheelModel.Xbox360,
            OutputBackend = OutputBackendKind.ViGEmXbox360,
            ShifterMode = ShifterOutputMode.AutoByModel,
        };
        rig.ApplyTo(xboxProfile);

        var wXbox = mapper.MapWheel(raw, xboxProfile, 1000);
        Assert.False(wXbox.EmitDirectGears);
        var xpad = UniversalMapper.ToXboxState(wXbox, xboxProfile);
        Assert.Equal(255, xpad.RightTrigger);
        Assert.True((xpad.Buttons & XboxButtons.A) != 0);
    }

    [Theory]
    [InlineData(0x11FF, 0x2355, "KalkanG500", "kalkan-g500", true, 1080)]
    [InlineData(0x046D, 0xC262, "Logitech G920 Driving Force Racing Wheel for Xbox One", "logitech-wheel", false, 900)]
    [InlineData(0x044F, 0xB677, "Thrustmaster T150 Racing Wheel", "thrustmaster-wheel", false, 900)]
    [InlineData(0x11FF, 0x3232, "PXN V99 Steering Wheel", "pxn-wheel", false, 900)]
    [InlineData(0x0F0D, 0x00AA, "HORI Racing Wheel Overdrive", "generic-combined", false, 270)]
    [InlineData(0x1235, 0x5678, "Generic USB Steering Wheel", "generic-separate", false, 900)]
    public void RigTemplatesSelectProperBrandCalibrationAndFfbPolarity(
        ushort vid, ushort pid, string instanceName, string expectedTemplateId, bool expectedInvertFfb, double expectedRot)
    {
        string selectedId = BuiltInPresets.SelectTemplateIdForDevice(vid, pid, instanceName);
        Assert.Equal(expectedTemplateId, selectedId);

        var templates = BuiltInPresets.CreateRigTemplates();
        var rig = templates.First(t => t.Id == selectedId);
        Assert.Equal(expectedInvertFfb, rig.InvertFfb);
        Assert.Equal(expectedRot, rig.PhysicalRotationDegrees);
    }

    [Fact]
    public void MultiWheelWorkspacePreservesSeparateRigsWithoutKalkanButtonPollution()
    {
        var ws = new WorkspaceConfig();
        ws.EnsurePopulated();

        Guid g920Guid = Guid.NewGuid();
        Guid t300Guid = Guid.NewGuid();

        var g920Rig = ws.ActivateOrCreateRigForDevice(g920Guid, Guid.NewGuid(), 0x046D, 0xC262, "Logitech G920 Xbox");
        Assert.False(g920Rig.InvertFfb);
        Assert.DoesNotContain(g920Rig.LogicalButtons, b => b.Target == WheelLogicalButtons.ShifterExtra1 && b.PhysicalButton == 23);

        // Customize G920 steering center and verify it survives switching to T300 and back
        var activeG920 = ws.GetActiveProfile();
        activeG920.Steering.Axis.Center = 31000;
        ws.SyncRigAcrossProfiles(activeG920);

        var t300Rig = ws.ActivateOrCreateRigForDevice(t300Guid, Guid.NewGuid(), 0x044F, 0xB66E, "Thrustmaster T300RS");
        Assert.False(t300Rig.InvertFfb);
        Assert.Equal(AxisId.RotationZ, ws.GetActiveProfile().Throttle.Axis.Axis);

        ws.ActivateOrCreateRigForDevice(g920Guid, null, 0x046D, 0xC262, "Logitech G920 Xbox");
        Assert.Equal(31000, ws.GetActiveProfile().Steering.Axis.Center);
        Assert.False(ws.GetActiveProfile().Effects.InvertFfb);
    }

    [Fact]
    public void WorkspaceMigratesV1Kalkan900AndShifterButtonsToV2()
    {
        var v1 = new WorkspaceConfig
        {
            SchemaVersion = 0,
            Rig = new PhysicalRigCalibration
            {
                Id = "kalkan-g500",
                Name = "Kalkan G500",
                PhysicalRotationDegrees = 900,
                InvertFfb = true,
                HShifter = new HShifterSettings { Enabled = true, ResyncButton = 23 },
                Buttons = new List<ButtonBinding> { new() { PhysicalButton = 15, Target = XboxButtons.Guide } },
                LogicalButtons = new List<WheelButtonBinding>
                {
                    new() { PhysicalButton = 15, Target = WheelLogicalButtons.Guide },
                    new() { PhysicalButton = 23, Target = WheelLogicalButtons.Horn },
                },
            },
            Profiles = new List<BridgeProfile>
            {
                new()
                {
                    Id = "g29-universal",
                    TargetWheel = WheelModel.LogitechG29,
                    Steering = new SteeringSettings { WheelRotationDegrees = 900, EffectiveAngleDegrees = 270, SoftLockEnabled = true, LockMode = RotationLockMode.Off },
                    Effects = new EffectsSettings { InvertFfb = true, SoftLockStrength = 0.85 },
                    HShifter = new HShifterSettings { Enabled = true, ResyncButton = 23 },
                    Buttons = new List<ButtonBinding> { new() { PhysicalButton = 15, Target = XboxButtons.Guide } },
                    LogicalButtons = new List<WheelButtonBinding>
                    {
                        new() { PhysicalButton = 15, Target = WheelLogicalButtons.Guide },
                        new() { PhysicalButton = 23, Target = WheelLogicalButtons.Horn },
                    },
                },
            },
        };

        v1.EnsurePopulated();

        Assert.Equal(WorkspaceConfig.CurrentSchemaVersion, v1.SchemaVersion);
        Assert.Equal(1080, v1.Rig.PhysicalRotationDegrees);
        Assert.Equal(-1, v1.Rig.HShifter.ResyncButton);
        Assert.Contains(v1.Rig.LogicalButtons, b => b.PhysicalButton == 23 && b.Target == WheelLogicalButtons.ShifterExtra1);
        Assert.Contains(v1.Rig.LogicalButtons, b => b.PhysicalButton == 15 && b.Target == WheelLogicalButtons.ShifterExtra2);
        Assert.DoesNotContain(v1.Rig.Buttons, b => b.PhysicalButton == 15 && b.Target == XboxButtons.Guide);

        var g29 = v1.Profiles.First(p => p.Id == "g29-universal");
        Assert.Equal(1080, g29.Steering.WheelRotationDegrees);
        Assert.Equal(RotationLockMode.Hard, g29.Steering.LockMode);
        Assert.Equal(1.0, g29.Effects.SoftLockStrength);
        Assert.Contains(v1.Profiles, p => p.Id == "t300-universal");
        Assert.Contains(v1.Profiles, p => p.Id == "g920-universal");
    }

    [Fact]
    public void TransmissionModesAndAutoClutchOnPaddlesWorkProperly()
    {
        var rig = BuiltInPresets.CreateKalkanG500DefaultRig();
        var mapper = new UniversalMapper();

        // 1. PaddlesOnly silences engaged H-shifter gate and does not leak it to pass-through
        var paddlesProfile = new BridgeProfile
        {
            TargetWheel = WheelModel.LogitechG29,
            OutputBackend = OutputBackendKind.UsbIpLogitech,
            TransmissionMode = TransmissionInputMode.PaddlesOnly,
            PassThroughUnmappedButtons = true,
        };
        rig.ApplyTo(paddlesProfile);
        paddlesProfile.Paddles.AutoClutchOnPaddles = true;

        var raw = new RawInputState();
        raw.Axes[(int)AxisId.X] = 32768;
        raw.Buttons[16] = true; // 1st gear physically parked
        raw.Buttons[5] = true;  // Right paddle pulled

        var w0 = mapper.MapWheel(raw, paddlesProfile, 100);
        Assert.Null(w0.EngagedGear);
        Assert.False(w0.EmitDirectGears);
        Assert.Equal(WheelLogicalButtons.None, w0.Buttons & WheelLogicalButtons.ShifterExtra1);
        Assert.True(w0.ClutchHeld);   // Auto-clutch lead engaged
        Assert.False(w0.ShiftUp);     // Still in 15ms clutch lead

        var w1 = mapper.MapWheel(raw, paddlesProfile, 120);
        Assert.True(w1.ClutchHeld);
        Assert.True(w1.ShiftUp);
        Assert.True(w1.Has(WheelLogicalButtons.RightPaddle));

        // 2. HShifterOnly silences paddles (including LogicalButtons LeftPaddle/RightPaddle)
        var hOnlyProfile = new BridgeProfile
        {
            TargetWheel = WheelModel.LogitechG29,
            OutputBackend = OutputBackendKind.UsbIpLogitech,
            TransmissionMode = TransmissionInputMode.HShifterOnly,
        };
        rig.ApplyTo(hOnlyProfile);
        var wH = mapper.MapWheel(raw, hOnlyProfile, 200);
        Assert.Equal(1, wH.EngagedGear);
        Assert.False(wH.ShiftUp);
        Assert.False(wH.Has(WheelLogicalButtons.RightPaddle));
    }

    [Fact]
    public void PassThroughUnmappedButtonsRoutesExtraPhysicalButtonsToBindableSlots()
    {
        var rig = BuiltInPresets.CreateKalkanG500DefaultRig();
        var profile = new BridgeProfile
        {
            TargetWheel = WheelModel.LogitechG29,
            OutputBackend = OutputBackendKind.UsbIpLogitech,
            PassThroughUnmappedButtons = true,
        };
        rig.ApplyTo(profile);

        var raw = new RawInputState();
        raw.Axes[(int)AxisId.X] = 32768;
        raw.Buttons[24] = true;
        raw.Buttons[25] = true;

        var mapper = new UniversalMapper();
        var w = mapper.MapWheel(raw, profile, 0);
        uint mask = LogitechReportEncoder.BuildModelButtonMask(w, WheelModel.LogitechG29);

        // Two distinct buttons emitted and visible to G29/Forza
        Assert.True(System.Numerics.BitOperations.PopCount(mask) >= 2);
    }

    [Fact]
    public void ProfileStoreAutoMigratesLegacyKalganBridgeWorkspace()
    {
        string newDir = Path.Combine(Path.GetTempPath(), "wheelbridge-new-" + Guid.NewGuid().ToString("N"));
        string legacyDir = Path.Combine(Path.GetTempPath(), "wheelbridge-legacy-" + Guid.NewGuid().ToString("N"));
        try
        {
            var legacyStore = new ProfileStore(legacyDir);
            var legacyWs = new WorkspaceConfig
            {
                ActiveProfileId = "t300-universal",
                Rig = BuiltInPresets.CreateKalkanG500DefaultRig(),
            };
            legacyWs.EnsurePopulated();
            legacyWs.Rig.Paddles.ShiftUpButton = 11;
            legacyStore.SaveWorkspace(legacyWs);

            var store = new ProfileStore(newDir, legacyDir);
            var loaded = store.LoadWorkspace();

            Assert.Equal("t300-universal", loaded.ActiveProfileId);
            Assert.Equal(11, loaded.Rig.Paddles.ShiftUpButton);
            Assert.True(File.Exists(store.WorkspaceFilePath));
            Assert.True(File.Exists(legacyStore.WorkspaceFilePath)); // backup kept untouched
        }
        finally
        {
            if (Directory.Exists(newDir)) Directory.Delete(newDir, true);
            if (Directory.Exists(legacyDir)) Directory.Delete(legacyDir, true);
        }
    }
}

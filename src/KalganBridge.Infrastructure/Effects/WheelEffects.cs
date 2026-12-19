using KalganBridge.Core.Config;
using KalganBridge.Core.Ffb;
using SharpDX;
using SharpDX.DirectInput;

namespace KalganBridge.Infrastructure.Effects;

/// <summary>
/// Full DirectInput Force Feedback actuator for the physical Kalkan G500 (PID 2355):
/// drives ConstantForce, Spring (+ Soft-Lock end-stop), Damper, Friction, and Periodic effects
/// from either real DirectInput/Logitech FFB or ViGEm Xbox rumble.
/// </summary>
public sealed class WheelEffects : IDisposable
{
    private const int DiMax = 10000;
    private const int Infinite = -1;

    private readonly Joystick _joystick;
    private readonly int[] _axes;
    private readonly int[] _directions;
    private readonly HashSet<Guid> _supportedEffects = new();

    private Effect? _constant;
    private Effect? _spring;
    private Effect? _damper;
    private Effect? _friction;
    private Effect? _periodic;
    private Guid _periodicGuid = EffectGuid.Sine;

    private int _lastConstant = int.MinValue;
    private int _lastSpring = int.MinValue;
    private int _lastDamper = int.MinValue;
    private int _lastFriction = int.MinValue;
    private int _lastPeriodicMag = int.MinValue;
    private int _lastPeriodicPeriod = int.MinValue;
    private double _prevSteer;
    private double _filteredVelocityNormPerSec;
    private long _prevTickMs;
    private long _lastKeepAliveMs;
    private long _lastLockRefreshMs;

    public readonly record struct EndStopResult(double WallTorque, double WallEngagement, double WallDamper, bool IsLocked);

    public bool IsSupported { get; }
    public string Status { get; private set; }

    public WheelEffects(Joystick joystick, bool exclusive)
    {
        _joystick = joystick;
        _axes = Array.Empty<int>();
        _directions = Array.Empty<int>();

        if (!exclusive)
        {
            Status = "FFB indisponível (sem modo exclusivo)";
            return;
        }

        try
        {
            if ((joystick.Capabilities.Flags & DeviceFlags.ForceFeedback) == 0)
            {
                Status = "Dispositivo não reporta Force Feedback (se for Kalkan G500, mude para modo PC PID 2355)";
                return;
            }

            var actuators = joystick.GetObjects()
                .Where(o => (o.ObjectId.Flags & DeviceObjectTypeFlags.ForceFeedbackActuator) != 0)
                .ToList();
            if (actuators.Count == 0)
            {
                Status = "Nenhum atuador de FFB encontrado";
                return;
            }

            foreach (var fx in joystick.GetEffects())
                _supportedEffects.Add(fx.Guid);

            try { joystick.SendForceFeedbackCommand(ForceFeedbackCommand.Reset); } catch (SharpDXException) { }
            try { joystick.SendForceFeedbackCommand(ForceFeedbackCommand.SetActuatorsOn); } catch (SharpDXException) { }

            var steerActuator = actuators.FirstOrDefault(o =>
                    o.ObjectType == ObjectGuid.XAxis || o.Usage == 0x30)
                ?? actuators[0];
            _axes = new[] { (int)steerActuator.ObjectId };
            _directions = new[] { 1 };
            IsSupported = true;
            Status = $"FFB ativo ({_supportedEffects.Count} efeitos)";
        }
        catch (SharpDXException ex)
        {
            Status = $"Erro ao consultar FFB: {ex.ResultCode}";
        }
    }

    /// <summary>Updates hardware FFB from unified telemetry + hard/soft-lock end-stop and returns enriched telemetry.</summary>
    public FfbTelemetry Update(
        in FfbTelemetry ffb,
        double normalizedSteer,
        SteeringSettings steerSettings,
        EffectsSettings fx,
        double? effectiveAngleOverride = null)
    {
        double master = Math.Clamp(fx.MasterFfbGain, 0, 1);
        long nowMs = Environment.TickCount64;
        double dt = _prevTickMs > 0 ? Math.Clamp((nowMs - _prevTickMs) / 1000.0, 0.001, 0.25) : 0.016;
        double rawVel = (normalizedSteer - _prevSteer) / dt;
        double alpha = dt / (0.012 + dt);
        _filteredVelocityNormPerSec += alpha * (rawVel - _filteredVelocityNormPerSec);
        double steerVelocity = _filteredVelocityNormPerSec;
        _prevSteer = normalizedSteer;
        _prevTickMs = nowMs;

        double activeEffAngle = Math.Clamp(
            effectiveAngleOverride ?? steerSettings.EffectiveAngleDegrees,
            90,
            Math.Max(90, steerSettings.WheelRotationDegrees));

        // Compute priority Hard/Firm/Soft-Lock end-stop force against the physical wheel limit.
        var endStop = ComputeEndStop(normalizedSteer, steerVelocity, steerSettings, fx, activeEffAngle);

        // Spring: max of game-requested spring and user baseline centering spring
        double springStrength = Math.Max(ffb.SpringForce * master, fx.SpringEnabled ? fx.SpringStrength * master : 0);
        double springTorque = -normalizedSteer * springStrength;

        // Damper & Friction
        double damperStrength = ffb.DamperForce * fx.DamperGain * master;
        double damperTorque = -Math.Clamp(steerVelocity * 0.18, -1.0, 1.0) * damperStrength;

        double frictionStrength = ffb.FrictionForce * fx.FrictionGain * master;
        double frictionTorque = Math.Abs(steerVelocity) > 0.02
            ? -Math.Sign(steerVelocity) * frictionStrength * 0.35
            : 0;

        // Periodic / Rumble oscillation synthesis + dynamic cornering load when game sends Xbox rumble
        double periodicOsc = 0;
        double rumbleAlignTorque = 0;
        if (ffb.PeriodicMagnitude > 0.005)
        {
            double periodSec = Math.Clamp(ffb.PeriodicPeriodMs, 10, 500) / 1000.0;
            double phase = (nowMs / 1000.0 / periodSec) * 2.0 * Math.PI;
            periodicOsc = Math.Sin(phase) * ffb.PeriodicMagnitude * master;
        }
        else if (fx.RumbleEnabled && (ffb.RumbleLarge > 0 || ffb.RumbleSmall > 0))
        {
            double rumbleAmp = (ffb.RumbleLarge * 0.7 + ffb.RumbleSmall * 0.3) / 255.0 * Math.Clamp(fx.RumbleGain, 0, 1);
            double freqHz = ffb.RumbleLarge >= ffb.RumbleSmall ? 18.0 : 32.0;
            periodicOsc = Math.Sin(nowMs / 1000.0 * freqHz * 2.0 * Math.PI) * rumbleAmp * master;
            rumbleAlignTorque = -normalizedSteer * rumbleAmp * 0.35 * master;
        }

        // Unified ConstantForce synthesis with optional MinForceBoost and priority end-stop override.
        double normalTorque = (ffb.ConstantForce * fx.ConstantGain * master)
            + (springTorque * 0.40)
            + rumbleAlignTorque
            + (damperTorque * 0.45)
            + frictionTorque
            + (periodicOsc * 0.55);

        if (fx.MinForceBoost > 0.001 && Math.Abs(normalTorque) > 0.015)
        {
            double boost = Math.Clamp(fx.MinForceBoost, 0, 0.25);
            normalTorque = Math.Sign(normalTorque) * Math.Clamp(boost + Math.Abs(normalTorque) * (1.0 - boost), 0, 1.0);
        }

        double totalConst;
        if (endStop.WallEngagement > 0)
        {
            double wallDir = Math.Sign(endStop.WallTorque);
            if (wallDir != 0 && Math.Sign(normalTorque) == -wallDir)
                normalTorque *= 1.0 - endStop.WallEngagement;
            else
                normalTorque *= 1.0 - 0.5 * endStop.WallEngagement;

            // End-stop runs at full SoftLockStrength, independent of MasterFfbGain.
            totalConst = Math.Clamp(normalTorque + endStop.WallTorque, -1.0, 1.0);
        }
        else
        {
            totalConst = Math.Clamp(normalTorque, -1.0, 1.0);
        }

        double hwDamper = Math.Max(damperStrength, endStop.WallDamper);

        if (IsSupported)
        {
            try
            {
                bool forceRefresh = nowMs - _lastKeepAliveMs >= 250;
                if (forceRefresh)
                    _lastKeepAliveMs = nowMs;

                bool lockRefresh = endStop.IsLocked && nowMs - _lastLockRefreshMs >= 40;
                if (lockRefresh)
                    _lastLockRefreshMs = nowMs;

                // Kalkan G500 (11FF:2355) H-bridge pulls Right (+X) on negative ConstantForce.Magnitude;
                // standard DirectInput wheels (Logitech/Thrustmaster/PXN/etc.) use positive Magnitude -> +X (InvertFfb=false).
                double signedConst = fx.InvertFfb ? -totalConst : totalConst;
                UpdateConstant((int)Math.Round(signedConst * DiMax), forceRefresh || lockRefresh);

                UpdateCondition(ref _spring, ref _lastSpring, EffectGuid.Spring,
                    (int)Math.Round(Math.Clamp(springStrength * 0.65, 0, 1) * DiMax), forceRefresh);

                UpdateCondition(ref _damper, ref _lastDamper, EffectGuid.Damper,
                    (int)Math.Round(Math.Clamp(hwDamper, 0, 1) * DiMax), forceRefresh || lockRefresh);

                UpdateCondition(ref _friction, ref _lastFriction, EffectGuid.Friction,
                    (int)Math.Round(Math.Clamp(frictionStrength, 0, 1) * DiMax), forceRefresh);

                if (endStop.WallEngagement > 0.7)
                {
                    UpdatePeriodic(_periodicGuid, 0, 50_000, false);
                }
                else if (ffb.PeriodicMagnitude > 0.005)
                {
                    int mag = (int)Math.Round(Math.Clamp(ffb.PeriodicMagnitude * master, 0, 1) * DiMax);
                    int periodUs = Math.Clamp(ffb.PeriodicPeriodMs, 5, 500) * 1000;
                    UpdatePeriodic(MapPeriodicGuid(ffb.PeriodicType), mag, periodUs, forceRefresh);
                }
                else if (fx.RumbleEnabled && (ffb.RumbleLarge > 0 || ffb.RumbleSmall > 0))
                {
                    int strongest = Math.Max(ffb.RumbleLarge, ffb.RumbleSmall);
                    int mag = (int)Math.Round(strongest / 255.0 * Math.Clamp(fx.RumbleGain, 0, 1) * DiMax);
                    int periodUs = ffb.RumbleLarge >= ffb.RumbleSmall ? 70_000 : 25_000;
                    UpdatePeriodic(EffectGuid.Sine, mag, periodUs, forceRefresh);
                }
                else
                {
                    UpdatePeriodic(_periodicGuid, 0, 50_000, false);
                }
            }
            catch (SharpDXException ex)
            {
                Status = $"Erro de FFB: {ex.ResultCode}";
            }
        }

        return ffb with
        {
            SpringForce = springStrength,
            DamperForce = hwDamper,
            FrictionForce = frictionStrength,
            SoftLockForce = endStop.WallTorque,
            LastAppliedTorque = totalConst,
            ActiveEffectiveAngleDegrees = activeEffAngle,
            IsHardLockEngaged = endStop.IsLocked,
        };
    }

    /// <summary>Backward-compatible rumble-only helper.</summary>
    public void Update(byte largeMotor, byte smallMotor, EffectsSettings s)
    {
        var t = new FfbTelemetry(0, 0, 0, 0, 0, 50, FfbEffectType.None, 0, largeMotor, smallMotor, 0, 0);
        Update(t, 0, new SteeringSettings(), s);
    }

    public static EndStopResult ComputeEndStop(
        double rawNormalizedSteer,
        double velocityNormPerSec,
        SteeringSettings s,
        EffectsSettings fx,
        double? effectiveAngleOverride = null)
    {
        if (!s.SoftLockEnabled || s.LockMode == RotationLockMode.Off || fx.SoftLockStrength <= 0.01)
            return default;

        double wheelRot = Math.Max(90, s.WheelRotationDegrees);
        double effRot = Math.Clamp(effectiveAngleOverride ?? s.EffectiveAngleDegrees, 90, wheelRot);
        if (effRot >= wheelRot - 2)
            return default;

        double halfWheelDeg = wheelRot * 0.5;
        double halfLimitDeg = effRot * 0.5;
        double currentDeg = rawNormalizedSteer * halfWheelDeg;
        double absDeg = Math.Abs(currentDeg);
        double velocityDegPerSec = velocityNormPerSec * halfWheelDeg;
        double sign = currentDeg >= 0 ? 1.0 : -1.0;
        double outwardVel = sign * velocityDegPerSec;
        double strength = Math.Clamp(fx.SoftLockStrength, 0, 1);

        var (wallWidth, cushion, exp, outBrake, rebDamp, damperBoost) = s.LockMode switch
        {
            RotationLockMode.Hard => (4.5, 2.0, 0.65, 0.65, 0.50, 0.85),
            RotationLockMode.Firm => (12.0, 2.0, 0.75, 0.45, 0.40, 0.55),
            _ => (28.0, 0.0, 1.0, 0.25, 0.25, 0.30), // Soft
        };

        double overDeg = absDeg - halfLimitDeg;
        if (overDeg > 0)
        {
            double penetration = Math.Clamp(overDeg / wallWidth, 0, 1);
            double baseSpring = Math.Pow(penetration, exp);
            double velTerm = outwardVel > 0
                ? Math.Clamp(outwardVel / 200.0, 0, outBrake)
                : -Math.Clamp((-outwardVel) / 260.0, 0, rebDamp) * (1.0 - 0.35 * penetration);
            double mag = Math.Clamp((baseSpring + velTerm) * strength, 0, 1);
            double engagement = Math.Clamp(baseSpring * 1.4, 0, 1);
            return new EndStopResult(-sign * mag, engagement, engagement * damperBoost, IsLocked: true);
        }

        if (cushion > 0 && absDeg > halfLimitDeg - cushion && outwardVel > 70.0)
        {
            double cushionFrac = Math.Clamp((absDeg - (halfLimitDeg - cushion)) / cushion, 0, 1);
            double velBrake = Math.Clamp((outwardVel - 70.0) / 260.0, 0, 0.85) * cushionFrac * strength;
            return new EndStopResult(-sign * velBrake, Math.Clamp(cushionFrac * 0.65, 0, 0.65), cushionFrac * damperBoost * 0.7, IsLocked: false);
        }

        return default;
    }

    public static double ComputeSoftLockForce(double rawNormalizedSteer, SteeringSettings s, EffectsSettings fx) =>
        ComputeEndStop(rawNormalizedSteer, 0, s, fx).WallTorque;

    private void UpdateConstant(int magnitude, bool forceRefresh = false)
    {
        if (!_supportedEffects.Contains(EffectGuid.ConstantForce))
            return;

        magnitude = Math.Clamp(magnitude / 20 * 20, -DiMax, DiMax);
        if (magnitude == _lastConstant && (!forceRefresh || magnitude == 0))
            return;

        var cf = new ConstantForce { Magnitude = magnitude };
        if (_constant is null)
        {
            if (magnitude == 0)
                return;
            _constant = new Effect(_joystick, EffectGuid.ConstantForce, CreateParameters(cf));
            _constant.Start(1);
        }
        else
        {
            _constant.SetParameters(CreateParameters(cf), EffectParameterFlags.TypeSpecificParameters | EffectParameterFlags.Start);
        }
        _lastConstant = magnitude;
    }

    private void UpdateCondition(ref Effect? effect, ref int lastCoeff, Guid guid, int coeff, bool forceRefresh = false)
    {
        if (!_supportedEffects.Contains(guid))
            return;

        coeff = Math.Clamp(coeff / 100 * 100, 0, DiMax);
        if (coeff == lastCoeff && (!forceRefresh || coeff == 0))
            return;

        var condition = new ConditionSet
        {
            Conditions = new[]
            {
                new Condition
                {
                    Offset = 0,
                    PositiveCoefficient = coeff,
                    NegativeCoefficient = coeff,
                    PositiveSaturation = DiMax,
                    NegativeSaturation = DiMax,
                    DeadBand = 0,
                },
            },
        };

        if (effect is null)
        {
            if (coeff <= 0)
                return;
            effect = new Effect(_joystick, guid, CreateParameters(condition));
            effect.Start(1);
        }
        else
        {
            effect.SetParameters(CreateParameters(condition), EffectParameterFlags.TypeSpecificParameters | EffectParameterFlags.Start);
        }
        lastCoeff = coeff;
    }

    private void UpdatePeriodic(Guid guid, int magnitude, int periodUs, bool forceRefresh = false)
    {
        if (!_supportedEffects.Contains(guid))
            guid = EffectGuid.Sine;
        if (!_supportedEffects.Contains(guid))
            return;

        magnitude = Math.Clamp(magnitude / 100 * 100, 0, DiMax);
        if (guid == _periodicGuid && magnitude == _lastPeriodicMag && periodUs == _lastPeriodicPeriod && (!forceRefresh || magnitude == 0))
            return;

        if (_periodic is not null && guid != _periodicGuid)
        {
            try { _periodic.Stop(); } catch (SharpDXException) { }
            _periodic.Dispose();
            _periodic = null;
        }
        _periodicGuid = guid;

        var force = new PeriodicForce { Magnitude = magnitude, Offset = 0, Phase = 0, Period = periodUs };
        if (_periodic is null)
        {
            if (magnitude == 0)
                return;
            _periodic = new Effect(_joystick, guid, CreateParameters(force));
            _periodic.Start(1);
        }
        else
        {
            _periodic.SetParameters(CreateParameters(force), EffectParameterFlags.TypeSpecificParameters | EffectParameterFlags.Start);
        }
        _lastPeriodicMag = magnitude;
        _lastPeriodicPeriod = periodUs;
    }

    private static Guid MapPeriodicGuid(FfbEffectType t) => t switch
    {
        FfbEffectType.Square => EffectGuid.Square,
        FfbEffectType.Triangle => EffectGuid.Triangle,
        FfbEffectType.SawtoothUp => EffectGuid.SawtoothUp,
        FfbEffectType.SawtoothDown => EffectGuid.SawtoothDown,
        _ => EffectGuid.Sine,
    };

    private EffectParameters CreateParameters(TypeSpecificParameters specific)
    {
        var p = new EffectParameters
        {
            Flags = EffectFlags.Cartesian | EffectFlags.ObjectIds,
            Duration = Infinite,
            SamplePeriod = 0,
            Gain = DiMax,
            TriggerButton = -1,
            TriggerRepeatInterval = 0,
            StartDelay = 0,
            Parameters = specific,
        };
        p.SetAxes(_axes, _directions);
        return p;
    }

    public void StopAll()
    {
        StopOne(_constant);
        StopOne(_spring);
        StopOne(_damper);
        StopOne(_friction);
        StopOne(_periodic);
    }

    private static void StopOne(Effect? e)
    {
        try { e?.Stop(); } catch (SharpDXException) { }
    }

    public void Dispose()
    {
        StopAll();
        _constant?.Dispose();
        _spring?.Dispose();
        _damper?.Dispose();
        _friction?.Dispose();
        _periodic?.Dispose();
        _constant = _spring = _damper = _friction = _periodic = null;
    }
}

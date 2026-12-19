using KalganBridge.Core.Config;

namespace KalganBridge.Core.Mapping;

public readonly record struct ShifterOutput(bool ShiftUp, bool ShiftDown, bool Clutch);

/// <summary>
/// Translates H-shifter positions into sequential up/down pulses, because FH3 in
/// controller mode only understands "shift up" / "shift down".
/// Gear 0 = reverse, 1..MaxGear = forward. Neutral (no gear engaged) produces no action.
/// </summary>
public sealed class HShifterTranslator
{
    private enum Phase { Idle, ClutchLead, Press, Gap }

    private readonly List<bool> _pulses = new(); // true = up, false = down
    private Phase _phase = Phase.Idle;
    private long _phaseUntil;
    private bool _currentPulseUp;
    private int? _lastEngaged;
    private bool _hasObserved;
    private bool _lastResync;

    /// <summary>Gear the game is assumed to be in once all queued pulses are sent.</summary>
    public int CurrentGear { get; private set; } = 1;

    public int PendingPulses => _pulses.Count + (_phase is Phase.Press ? 1 : 0);

    /// <summary>Keeps the internal gear in sync when the driver uses the paddles.</summary>
    public void NotifyExternalShift(bool up, HShifterSettings s)
    {
        CurrentGear = Math.Clamp(CurrentGear + (up ? 1 : -1), 0, s.MaxGear);
    }

    /// <summary>Assumes the game is in <paramref name="gear"/> without sending pulses.</summary>
    public void SetAssumedGear(int gear) => CurrentGear = gear;

    public ShifterOutput Update(int? engagedGear, bool resyncPressed, long nowMs, HShifterSettings s, bool physicalClutchHeld = false)
    {
        if (!s.Enabled)
        {
            Reset();
            return default;
        }

        if (resyncPressed && !_lastResync)
            QueueResync(engagedGear, s);
        _lastResync = resyncPressed;

        if (!_hasObserved || engagedGear != _lastEngaged)
        {
            _hasObserved = true;
            _lastEngaged = engagedGear;
            if (engagedGear is int target)
                QueueShiftTo(target, s);
        }

        return Step(nowMs, s, physicalClutchHeld);
    }

    private void QueueResync(int? engagedGear, HShifterSettings s)
    {
        _pulses.Clear();
        for (int i = 0; i < s.MaxGear + 1; i++)
            _pulses.Add(false);
        _pulses.Add(true); // from reverse back to 1st
        CurrentGear = 1;
        if (engagedGear is int target)
            QueueShiftTo(target, s);
    }

    private void QueueShiftTo(int target, HShifterSettings s)
    {
        target = Math.Clamp(target, 0, s.MaxGear);
        int diff = target - CurrentGear;
        bool up = diff > 0;
        for (int i = 0; i < Math.Abs(diff); i++)
        {
            if (_pulses.Count > 0 && _pulses[^1] != up)
                _pulses.RemoveAt(_pulses.Count - 1);
            else
                _pulses.Add(up);
        }
        CurrentGear = target;
    }

    private ShifterOutput Step(long now, HShifterSettings s, bool physicalClutchHeld)
    {
        // Advance through expired phases (loop handles zero-length lead/gap).
        while (true)
        {
            switch (_phase)
            {
                case Phase.Idle:
                    if (_pulses.Count == 0)
                        return default;
                    if (s.AutoClutch && s.AutoClutchLeadMs > 0 && !physicalClutchHeld)
                        Enter(Phase.ClutchLead, now, s.AutoClutchLeadMs);
                    else
                        StartPress(now, s);
                    continue;

                case Phase.ClutchLead:
                    if (now < _phaseUntil)
                        return new ShifterOutput(false, false, true);
                    StartPress(now, s);
                    continue;

                case Phase.Press:
                    if (now < _phaseUntil)
                        return new ShifterOutput(_currentPulseUp, !_currentPulseUp, s.AutoClutch);
                    Enter(Phase.Gap, now, s.GapMs);
                    continue;

                case Phase.Gap:
                    if (now < _phaseUntil)
                        return new ShifterOutput(false, false, s.AutoClutch && _pulses.Count > 0);
                    if (_pulses.Count > 0)
                        StartPress(now, s);
                    else
                        _phase = Phase.Idle;
                    if (_phase == Phase.Idle)
                        return default;
                    continue;
            }
        }
    }

    private void StartPress(long now, HShifterSettings s)
    {
        _currentPulseUp = _pulses[0];
        _pulses.RemoveAt(0);
        Enter(Phase.Press, now, Math.Max(1, s.PulseMs));
    }

    private void Enter(Phase phase, long now, int durationMs)
    {
        _phase = phase;
        _phaseUntil = now + Math.Max(0, durationMs);
    }

    private void Reset()
    {
        _pulses.Clear();
        _phase = Phase.Idle;
        _hasObserved = false;
        _lastEngaged = null;
    }
}

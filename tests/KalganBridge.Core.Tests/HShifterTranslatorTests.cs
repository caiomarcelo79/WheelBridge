using KalganBridge.Core.Config;
using KalganBridge.Core.Mapping;

namespace KalganBridge.Core.Tests;

public class HShifterTranslatorTests
{
    private static HShifterSettings Settings(bool autoClutch = false) => new()
    {
        Enabled = true,
        PulseMs = 50,
        GapMs = 50,
        AutoClutch = autoClutch,
        AutoClutchLeadMs = 30,
        MaxGear = 6,
    };

    /// <summary>Runs the translator in 1 ms steps and counts rising edges of up/down.</summary>
    private static (int ups, int downs, bool clutchSeen, long endMs) Run(
        HShifterTranslator t, HShifterSettings s, int? gear, long startMs, int durationMs, bool resync = false)
    {
        int ups = 0, downs = 0;
        bool lastUp = false, lastDown = false, clutchSeen = false;
        for (long now = startMs; now < startMs + durationMs; now++)
        {
            var o = t.Update(gear, resync && now == startMs, now, s);
            if (o.ShiftUp && !lastUp) ups++;
            if (o.ShiftDown && !lastDown) downs++;
            if (o.Clutch) clutchSeen = true;
            Assert.False(o.ShiftUp && o.ShiftDown);
            lastUp = o.ShiftUp;
            lastDown = o.ShiftDown;
        }
        return (ups, downs, clutchSeen, startMs + durationMs);
    }

    [Fact]
    public void Second_to_fourth_sends_two_upshifts()
    {
        var s = Settings();
        var t = new HShifterTranslator();
        var r = Run(t, s, gear: 2, startMs: 0, durationMs: 500);
        Assert.Equal((1, 0), (r.ups, r.downs)); // 1 → 2

        r = Run(t, s, gear: 4, startMs: r.endMs, durationMs: 500);
        Assert.Equal((2, 0), (r.ups, r.downs));
        Assert.Equal(4, t.CurrentGear);
    }

    [Fact]
    public void Downshift_and_reverse()
    {
        var s = Settings();
        var t = new HShifterTranslator();
        t.SetAssumedGear(3);
        var r = Run(t, s, gear: 0, startMs: 0, durationMs: 1000);
        Assert.Equal((0, 3), (r.ups, r.downs));
        Assert.Equal(0, t.CurrentGear);
    }

    [Fact]
    public void Neutral_produces_no_action()
    {
        var s = Settings();
        var t = new HShifterTranslator();
        Run(t, s, gear: 3, startMs: 0, durationMs: 500);
        var r = Run(t, s, gear: null, startMs: 500, durationMs: 500);
        Assert.Equal((0, 0), (r.ups, r.downs));
        Assert.Equal(3, t.CurrentGear);

        r = Run(t, s, gear: 3, startMs: 1000, durationMs: 500); // back into same gear
        Assert.Equal((0, 0), (r.ups, r.downs));
    }

    [Fact]
    public void Paddle_shift_keeps_translator_in_sync()
    {
        var s = Settings();
        var t = new HShifterTranslator();
        Run(t, s, gear: 2, startMs: 0, durationMs: 300);
        t.NotifyExternalShift(up: true, s); // game now in 3rd
        var r = Run(t, s, gear: 4, startMs: 300, durationMs: 500);
        Assert.Equal((1, 0), (r.ups, r.downs));
    }

    [Fact]
    public void Resync_sends_full_down_sequence_then_up_to_engaged_gear()
    {
        var s = Settings();
        var t = new HShifterTranslator();
        Run(t, s, gear: null, startMs: 0, durationMs: 10);
        var r = Run(t, s, gear: null, startMs: 10, durationMs: 3000, resync: true);
        Assert.Equal(s.MaxGear + 1, r.downs);
        Assert.Equal(1, r.ups);
        Assert.Equal(1, t.CurrentGear);
    }

    [Fact]
    public void Auto_clutch_is_held_during_shift()
    {
        var s = Settings(autoClutch: true);
        var t = new HShifterTranslator();
        var r = Run(t, s, gear: 2, startMs: 0, durationMs: 500);
        Assert.True(r.clutchSeen);

        // First output is clutch-only lead, without shift.
        var t2 = new HShifterTranslator();
        var o = t2.Update(2, false, 0, s);
        Assert.True(o.Clutch);
        Assert.False(o.ShiftUp);
    }

    [Fact]
    public void Disabled_translator_does_nothing()
    {
        var s = Settings();
        s.Enabled = false;
        var t = new HShifterTranslator();
        var r = Run(t, s, gear: 5, startMs: 0, durationMs: 500);
        Assert.Equal((0, 0), (r.ups, r.downs));
    }

    [Fact]
    public void Physical_clutch_held_skips_auto_clutch_lead_delay()
    {
        var s = Settings(autoClutch: true);
        var t = new HShifterTranslator();
        var o = t.Update(2, false, 0, s, physicalClutchHeld: true);
        Assert.True(o.ShiftUp);
    }

    [Fact]
    public void Rapid_reversal_cancels_unstarted_opposite_pulse()
    {
        var s = Settings(autoClutch: true);
        var t = new HShifterTranslator();

        // Enter 2nd during ClutchLead (1->2 queued) then quickly return to 1st before pulse starts
        var o0 = t.Update(2, false, 0, s);
        Assert.False(o0.ShiftUp);
        var o1 = t.Update(1, false, 5, s);
        Assert.Equal(0, t.PendingPulses);
        Assert.Equal(1, t.CurrentGear);
        Assert.False(o1.ShiftUp);
        Assert.False(o1.ShiftDown);
    }
}

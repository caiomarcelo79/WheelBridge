using KalganBridge.Core.Config;
using KalganBridge.Core.Input;
using KalganBridge.Core.Output;

namespace KalganBridge.Core.Wizard;

public enum WizardStepKind
{
    /// <summary>User leaves everything at rest and confirms.</summary>
    Baseline,
    /// <summary>User holds an axis at an extreme and confirms.</summary>
    Axis,
    /// <summary>Advances automatically when a new button is pressed.</summary>
    Button,
}

public enum WizardTarget
{
    Baseline,
    SteerLeft,
    SteerRight,
    Throttle,
    Brake,
    Clutch,
    PaddleUp,
    PaddleDown,
    Gear,
    Resync,
    XboxButton,
}

public sealed record WizardStep(
    WizardStepKind Kind,
    WizardTarget Target,
    string Prompt,
    bool Skippable,
    int Gear = 0,
    XboxButtons Xbox = XboxButtons.None);

/// <summary>
/// Guided calibration: detects which physical axis/button the user moves for each function
/// and writes the result into a <see cref="BridgeProfile"/>.
/// </summary>
public sealed class MappingWizard
{
    /// <summary>Minimum axis movement (fraction of full range) to accept a detection.</summary>
    public const double MinAxisMovement = 0.15;

    private readonly BridgeProfile _profile;
    private readonly List<WizardStep> _steps;
    private readonly List<ButtonBinding> _buttons = new();
    private readonly List<WheelButtonBinding> _logicalButtons = new();
    private readonly List<GearBinding> _gears = new();
    /// <summary>Tracks already assigned axis directions: 0 = both directions reserved (steering), -1 = negative from baseline, +1 = positive from baseline.</summary>
    private readonly Dictionary<AxisId, int> _usedAxisDirections = new();
    private RawInputState? _baseline;
    private bool[] _stepEntryButtons = new bool[RawInputState.ButtonCount];
    private bool _entrySnapshotPending = true;
    private int _index;

    public MappingWizard(BridgeProfile profile)
    {
        _profile = profile;
        foreach (var b in profile.Buttons)
            _buttons.Add(new ButtonBinding { PhysicalButton = b.PhysicalButton, Target = b.Target });
        foreach (var lb in profile.LogicalButtons)
            _logicalButtons.Add(new WheelButtonBinding { PhysicalButton = lb.PhysicalButton, Target = lb.Target });
        foreach (var g in profile.HShifter.Gears)
            _gears.Add(new GearBinding { Gear = g.Gear, Button = g.Button });
        _steps = BuildSteps();
    }

    public IReadOnlyList<WizardStep> Steps => _steps;
    public int Index => _index;
    public bool IsFinished => _index >= _steps.Count;
    public WizardStep? Current => IsFinished ? null : _steps[_index];
    public string? LastMessage { get; private set; }

    /// <summary>Feed live input. Returns true if the wizard advanced.</summary>
    public bool Update(RawInputState input)
    {
        if (IsFinished)
            return false;

        if (_entrySnapshotPending)
        {
            Array.Copy(input.Buttons, _stepEntryButtons, _stepEntryButtons.Length);
            _entrySnapshotPending = false;
            return false;
        }

        var step = _steps[_index];
        if (step.Kind != WizardStepKind.Button)
            return false;

        int button = FindNewButton(input);
        if (button < 0)
            return false;

        ApplyButton(step, button);
        Advance($"Botão {button} atribuído.");
        return true;
    }

    /// <summary>Confirms a Baseline/Axis step using the current input. Returns false with a message on failure.</summary>
    public bool Confirm(RawInputState input)
    {
        if (IsFinished)
            return false;

        var step = _steps[_index];
        switch (step.Kind)
        {
            case WizardStepKind.Baseline:
                _baseline = input.Clone();
                Advance("Posição de repouso registrada.");
                return true;

            case WizardStepKind.Axis:
                return ConfirmAxis(step, input);

            default:
                LastMessage = "Pressione o botão desejado no volante (ou clique em Pular).";
                return false;
        }
    }

    public void Skip()
    {
        if (IsFinished)
            return;
        var step = _steps[_index];
        if (!step.Skippable)
        {
            LastMessage = "Este passo é obrigatório.";
            return;
        }
        if (step.Target == WizardTarget.Clutch)
            _profile.Clutch.Enabled = false;
        Advance("Passo pulado.");
    }

    private bool ConfirmAxis(WizardStep step, RawInputState input)
    {
        if (_baseline is null)
            return false;

        if (step.Target == WizardTarget.SteerRight)
        {
            var axis = _profile.Steering.Axis.Axis;
            if (Movement(axis, input) < MinAxisMovement)
            {
                LastMessage = "Não detectei o volante girando para a direita. Gire até o batente.";
                return false;
            }
            _profile.Steering.Axis.Right = input.GetAxis(axis);
            Advance("Direita registrada.");
            return true;
        }

        var best = FindMovedAxis(input);
        if (best is null)
        {
            LastMessage = "Não detectei movimento suficiente. Leve até o fim e segure.";
            return false;
        }

        var id = best.Value;
        int baseValue = _baseline.GetAxis(id);
        int value = input.GetAxis(id);
        int moveDir = Math.Sign(value - baseValue);

        switch (step.Target)
        {
            case WizardTarget.SteerLeft:
                _profile.Steering.Axis = new SteeringAxisBinding { Axis = id, Center = baseValue, Left = value };
                _usedAxisDirections[id] = 0; // Reserve both steering directions
                break;
            case WizardTarget.Throttle:
                _profile.Throttle.Axis = new PedalAxisBinding { Axis = id, Released = baseValue, Pressed = value };
                _profile.Throttle.Enabled = true;
                RecordAxisDirection(id, moveDir);
                break;
            case WizardTarget.Brake:
                _profile.Brake.Axis = new PedalAxisBinding { Axis = id, Released = baseValue, Pressed = value };
                _profile.Brake.Enabled = true;
                RecordAxisDirection(id, moveDir);
                break;
            case WizardTarget.Clutch:
                _profile.Clutch.Axis = new PedalAxisBinding { Axis = id, Released = baseValue, Pressed = value };
                _profile.Clutch.Enabled = true;
                RecordAxisDirection(id, moveDir);
                break;
        }

        Advance($"Eixo {id} atribuído.");
        return true;
    }

    private void RecordAxisDirection(AxisId id, int dir)
    {
        if (!_usedAxisDirections.TryGetValue(id, out int existing))
            _usedAxisDirections[id] = dir;
        else if (existing != dir)
            _usedAxisDirections[id] = 0; // Both directions now consumed (e.g. combined pedal axis)
    }

    private double Movement(AxisId axis, RawInputState input) =>
        Math.Abs(input.GetAxis(axis) - _baseline!.GetAxis(axis)) / (double)RawInputState.AxisMax;

    private AxisId? FindMovedAxis(RawInputState input)
    {
        AxisId? best = null;
        double bestMove = MinAxisMovement;
        foreach (AxisId axis in Enum.GetValues<AxisId>())
        {
            int delta = input.GetAxis(axis) - _baseline!.GetAxis(axis);
            int dir = Math.Sign(delta);
            if (_usedAxisDirections.TryGetValue(axis, out int usedDir) && (usedDir == 0 || usedDir == dir))
                continue;
            double move = Math.Abs(delta) / (double)RawInputState.AxisMax;
            if (move >= bestMove)
            {
                bestMove = move;
                best = axis;
            }
        }
        return best;
    }

    private int FindNewButton(RawInputState input)
    {
        for (int i = 0; i < input.Buttons.Length; i++)
        {
            if (input.Buttons[i] && !_stepEntryButtons[i])
                return i;
        }
        // Keep entry snapshot in sync with released buttons so press-release-press works.
        for (int i = 0; i < input.Buttons.Length; i++)
        {
            if (!input.Buttons[i])
                _stepEntryButtons[i] = false;
        }
        return -1;
    }

    private void ApplyButton(WizardStep step, int button)
    {
        switch (step.Target)
        {
            case WizardTarget.PaddleUp:
                _profile.Paddles.ShiftUpButton = button;
                break;
            case WizardTarget.PaddleDown:
                _profile.Paddles.ShiftDownButton = button;
                break;
            case WizardTarget.Gear:
                _gears.RemoveAll(g => g.Gear == step.Gear);
                _gears.Add(new GearBinding { Gear = step.Gear, Button = button });
                break;
            case WizardTarget.Resync:
                _profile.HShifter.ResyncButton = button;
                break;
            case WizardTarget.XboxButton:
                _buttons.RemoveAll(b => b.Target == step.Xbox);
                _buttons.Add(new ButtonBinding { PhysicalButton = button, Target = step.Xbox });
                var logicalTarget = Mapping.UniversalMapper.XboxToLogical(step.Xbox);
                if (logicalTarget != WheelLogicalButtons.None)
                {
                    _logicalButtons.RemoveAll(lb => lb.Target == logicalTarget);
                    _logicalButtons.Add(new WheelButtonBinding { PhysicalButton = button, Target = logicalTarget });
                }
                break;
        }
    }

    private void Advance(string message)
    {
        LastMessage = message;
        _index++;
        _entrySnapshotPending = true;
        if (IsFinished)
            Finish();
    }

    private void Finish()
    {
        _profile.Buttons = _buttons.ToList();
        if (_logicalButtons.Count > 0)
        {
            _profile.LogicalButtons = _logicalButtons.ToList();
        }
        else
        {
            _profile.LogicalButtons = _buttons
                .Select(b => new WheelButtonBinding
                {
                    PhysicalButton = b.PhysicalButton,
                    Target = Mapping.UniversalMapper.XboxToLogical(b.Target),
                })
                .ToList();
        }
        _profile.HShifter.Gears = _gears.OrderBy(g => g.Gear).ToList();
        _profile.HShifter.Enabled = _gears.Count > 0;
        if (_gears.Count > 0)
            _profile.HShifter.MaxGear = Math.Max(1, _gears.Max(g => g.Gear));
        LastMessage = "Mapeamento concluído! Salve o perfil.";
    }

    private static List<WizardStep> BuildSteps()
    {
        var steps = new List<WizardStep>
        {
            new(WizardStepKind.Baseline, WizardTarget.Baseline,
                "Deixe o volante CENTRALIZADO, solte todos os pedais e deixe o câmbio em NEUTRO. Depois clique em Confirmar.", false),
            new(WizardStepKind.Axis, WizardTarget.SteerLeft,
                "Gire o volante TODO para a ESQUERDA, segure e clique em Confirmar.", false),
            new(WizardStepKind.Axis, WizardTarget.SteerRight,
                "Gire o volante TODO para a DIREITA, segure e clique em Confirmar.", false),
            new(WizardStepKind.Axis, WizardTarget.Throttle,
                "Pise o ACELERADOR até o fim, segure e clique em Confirmar.", false),
            new(WizardStepKind.Axis, WizardTarget.Brake,
                "Pise o FREIO até o fim, segure e clique em Confirmar.", false),
            new(WizardStepKind.Axis, WizardTarget.Clutch,
                "Pise a EMBREAGEM até o fim, segure e clique em Confirmar.", true),
            new(WizardStepKind.Button, WizardTarget.PaddleUp,
                "Puxe a borboleta de SUBIR marcha.", true),
            new(WizardStepKind.Button, WizardTarget.PaddleDown,
                "Puxe a borboleta de DESCER marcha.", true),
        };

        for (int gear = 1; gear <= 7; gear++)
        {
            steps.Add(new(WizardStepKind.Button, WizardTarget.Gear,
                $"Câmbio H: engate a {gear}ª marcha (Pular se não existir).", true, Gear: gear));
        }
        steps.Add(new(WizardStepKind.Button, WizardTarget.Gear,
            "Câmbio H: engate a RÉ (Pular se não existir).", true, Gear: 0));

        steps.Add(new(WizardStepKind.Button, WizardTarget.Resync,
            "Botão para RESSINCRONIZAR o câmbio H (usar com o carro parado).", true));

        (XboxButtons button, string label)[] xbox =
        {
            (XboxButtons.A, "A / ✕ Cross (ação principal / freio de mão)"),
            (XboxButtons.B, "B / ◯ Circle (voltar)"),
            (XboxButtons.X, "X / ▢ Square"),
            (XboxButtons.Y, "Y / △ Triangle (rewind / câmera)"),
            (XboxButtons.Start, "Start / Options (pausa/menu)"),
            (XboxButtons.Back, "Back / Share (mapa/telemetria)"),
            (XboxButtons.LeftShoulder, "LB / L2"),
            (XboxButtons.RightShoulder, "RB / R2"),
            (XboxButtons.LeftThumb, "LS / L3"),
            (XboxButtons.RightThumb, "RS / R3"),
            (XboxButtons.Guide, "PS / Guia"),
        };
        foreach (var (button, label) in xbox)
        {
            steps.Add(new(WizardStepKind.Button, WizardTarget.XboxButton,
                $"Pressione o botão do volante que será o {label}.", true, Xbox: button));
        }

        return steps;
    }
}

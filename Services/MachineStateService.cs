using TuringMachineVisualizer.Core;

namespace TuringMachineVisualizer.Services;

/// <summary>
/// Scoped singleton that carries the currently-active machine definition and
/// input string across pages.  Rules.razor writes here; Home.razor reads.
/// </summary>
public sealed class MachineStateService
{
    private MachineDefinition _active = Presets.AbbInverter;
    private string _input = Presets.AbbInverter.SampleInput;

    public MachineDefinition ActiveDefinition => _active;
    public string ActiveInput => _input;

    /// <summary>Raised on the UI thread whenever the active machine changes.</summary>
    public event Action? MachineChanged;

    public void Select(MachineDefinition def, string? overrideInput = null)
    {
        _active = def;
        _input  = overrideInput ?? def.SampleInput;
        MachineChanged?.Invoke();
    }
}

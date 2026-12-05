namespace TuringMachineVisualizer.Core;

public sealed record ValidationResult(List<string> Errors, List<string> Warnings);

public static class MachineValidator
{
    public static ValidationResult Validate(MachineDefinition d)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(d.Title))
            errors.Add("Give the machine a title.");
        else if (d.Title.Length > 120)
            errors.Add("The title must be 120 characters or fewer.");

        if (d.Rules.Count == 0)
            errors.Add("Add at least one transition rule.");
        if (d.Rules.Count > 500)
            errors.Add("A machine can have at most 500 rules.");

        foreach (var g in d.Rules.GroupBy(r => (r.State, r.Read)).Where(g => g.Count() > 1))
            errors.Add(
                $"State {g.Key.State} has more than one rule for symbol '{g.Key.Read}'. A deterministic machine needs exactly one."
            );

        if (d.Rules.Count > 0 && !d.Rules.Any(r => r.State == d.InitialState))
            errors.Add(
                $"No rule starts in {d.InitialState}, so the machine can't take its first step."
            );

        if (d.Rules.Count > 0 && !d.Rules.Any(r => r.NextState == d.AcceptState))
            warnings.Add($"No rule leads to {d.AcceptState}, so this machine can never accept.");

        if (d.Rules.Any(r => r.State == d.AcceptState || r.State == d.RejectState))
            warnings.Add("Rules that start in the accept or reject state are never used.");

        return new ValidationResult(errors, warnings);
    }
}

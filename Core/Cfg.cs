using System.Text;

namespace TuringMachineVisualizer.Core;

/// <summary>
/// Context-free grammar. Uppercase letters are nonterminals, everything else is a terminal.
/// The first rule's left side is the start symbol. Write the empty string as ε or eps.
/// </summary>
public sealed class Cfg
{
    public char Start { get; private set; }
    public Dictionary<char, List<string>> Rules { get; } = new();

    private static bool IsNt(char c) => char.IsUpper(c);

    public static Cfg Parse(string text)
    {
        var g = new Cfg();
        var ln = 0;
        foreach (var raw in text.Split('\n'))
        {
            ln++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            var parts = line.Replace("→", "->").Split("->");
            if (parts.Length != 2)
                throw new FormatException($"Line {ln}: write a rule as 'S -> aSb | ε'.");

            var lhs = parts[0].Trim();
            if (lhs.Length != 1 || !IsNt(lhs[0]))
                throw new FormatException(
                    $"Line {ln}: the left side must be a single uppercase letter, not '{lhs}'."
                );

            if (g.Rules.Count == 0)
                g.Start = lhs[0];
            if (!g.Rules.TryGetValue(lhs[0], out var alts))
                g.Rules[lhs[0]] = alts = new List<string>();

            foreach (var alt in parts[1].Split('|'))
            {
                var body = new string(alt.Where(ch => !char.IsWhiteSpace(ch)).ToArray());
                if (body is "ε" or "eps")
                    body = "";
                if (!alts.Contains(body))
                    alts.Add(body);
            }
        }
        if (g.Rules.Count == 0)
            throw new FormatException("Add at least one rule, for example: S -> aSb | ε");
        return g;
    }

    public HashSet<char> Nullable()
    {
        var set = new HashSet<char>();
        bool changed;
        do
        {
            changed = false;
            foreach (var (a, alts) in Rules)
                if (!set.Contains(a) && alts.Any(r => r.All(c => set.Contains(c))))
                {
                    set.Add(a);
                    changed = true;
                }
        } while (changed);
        return set;
    }

    public HashSet<char> Generating()
    {
        var set = new HashSet<char>();
        bool changed;
        do
        {
            changed = false;
            foreach (var (a, alts) in Rules)
                if (!set.Contains(a) && alts.Any(r => r.All(c => !IsNt(c) || set.Contains(c))))
                {
                    set.Add(a);
                    changed = true;
                }
        } while (changed);
        return set;
    }

    /// <summary>Symbols that appear in at least one derivation of a terminal string from the start symbol.</summary>
    public HashSet<char> Useful()
    {
        var gen = Generating();
        var useful = new HashSet<char>();
        if (!gen.Contains(Start))
            return useful;

        var queue = new Queue<char>();
        useful.Add(Start);
        queue.Enqueue(Start);
        while (queue.Count > 0)
            foreach (var body in Rules[queue.Dequeue()])
            {
                if (!body.All(c => !IsNt(c) || gen.Contains(c)))
                    continue; // rule can't finish, so it can't help
                foreach (var c in body)
                    if (IsNt(c) && useful.Add(c))
                        queue.Enqueue(c);
            }
        return useful;
    }

    public string Report()
    {
        var all = Rules
            .Keys.Concat(Rules.Values.SelectMany(v => v).SelectMany(b => b).Where(IsNt))
            .ToHashSet();
        string Fmt(IEnumerable<char> s)
        {
            var l = s.OrderBy(c => c).ToList();
            return l.Count == 0 ? "none" : string.Join(", ", l);
        }

        var useful = Useful();
        var gen = Generating();
        var sb = new StringBuilder();
        sb.AppendLine($"Start symbol: {Start}");
        sb.AppendLine($"Nullable (can derive ε): {Fmt(Nullable())}");
        sb.AppendLine($"Generating (can derive a terminal string): {Fmt(gen)}");
        sb.AppendLine($"Useful (reachable and generating): {Fmt(useful)}");
        sb.AppendLine($"Useless: {Fmt(all.Where(c => !useful.Contains(c)))}");
        if (!gen.Contains(Start))
            sb.AppendLine(
                "The start symbol can't derive any string, so this grammar's language is empty."
            );
        else if (Nullable().Contains(Start))
            sb.AppendLine("The language includes the empty string.");
        return sb.ToString();
    }
}

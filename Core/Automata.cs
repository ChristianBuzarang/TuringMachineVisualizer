using System.Text;

namespace TuringMachineVisualizer.Core;

/// <summary>NFA with epsilon moves (Sym == null). States are 0..StateCount-1.</summary>
public sealed class Nfa
{
    public int Start { get; set; }
    public int StateCount { get; set; }
    public HashSet<int> Accept { get; } = new();
    public List<(int From, char? Sym, int To)> Edges { get; } = new();

    public char[] Alphabet() =>
        Edges
            .Where(e => e.Sym.HasValue)
            .Select(e => e.Sym!.Value)
            .Distinct()
            .OrderBy(c => c)
            .ToArray();

    public SortedSet<int> Closure(IEnumerable<int> seed)
    {
        var set = new SortedSet<int>(seed);
        var stack = new Stack<int>(set);
        while (stack.Count > 0)
        {
            var s = stack.Pop();
            foreach (var e in Edges)
                if (e.From == s && e.Sym == null && set.Add(e.To))
                    stack.Push(e.To);
        }
        return set;
    }

    public SortedSet<int> Move(IEnumerable<int> from, char c)
    {
        var src = from.ToHashSet();
        return new SortedSet<int>(
            Edges.Where(e => e.Sym == c && src.Contains(e.From)).Select(e => e.To)
        );
    }

    public bool Accepts(string w)
    {
        var cur = Closure(new[] { Start });
        foreach (var c in w)
            cur = Closure(Move(cur, c));
        return cur.Overlaps(Accept);
    }

    /// <summary>Subset construction. The dead (empty) state is left out, so missing transitions mean reject.</summary>
    public Dfa ToDfa(IReadOnlyList<string>? names = null)
    {
        var dfa = new Dfa { Alphabet = Alphabet() };
        var ids = new Dictionary<string, int>();
        var sets = new List<SortedSet<int>>();

        int Id(SortedSet<int> s)
        {
            var key = string.Join(",", s);
            if (ids.TryGetValue(key, out var id))
                return id;
            id = sets.Count;
            ids[key] = id;
            sets.Add(s);
            dfa.Labels.Add(
                "{"
                    + string.Join(", ", s.Select(i => names is null ? i.ToString() : names[i]))
                    + "}"
            );
            if (s.Overlaps(Accept))
                dfa.Accept.Add(id);
            return id;
        }

        dfa.Start = Id(Closure(new[] { Start }));
        for (int i = 0; i < sets.Count; i++)
            foreach (var c in dfa.Alphabet)
            {
                var t = Closure(Move(sets[i], c));
                if (t.Count > 0)
                    dfa.Delta[(i, c)] = Id(t);
            }
        return dfa;
    }
}

public sealed class Dfa
{
    public int Start { get; set; }
    public char[] Alphabet { get; set; } = Array.Empty<char>();
    public HashSet<int> Accept { get; } = new();
    public List<string> Labels { get; } = new();
    public Dictionary<(int, char), int> Delta { get; } = new();

    public bool Accepts(string w)
    {
        var s = Start;
        foreach (var c in w)
            if (!Delta.TryGetValue((s, c), out s))
                return false;
        return Accept.Contains(s);
    }
}

public static class RegexParser
{
    private readonly record struct Frag(int S, int E);

    /// <summary>Thompson construction. Supports | * + ? ( ) \ escapes and ε.</summary>
    public static Nfa ToNfa(string pattern)
    {
        var nfa = new Nfa();
        var p = new Parser(pattern, nfa);
        var f = p.Alt();
        if (!p.AtEnd)
            throw new FormatException($"Unmatched ')' at position {p.Pos + 1}.");
        nfa.Start = f.S;
        nfa.Accept.Add(f.E);
        return nfa;
    }

    private sealed class Parser
    {
        private readonly string _s;
        private readonly Nfa _n;
        private int _i;

        public Parser(string s, Nfa n)
        {
            _s = s;
            _n = n;
        }

        public bool AtEnd => _i >= _s.Length;
        public int Pos => _i;
        private char Cur => _s[_i];

        private int New() => _n.StateCount++;

        private void Eps(int a, int b) => _n.Edges.Add((a, null, b));

        public Frag Alt()
        {
            var f = Cat();
            while (!AtEnd && Cur == '|')
            {
                _i++;
                var g = Cat();
                var s = New();
                var e = New();
                Eps(s, f.S);
                Eps(s, g.S);
                Eps(f.E, e);
                Eps(g.E, e);
                f = new Frag(s, e);
            }
            return f;
        }

        private Frag Cat()
        {
            Frag? f = null;
            while (!AtEnd && Cur != '|' && Cur != ')')
            {
                var g = Post();
                if (f is null)
                    f = g;
                else
                {
                    Eps(f.Value.E, g.S);
                    f = new Frag(f.Value.S, g.E);
                }
            }
            if (f is not null)
                return f.Value;
            var s = New();
            var e = New(); // empty branch matches ε
            Eps(s, e);
            return new Frag(s, e);
        }

        private Frag Post()
        {
            var f = Atom();
            while (!AtEnd && (Cur == '*' || Cur == '+' || Cur == '?'))
            {
                var op = _s[_i++];
                var s = New();
                var e = New();
                Eps(s, f.S);
                Eps(f.E, e);
                if (op != '+')
                    Eps(s, e); // * and ? may skip
                if (op != '?')
                    Eps(f.E, f.S); // * and + may repeat
                f = new Frag(s, e);
            }
            return f;
        }

        private Frag Atom()
        {
            var c = _s[_i++];
            if (c == '(')
            {
                var f = Alt();
                if (AtEnd || Cur != ')')
                    throw new FormatException("Missing ')' to close a group.");
                _i++;
                return f;
            }
            if (c is '*' or '+' or '?')
                throw new FormatException($"'{c}' needs something before it (position {_i}).");

            var s = New();
            var e = New();
            if (c == 'ε')
            {
                Eps(s, e);
                return new Frag(s, e);
            }
            if (c == '\\')
            {
                if (AtEnd)
                    throw new FormatException("A trailing '\\' has nothing to escape.");
                c = _s[_i++];
            }
            _n.Edges.Add((s, c, e));
            return new Frag(s, e);
        }
    }
}

public static class AutomataText
{
    /// <summary>Parses lines like "start: q0", "accept: q2, q3" and "q0 a q1" (use ε or eps for epsilon).</summary>
    public static (Nfa Nfa, List<string> Names) ParseNfa(string text)
    {
        var names = new List<string>();
        int Id(string n)
        {
            var i = names.IndexOf(n);
            if (i < 0)
            {
                names.Add(n);
                i = names.Count - 1;
            }
            return i;
        }

        var nfa = new Nfa();
        string? start = null;
        var accept = new List<string>();
        var ln = 0;

        foreach (var raw in text.Split('\n'))
        {
            ln++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            if (line.StartsWith("start:", StringComparison.OrdinalIgnoreCase))
            {
                start = line[6..].Trim();
                continue;
            }
            if (line.StartsWith("accept:", StringComparison.OrdinalIgnoreCase))
            {
                accept.AddRange(
                    line[7..].Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                );
                continue;
            }

            var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 3)
                throw new FormatException(
                    $"Line {ln}: write a transition as 'from symbol to', for example: q0 a q1"
                );

            char? sym;
            if (p[1] == "ε" || p[1].Equals("eps", StringComparison.OrdinalIgnoreCase))
                sym = null;
            else if (p[1].Length == 1)
                sym = p[1][0];
            else
                throw new FormatException(
                    $"Line {ln}: the symbol '{p[1]}' must be one character, or ε for an empty move."
                );

            nfa.Edges.Add((Id(p[0]), sym, Id(p[2])));
        }

        if (start is null)
            throw new FormatException("Add a line such as: start: q0");
        if (accept.Count == 0)
            throw new FormatException("Add a line such as: accept: q2");

        nfa.Start = Id(start);
        foreach (var a in accept)
            nfa.Accept.Add(Id(a));
        nfa.StateCount = names.Count;
        return (nfa, names);
    }

    public static string Describe(Nfa n, IReadOnlyList<string>? names = null, int maxLines = 40)
    {
        string N(int i) => names is null ? "s" + i : names[i];
        var sb = new StringBuilder();
        sb.AppendLine(
            $"NFA: {n.StateCount} states, start {N(n.Start)}, accepting {string.Join(", ", n.Accept.OrderBy(x => x).Select(N))}"
        );
        foreach (var e in n.Edges.Take(maxLines))
            sb.AppendLine($"  {N(e.From)} --{(e.Sym?.ToString() ?? "ε")}--> {N(e.To)}");
        if (n.Edges.Count > maxLines)
            sb.AppendLine($"  … and {n.Edges.Count - maxLines} more transitions");
        return sb.ToString();
    }

    public static string Describe(Dfa d)
    {
        var sb = new StringBuilder();
        var acc =
            d.Accept.Count == 0
                ? "none"
                : string.Join(", ", d.Accept.OrderBy(x => x).Select(x => "D" + x));
        sb.AppendLine($"DFA: {d.Labels.Count} states, start D{d.Start}, accepting {acc}");
        sb.AppendLine("A dash means no move, so the input is rejected.");
        sb.AppendLine();

        sb.Append("state".PadRight(9));
        foreach (var c in d.Alphabet)
            sb.Append(c.ToString().PadRight(6));
        sb.AppendLine();

        for (int i = 0; i < d.Labels.Count; i++)
        {
            var tag = (i == d.Start ? "→" : " ") + "D" + i + (d.Accept.Contains(i) ? "*" : " ");
            sb.Append(tag.PadRight(9));
            foreach (var c in d.Alphabet)
                sb.Append((d.Delta.TryGetValue((i, c), out var t) ? "D" + t : "-").PadRight(6));
            sb.AppendLine();
        }

        sb.AppendLine();
        for (int i = 0; i < d.Labels.Count; i++)
            sb.AppendLine($"D{i} = {d.Labels[i]}");
        return sb.ToString();
    }
}

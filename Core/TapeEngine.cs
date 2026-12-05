namespace TuringMachineVisualizer.Core;

public enum Move
{
    Left,
    Right,
    Stay,
}

public enum RunStatus
{
    Ready,
    Running,
    Accepted,
    Rejected,
    StepLimitReached,
}

public enum StartHeadMode
{
    /// <summary>Head starts at index 0 (leftmost cell).</summary>
    Leftmost,
    /// <summary>Head starts at the last '#' in the input (and for "##", index 1 = second '#').</summary>
    RightmostDelimiter,
    /// <summary>Head starts at the second '#' from index 0.</summary>
    SecondDelimiter,
}

public enum ProblemType
{
    FunctionEvaluation,
    Decision,
    Search,
    Optimization,
    Counting,
    Transduction,
}

public static class ProblemTypeInfo
{
    public static string Label(ProblemType t) => t switch
    {
        ProblemType.FunctionEvaluation => "1. Function Evaluation / Computation",
        ProblemType.Decision           => "2. Decision Problem (Accept #Y# / Reject #N#)",
        ProblemType.Search             => "3. Search / Witness-Finding",
        ProblemType.Optimization       => "4. Optimization",
        ProblemType.Counting           => "5. Counting",
        ProblemType.Transduction       => "6. Transduction / Rewriting",
        _                              => t.ToString(),
    };

    public static string ShortLabel(ProblemType t) => t switch
    {
        ProblemType.FunctionEvaluation => "Function Evaluation",
        ProblemType.Decision           => "Decision (Y/N)",
        ProblemType.Search             => "Search / Witness",
        ProblemType.Optimization       => "Optimization",
        ProblemType.Counting           => "Counting",
        ProblemType.Transduction       => "Transduction",
        _                              => t.ToString(),
    };
}

public sealed record TransitionRule(
    string State,
    char Read,
    string NextState,
    char Write,
    Move Move
);

public sealed class MachineDefinition
{
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public ProblemType ProblemType { get; init; } = ProblemType.FunctionEvaluation;
    public string Alphabet { get; init; } = "a,b";
    public char Blank { get; init; } = '_';
    public char Delimiter { get; init; } = '#';
    public StartHeadMode StartHead { get; init; } = StartHeadMode.RightmostDelimiter;
    public string InitialState { get; init; } = "q0";
    public string AcceptState { get; init; } = "qAccept";
    public string RejectState { get; init; } = "qReject";
    public string SampleInput { get; init; } = "#abb#";
    public List<string> SampleInputs { get; init; } = new();
    public List<TransitionRule> Rules { get; init; } = new();

    public IReadOnlyList<string> GetInitialInputs()
    {
        if (SampleInputs.Count > 0)
            return SampleInputs;

        if (string.IsNullOrEmpty(SampleInput))
            return [""];

        var trimmed = SampleInput.Trim(Delimiter);
        if (string.IsNullOrEmpty(trimmed))
            return [""];

        return trimmed.Split(Delimiter).ToList();
    }
}

public sealed class TapeEngine
{
    private sealed record StepRecord(
        TransitionRule Rule,
        int Head,
        char ReadSymbol,
        Dictionary<int, char>? PreHaltTapeSnapshot = null
    );

    private readonly MachineDefinition _def;
    private readonly Dictionary<(string State, char Read), TransitionRule> _table;
    private readonly Dictionary<int, char> _tape = new(); // blanks are not stored
    private readonly Stack<StepRecord> _history = new();

    public TapeEngine(MachineDefinition definition, string input, int maxSteps = 10_000)
    {
        _def = definition;
        MaxSteps = maxSteps;

        _table = new();
        foreach (var r in definition.Rules)
        {
            if (!_table.TryAdd((r.State, r.Read), r))
                throw new ArgumentException(
                    $"Nondeterministic rule: duplicate transition for ({r.State}, '{r.Read}')."
                );
        }

        Load(input);
    }

    public int MaxSteps { get; set; }
    public string State { get; private set; } = "";
    public int Head { get; private set; }
    public RunStatus Status { get; private set; }
    public int StepCount => _history.Count;
    public bool CanStepBack => _history.Count > 0;
    public bool IsHalted =>
        Status is RunStatus.Accepted or RunStatus.Rejected or RunStatus.StepLimitReached;

    public TransitionRule? LastRule => _history.Count > 0 ? _history.Peek().Rule : null;

    public TransitionRule? NextRule =>
        _table.TryGetValue((State, ReadAt(Head)), out var r) ? r : null;

    public char ReadAt(int index) => _tape.TryGetValue(index, out var c) ? c : _def.Blank;

    /// <summary>
    /// Wraps 1 or more user inputs in built-in '#' delimiters:
    /// ["abb"] -> "#abb#", ["aa","bb"] -> "#aa#bb#", [""] -> "##".
    /// </summary>
    public static string FormatTapeInput(IEnumerable<string> inputs, char delimiter = '#')
    {
        var list = inputs?.ToList() ?? new List<string>();
        if (list.Count == 0)
            return $"{delimiter}{delimiter}";
        return delimiter + string.Join(delimiter, list) + delimiter;
    }

    /// <summary>
    /// Parses a Sigma string like "{a,b}*", "a,b", or "01" into allowed characters.
    /// </summary>
    public static HashSet<char> ParseAlphabet(string? sigma)
    {
        var set = new HashSet<char>();
        if (string.IsNullOrWhiteSpace(sigma))
            return set;

        foreach (char c in sigma)
        {
            if (c is '{' or '}' or '*' or ',' or ' ' or '\t')
                continue;
            set.Add(c);
        }
        return set;
    }

    public void Load(string input)
    {
        _tape.Clear();
        _history.Clear();
        for (int i = 0; i < input.Length; i++)
            WriteAt(i, input[i]);

        State = _def.InitialState;
        Head = ResolveInitialHead(input);
        UpdateStatus(applyHaltFinalization: true);
    }

    private int ResolveInitialHead(string input)
    {
        switch (_def.StartHead)
        {
            case StartHeadMode.SecondDelimiter:
            {
                int count = 0;
                for (int i = 0; i < input.Length; i++)
                {
                    if (input[i] == _def.Delimiter && ++count == 2)
                        return i;
                }
                return 0;
            }
            case StartHeadMode.RightmostDelimiter:
            {
                int last = input.LastIndexOf(_def.Delimiter);
                return last >= 0 ? last : 0;
            }
            default:
                return 0;
        }
    }

    public bool StepForward()
    {
        if (IsHalted)
            return false;

        if (_history.Count >= MaxSteps)
        {
            Status = RunStatus.StepLimitReached;
            return false;
        }

        var read = ReadAt(Head);
        var rule = _table[(State, read)];

        // Snapshot tape before step in case this step halts the machine
        var snapshot = new Dictionary<int, char>(_tape);

        WriteAt(Head, rule.Write);
        int prevHead = Head;
        Head += rule.Move switch
        {
            Move.Left => -1,
            Move.Right => 1,
            _ => 0,
        };
        State = rule.NextState;

        // _history is pushed below, so include the in-progress step when
        // enforcing the limit.
        UpdateStatus(applyHaltFinalization: false, stepCount: _history.Count + 1);
        bool haltedNow = Status is RunStatus.Accepted or RunStatus.Rejected;
        if (haltedNow)
            FinalizeOnHalt();

        _history.Push(new StepRecord(rule, prevHead, read, haltedNow ? snapshot : null));
        return true;
    }

    public bool StepBack()
    {
        if (_history.Count == 0)
            return false;

        var rec = _history.Pop();
        if (rec.PreHaltTapeSnapshot is not null)
        {
            _tape.Clear();
            foreach (var kv in rec.PreHaltTapeSnapshot)
                _tape[kv.Key] = kv.Value;
        }
        else
        {
            WriteAt(rec.Head, rec.ReadSymbol);
        }

        Head = rec.Head;
        State = rec.Rule.State;

        UpdateStatus(applyHaltFinalization: false);
        return true;
    }

    public RunStatus RunToHalt()
    {
        while (StepForward()) { }
        return Status;
    }

    public IEnumerable<(int Index, char Symbol)> VisibleCells(int radius = 10)
    {
        for (int i = Head - radius; i <= Head + radius; i++)
            yield return (i, ReadAt(i));
    }

    public string TapeContents()
    {
        if (_tape.Count == 0)
            return "";
        int min = _tape.Keys.Min(),
            max = _tape.Keys.Max();
        return new string(Enumerable.Range(min, max - min + 1).Select(ReadAt).ToArray());
    }

    private void WriteAt(int index, char symbol)
    {
        if (symbol == _def.Blank)
            _tape.Remove(index);
        else
            _tape[index] = symbol;
    }

    private void UpdateStatus(bool applyHaltFinalization, int? stepCount = null)
    {
        if (State == _def.AcceptState)
            Status = RunStatus.Accepted;
        else if (State == _def.RejectState)
            Status = RunStatus.Rejected;
        else if (!_table.ContainsKey((State, ReadAt(Head))))
            Status = RunStatus.Rejected; // implicit reject
        else if ((stepCount ?? _history.Count) >= MaxSteps)
            Status = RunStatus.StepLimitReached;
        else
            Status = _history.Count == 0 ? RunStatus.Ready : RunStatus.Running;

        if (applyHaltFinalization && Status is RunStatus.Accepted or RunStatus.Rejected)
            FinalizeOnHalt();
    }

    /// <summary>
    /// On halt:
    /// - Decision machines output #Y# (accept) or #N# (reject) with head at the 2nd '#' (index 2).
    /// - Other machines return the head to the 2nd occurrence of '#' from index 0 if present.
    /// </summary>
    private void FinalizeOnHalt()
    {
        if (_def.ProblemType == ProblemType.Decision)
        {
            _tape.Clear();
            WriteAt(0, _def.Delimiter);
            WriteAt(1, Status == RunStatus.Accepted ? 'Y' : 'N');
            WriteAt(2, _def.Delimiter);
            Head = 2; // second '#' from index 0
            return;
        }

        int secondDelim = FindSecondDelimiterOnTape();
        if (secondDelim >= 0)
            Head = secondDelim;
    }

    private int FindSecondDelimiterOnTape()
    {
        if (_tape.Count == 0)
            return -1;

        int min = Math.Min(0, _tape.Keys.Min());
        int max = _tape.Keys.Max();
        int count = 0;
        for (int i = min; i <= max; i++)
        {
            if (ReadAt(i) == _def.Delimiter && ++count == 2)
                return i;
        }
        return -1;
    }
}

// ─── Built-in machines grouped by the 6 Automata Theory Problem Types ─────────

public static class Presets
{
    // ── 1. Function Evaluation / Computation ──────────────────────────────────

    public static MachineDefinition AbbInverter =>
        new()
        {
            Title = "a/b Inverter (#abb# → #baa#)",
            Description = "Swaps a ↔ b across the string and returns head to the 2nd #.",
            ProblemType = ProblemType.FunctionEvaluation,
            Alphabet = "a,b",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["abb"],
            SampleInput = "#abb#",
            Rules =
            {
                new("q0", '#', "q1", '#', Move.Left),
                new("q1", 'a', "q1", 'b', Move.Left),
                new("q1", 'b', "q1", 'a', Move.Left),
                new("q1", '#', "qReturn", '#', Move.Right),
                new("qReturn", 'a', "qReturn", 'a', Move.Right),
                new("qReturn", 'b', "qReturn", 'b', Move.Right),
                new("qReturn", '#', "qAccept", '#', Move.Stay),
            },
        };

    public static MachineDefinition BitwiseComplement =>
        new()
        {
            Title = "Bitwise Complement (#1010# → #0101#)",
            Description = "Flips every bit (0 ↔ 1) and returns head to the 2nd #.",
            ProblemType = ProblemType.FunctionEvaluation,
            Alphabet = "0,1",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["1010"],
            SampleInput = "#1010#",
            Rules =
            {
                new("q0", '#', "q1", '#', Move.Left),
                new("q1", '0', "q1", '1', Move.Left),
                new("q1", '1', "q1", '0', Move.Left),
                new("q1", '#', "qReturn", '#', Move.Right),
                new("qReturn", '0', "qReturn", '0', Move.Right),
                new("qReturn", '1', "qReturn", '1', Move.Right),
                new("qReturn", '#', "qAccept", '#', Move.Stay),
            },
        };

    public static MachineDefinition BinaryIncrement =>
        new()
        {
            Title = "Binary Increment (#1011# → #1100#)",
            Description = "Adds 1 to a binary number on the tape.",
            ProblemType = ProblemType.FunctionEvaluation,
            Alphabet = "0,1",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["1011"],
            SampleInput = "#1011#",
            Rules =
            {
                new("q0", '#', "qAdd", '#', Move.Left),
                new("qAdd", '1', "qAdd", '0', Move.Left),
                new("qAdd", '0', "qDone", '1', Move.Right),
                new("qAdd", '#', "qOverflow", '1', Move.Left),
                new("qOverflow", '_', "qDone", '#', Move.Right),
                new("qDone", '0', "qDone", '0', Move.Right),
                new("qDone", '1', "qDone", '1', Move.Right),
                new("qDone", '#', "qAccept", '#', Move.Stay),
            },
        };

    public static MachineDefinition BitwiseOR =>
        new()
        {
            Title = "Bitwise OR (#1010#1001# → #1011#)",
            Description = "Computes bitwise OR of two equal-length binary inputs separated by #.",
            ProblemType = ProblemType.FunctionEvaluation,
            Alphabet = "0,1",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["1010", "1001"],
            SampleInput = "#1010#1001#",
            Rules =
            {
                // Start at last #, step left into operand B
                new("q0", '#', "qScanB", '#', Move.Left),
                new("qScanB", 'X', "qScanB", 'X', Move.Left),
                new("qScanB", '0', "qCarry0", 'X', Move.Left),
                new("qScanB", '1', "qCarry1", 'X', Move.Left),
                new("qScanB", '#', "qRestore", '#', Move.Left),

                // Carry 0 across '#' into operand A
                new("qCarry0", '0', "qCarry0", '0', Move.Left),
                new("qCarry0", '1', "qCarry0", '1', Move.Left),
                new("qCarry0", 'X', "qCarry0", 'X', Move.Left),
                new("qCarry0", '#', "qMatch0", '#', Move.Left),

                new("qMatch0", 'O', "qMatch0", 'O', Move.Left),
                new("qMatch0", 'I', "qMatch0", 'I', Move.Left),
                new("qMatch0", '0', "qBack", 'O', Move.Right),
                new("qMatch0", '1', "qBack", 'I', Move.Right),

                // Carry 1 across '#' into operand A
                new("qCarry1", '0', "qCarry1", '0', Move.Left),
                new("qCarry1", '1', "qCarry1", '1', Move.Left),
                new("qCarry1", 'X', "qCarry1", 'X', Move.Left),
                new("qCarry1", '#', "qMatch1", '#', Move.Left),

                new("qMatch1", 'O', "qMatch1", 'O', Move.Left),
                new("qMatch1", 'I', "qMatch1", 'I', Move.Left),
                new("qMatch1", '0', "qBack", 'I', Move.Right),
                new("qMatch1", '1', "qBack", 'I', Move.Right),

                // Return to last '#'
                new("qBack", 'O', "qBack", 'O', Move.Right),
                new("qBack", 'I', "qBack", 'I', Move.Right),
                new("qBack", '0', "qBack", '0', Move.Right),
                new("qBack", '1', "qBack", '1', Move.Right),
                new("qBack", '#', "qBackB", '#', Move.Right),
                new("qBackB", '0', "qBackB", '0', Move.Right),
                new("qBackB", '1', "qBackB", '1', Move.Right),
                new("qBackB", 'X', "qBackB", 'X', Move.Right),
                new("qBackB", '#', "qScanB", '#', Move.Left),

                // Restore O->0, I->1 in A, replace X's with '#', and halt at 2nd '#'
                new("qRestore", 'O', "qRestore", '0', Move.Left),
                new("qRestore", 'I', "qRestore", '1', Move.Left),
                new("qRestore", '#', "qHalt", '#', Move.Right),
                new("qHalt", '0', "qHalt", '0', Move.Right),
                new("qHalt", '1', "qHalt", '1', Move.Right),
                new("qHalt", '#', "qCleanX", '#', Move.Right),
                new("qCleanX", 'X', "qCleanX", '#', Move.Right),
                new("qCleanX", '#', "qReturn2nd", '#', Move.Left),
                new("qReturn2nd", '#', "qReturn2nd", '#', Move.Left),
                new("qReturn2nd", '0', "qStepRight", '0', Move.Right),
                new("qReturn2nd", '1', "qStepRight", '1', Move.Right),
                new("qStepRight", '#', "qAccept", '#', Move.Stay),
            },
        };

    public static MachineDefinition BitwiseAND =>
        new()
        {
            Title = "Bitwise AND (#1010#1001# → #1000#)",
            Description = "Computes bitwise AND of two equal-length binary inputs separated by #.",
            ProblemType = ProblemType.FunctionEvaluation,
            Alphabet = "0,1",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["1010", "1001"],
            SampleInput = "#1010#1001#",
            Rules =
            {
                new("q0", '#', "qScanB", '#', Move.Left),
                new("qScanB", 'X', "qScanB", 'X', Move.Left),
                new("qScanB", '0', "qCarry0", 'X', Move.Left),
                new("qScanB", '1', "qCarry1", 'X', Move.Left),
                new("qScanB", '#', "qRestore", '#', Move.Left),

                new("qCarry0", '0', "qCarry0", '0', Move.Left),
                new("qCarry0", '1', "qCarry0", '1', Move.Left),
                new("qCarry0", 'X', "qCarry0", 'X', Move.Left),
                new("qCarry0", '#', "qMatch0", '#', Move.Left),

                new("qMatch0", 'O', "qMatch0", 'O', Move.Left),
                new("qMatch0", 'I', "qMatch0", 'I', Move.Left),
                new("qMatch0", '0', "qBack", 'O', Move.Right),
                new("qMatch0", '1', "qBack", 'O', Move.Right),

                new("qCarry1", '0', "qCarry1", '0', Move.Left),
                new("qCarry1", '1', "qCarry1", '1', Move.Left),
                new("qCarry1", 'X', "qCarry1", 'X', Move.Left),
                new("qCarry1", '#', "qMatch1", '#', Move.Left),

                new("qMatch1", 'O', "qMatch1", 'O', Move.Left),
                new("qMatch1", 'I', "qMatch1", 'I', Move.Left),
                new("qMatch1", '0', "qBack", 'O', Move.Right),
                new("qMatch1", '1', "qBack", 'I', Move.Right),

                new("qBack", 'O', "qBack", 'O', Move.Right),
                new("qBack", 'I', "qBack", 'I', Move.Right),
                new("qBack", '0', "qBack", '0', Move.Right),
                new("qBack", '1', "qBack", '1', Move.Right),
                new("qBack", '#', "qBackB", '#', Move.Right),
                new("qBackB", '0', "qBackB", '0', Move.Right),
                new("qBackB", '1', "qBackB", '1', Move.Right),
                new("qBackB", 'X', "qBackB", 'X', Move.Right),
                new("qBackB", '#', "qScanB", '#', Move.Left),

                new("qRestore", 'O', "qRestore", '0', Move.Left),
                new("qRestore", 'I', "qRestore", '1', Move.Left),
                new("qRestore", '#', "qHalt", '#', Move.Right),
                new("qHalt", '0', "qHalt", '0', Move.Right),
                new("qHalt", '1', "qHalt", '1', Move.Right),
                new("qHalt", '#', "qCleanX", '#', Move.Right),
                new("qCleanX", 'X', "qCleanX", '#', Move.Right),
                new("qCleanX", '#', "qReturn2nd", '#', Move.Left),
                new("qReturn2nd", '#', "qReturn2nd", '#', Move.Left),
                new("qReturn2nd", '0', "qStepRight", '0', Move.Right),
                new("qReturn2nd", '1', "qStepRight", '1', Move.Right),
                new("qStepRight", '#', "qAccept", '#', Move.Stay),
            },
        };

    // ── 2. Decision Problems (halt with #Y# or #N# and head at 2nd #) ──────────

    public static MachineDefinition AnBn =>
        new()
        {
            Title = "aⁿbⁿ Recognizer (e.g. aabb)",
            Description = "Decides L = { aⁿbⁿ | n ≥ 0 }. Halts with #Y# or #N#.",
            ProblemType = ProblemType.Decision,
            Alphabet = "a,b",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["aabb"],
            SampleInput = "#aabb#",
            Rules =
            {
                new("q0", '#', "qToStart", '#', Move.Left),
                new("qToStart", 'a', "qToStart", 'a', Move.Left),
                new("qToStart", 'b', "qToStart", 'b', Move.Left),
                new("qToStart", '#', "qStart", '#', Move.Right),

                new("qStart", 'X', "qStart", 'X', Move.Right),
                new("qStart", 'a', "qMatchB", 'X', Move.Right),
                new("qStart", '#', "qAccept", '#', Move.Stay),
                new("qStart", 'b', "qReject", 'b', Move.Stay),

                new("qMatchB", 'a', "qMatchB", 'a', Move.Right),
                new("qMatchB", 'X', "qMatchB", 'X', Move.Right),
                new("qMatchB", 'b', "qReturn", 'X', Move.Left),
                new("qMatchB", '#', "qReject", '#', Move.Stay),

                new("qReturn", 'a', "qReturn", 'a', Move.Left),
                new("qReturn", 'X', "qReturn", 'X', Move.Left),
                new("qReturn", '#', "qStart", '#', Move.Right),
            },
        };

    public static MachineDefinition Palindrome =>
        new()
        {
            Title = "Palindrome Checker (e.g. abcba)",
            Description = "Decides whether the input over {a,b,c} is a palindrome. Halts with #Y# or #N#.",
            ProblemType = ProblemType.Decision,
            Alphabet = "a,b,c",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["abcba"],
            SampleInput = "#abcba#",
            Rules =
            {
                new("q0", '#', "qToStart", '#', Move.Left),
                new("qToStart", 'a', "qToStart", 'a', Move.Left),
                new("qToStart", 'b', "qToStart", 'b', Move.Left),
                new("qToStart", 'c', "qToStart", 'c', Move.Left),
                new("qToStart", '#', "qStart", '#', Move.Right),

                new("qStart", 'X', "qStart", 'X', Move.Right),
                new("qStart", '#', "qAccept", '#', Move.Stay),
                new("qStart", 'a', "qa", 'X', Move.Right),
                new("qStart", 'b', "qb", 'X', Move.Right),
                new("qStart", 'c', "qc", 'X', Move.Right),

                new("qa", 'a', "qa", 'a', Move.Right),
                new("qa", 'b', "qa", 'b', Move.Right),
                new("qa", 'c', "qa", 'c', Move.Right),
                new("qa", 'X', "qma", 'X', Move.Left),
                new("qa", '#', "qma", '#', Move.Left),

                new("qb", 'a', "qb", 'a', Move.Right),
                new("qb", 'b', "qb", 'b', Move.Right),
                new("qb", 'c', "qb", 'c', Move.Right),
                new("qb", 'X', "qmb", 'X', Move.Left),
                new("qb", '#', "qmb", '#', Move.Left),

                new("qc", 'a', "qc", 'a', Move.Right),
                new("qc", 'b', "qc", 'b', Move.Right),
                new("qc", 'c', "qc", 'c', Move.Right),
                new("qc", 'X', "qmc", 'X', Move.Left),
                new("qc", '#', "qmc", '#', Move.Left),

                new("qma", 'a', "qback", 'X', Move.Left),
                new("qma", 'X', "qAccept", 'X', Move.Stay),
                new("qmb", 'b', "qback", 'X', Move.Left),
                new("qmb", 'X', "qAccept", 'X', Move.Stay),
                new("qmc", 'c', "qback", 'X', Move.Left),
                new("qmc", 'X', "qAccept", 'X', Move.Stay),

                new("qback", 'a', "qback", 'a', Move.Left),
                new("qback", 'b', "qback", 'b', Move.Left),
                new("qback", 'c', "qback", 'c', Move.Left),
                new("qback", 'X', "qStart", 'X', Move.Right),
                new("qback", '#', "qStart", '#', Move.Right),
            },
        };

    public static MachineDefinition BracketBalance =>
        new()
        {
            Title = "Balanced Brackets [ ] (e.g. [[][]])",
            Description = "Decides whether square brackets are balanced. Halts with #Y# or #N#.",
            ProblemType = ProblemType.Decision,
            Alphabet = "[,]",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["[[][]]"],
            SampleInput = "#[[][]]#",
            Rules =
            {
                new("q0", '#', "qToStart", '#', Move.Left),
                new("qToStart", '[', "qToStart", '[', Move.Left),
                new("qToStart", ']', "qToStart", ']', Move.Left),
                new("qToStart", '#', "qStart", '#', Move.Right),

                new("qStart", 'X', "qStart", 'X', Move.Right),
                new("qStart", '[', "q1", 'X', Move.Right),
                new("qStart", ']', "qReject", ']', Move.Stay),
                new("qStart", '#', "qAccept", '#', Move.Stay),

                new("q1", '[', "q1", '[', Move.Right),
                new("q1", 'X', "q1", 'X', Move.Right),
                new("q1", ']', "q2", 'X', Move.Left),
                new("q1", '#', "qReject", '#', Move.Stay),

                new("q2", '[', "q2", '[', Move.Left),
                new("q2", 'X', "q2", 'X', Move.Left),
                new("q2", '#', "qStart", '#', Move.Right),
            },
        };

    public static MachineDefinition AnBnCn =>
        new()
        {
            Title = "aⁿbⁿcⁿ Recognizer (e.g. aabbcc)",
            Description = "Decides L = { aⁿbⁿcⁿ | n ≥ 0 }. Halts with #Y# or #N#.",
            ProblemType = ProblemType.Decision,
            Alphabet = "a,b,c",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["aabbcc"],
            SampleInput = "#aabbcc#",
            Rules =
            {
                new("q0", '#', "qToStart", '#', Move.Left),
                new("qToStart", 'a', "qToStart", 'a', Move.Left),
                new("qToStart", 'b', "qToStart", 'b', Move.Left),
                new("qToStart", 'c', "qToStart", 'c', Move.Left),
                new("qToStart", '#', "qStart", '#', Move.Right),

                new("qStart", 'X', "qStart", 'X', Move.Right),
                new("qStart", 'a', "q1", 'X', Move.Right),
                new("qStart", '#', "qAccept", '#', Move.Stay),
                new("qStart", 'b', "qReject", 'b', Move.Stay),
                new("qStart", 'c', "qReject", 'c', Move.Stay),

                new("q1", 'a', "q1", 'a', Move.Right),
                new("q1", 'X', "q1", 'X', Move.Right),
                new("q1", 'b', "q2", 'X', Move.Right),

                new("q2", 'b', "q2", 'b', Move.Right),
                new("q2", 'X', "q2", 'X', Move.Right),
                new("q2", 'c', "q3", 'X', Move.Left),

                new("q3", 'a', "q3", 'a', Move.Left),
                new("q3", 'b', "q3", 'b', Move.Left),
                new("q3", 'X', "q3", 'X', Move.Left),
                new("q3", '#', "qStart", '#', Move.Right),
            },
        };

    public static MachineDefinition A2nBn =>
        new()
        {
            Title = "a²ⁿbⁿ Recognizer (e.g. aaaabb)",
            Description = "Decides L = { a²ⁿbⁿ | n ≥ 0 }. Halts with #Y# or #N#.",
            ProblemType = ProblemType.Decision,
            Alphabet = "a,b",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["aaaabb"],
            SampleInput = "#aaaabb#",
            Rules =
            {
                new("q0", '#', "qToStart", '#', Move.Left),
                new("qToStart", 'a', "qToStart", 'a', Move.Left),
                new("qToStart", 'b', "qToStart", 'b', Move.Left),
                new("qToStart", '#', "qStart", '#', Move.Right),

                new("qStart", 'X', "qStart", 'X', Move.Right),
                new("qStart", 'a', "q1", 'X', Move.Right),
                new("qStart", '#', "qAccept", '#', Move.Stay),
                new("qStart", 'b', "qReject", 'b', Move.Stay),

                new("q1", 'a', "q2", 'X', Move.Right),
                new("q2", 'a', "q2", 'a', Move.Right),
                new("q2", 'X', "q2", 'X', Move.Right),
                new("q2", 'b', "q3", 'X', Move.Left),

                new("q3", 'a', "q3", 'a', Move.Left),
                new("q3", 'X', "q3", 'X', Move.Left),
                new("q3", '#', "qStart", '#', Move.Right),
            },
        };

    // ── 3. Search / Witness-Finding ──────────────────────────────────────────

    public static MachineDefinition FindFirstOne =>
        new()
        {
            Title = "Find First '1' Witness (#0010#)",
            Description = "Scans from the start for a '1' witness, marks it 'W', and returns to the 2nd #.",
            ProblemType = ProblemType.Search,
            Alphabet = "0,1",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["0010"],
            SampleInput = "#0010#",
            Rules =
            {
                new("q0", '#', "qToStart", '#', Move.Left),
                new("qToStart", '0', "qToStart", '0', Move.Left),
                new("qToStart", '1', "qToStart", '1', Move.Left),
                new("qToStart", '#', "qSearch", '#', Move.Right),

                new("qSearch", '0', "qSearch", '0', Move.Right),
                new("qSearch", '1', "qFound", 'W', Move.Right),
                new("qSearch", '#', "qReject", '#', Move.Stay),

                new("qFound", '0', "qFound", '0', Move.Right),
                new("qFound", '1', "qFound", '1', Move.Right),
                new("qFound", '#', "qAccept", '#', Move.Stay),
            },
        };

    // ── 4. Optimization ──────────────────────────────────────────────────────

    public static MachineDefinition MinUnary =>
        new()
        {
            Title = "Minimum of Two Unary Numbers (#111#11#)",
            Description = "Marks paired 1s as M and leaves only the minimum unary count.",
            ProblemType = ProblemType.Optimization,
            Alphabet = "1",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["111", "11"],
            SampleInput = "#111#11#",
            Rules =
            {
                // Pair each 1 in B with one 1 in A using M
                new("q0", '#', "qScanB", '#', Move.Left),
                new("qScanB", 'M', "qScanB", 'M', Move.Left),
                new("qScanB", '1', "qToA", 'M', Move.Left),
                new("qScanB", '#', "qCleanA", '#', Move.Left),

                new("qToA", '1', "qToA", '1', Move.Left),
                new("qToA", 'M', "qToA", 'M', Move.Left),
                new("qToA", '#', "qMarkA", '#', Move.Left),

                new("qMarkA", 'M', "qMarkA", 'M', Move.Left),
                new("qMarkA", '1', "qBack", 'M', Move.Right),
                new("qMarkA", '#', "qCleanB", '#', Move.Right),

                new("qBack", 'M', "qBack", 'M', Move.Right),
                new("qBack", '1', "qBack", '1', Move.Right),
                new("qBack", '#', "qBackB", '#', Move.Right),
                new("qBackB", '1', "qBackB", '1', Move.Right),
                new("qBackB", 'M', "qBackB", 'M', Move.Right),
                new("qBackB", '#', "qScanB", '#', Move.Left),

                // Erase unmatched 1s in A and convert M->1
                new("qCleanA", '1', "qCleanA", 'X', Move.Left),
                new("qCleanA", 'M', "qCleanA", '1', Move.Left),
                new("qCleanA", '#', "qReturn", '#', Move.Right),

                new("qCleanB", 'M', "qCleanB", '1', Move.Right),
                new("qCleanB", '#', "qAccept", '#', Move.Stay),

                new("qReturn", '1', "qReturn", '1', Move.Right),
                new("qReturn", 'X', "qReturn", 'X', Move.Right),
                new("qReturn", '#', "qAccept", '#', Move.Stay),
            },
        };

    // ── 5. Counting ──────────────────────────────────────────────────────────

    public static MachineDefinition CountAs =>
        new()
        {
            Title = "Count 'a's in Unary (#ababa#)",
            Description = "Converts each 'a' to '1' and 'b' to 'X', returning head to the 2nd #.",
            ProblemType = ProblemType.Counting,
            Alphabet = "a,b",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["ababa"],
            SampleInput = "#ababa#",
            Rules =
            {
                new("q0", '#', "qCount", '#', Move.Left),
                new("qCount", 'a', "qCount", '1', Move.Left),
                new("qCount", 'b', "qCount", 'X', Move.Left),
                new("qCount", '#', "qReturn", '#', Move.Right),
                new("qReturn", '1', "qReturn", '1', Move.Right),
                new("qReturn", 'X', "qReturn", 'X', Move.Right),
                new("qReturn", '#', "qAccept", '#', Move.Stay),
            },
        };

    // ── 6. Transduction / Rewriting ──────────────────────────────────────────

    public static MachineDefinition EraseMarkers =>
        new()
        {
            Title = "Erase 'x' Markers (#axbxa#)",
            Description = "Rewrites 'x' markers to blank '_' in place and returns head to the 2nd #.",
            ProblemType = ProblemType.Transduction,
            Alphabet = "a,b,x",
            StartHead = StartHeadMode.RightmostDelimiter,
            Delimiter = '#',
            SampleInputs = ["axbxa"],
            SampleInput = "#axbxa#",
            Rules =
            {
                new("q0", '#', "qRewrite", '#', Move.Left),
                new("qRewrite", 'x', "qRewrite", '_', Move.Left),
                new("qRewrite", 'a', "qRewrite", 'a', Move.Left),
                new("qRewrite", 'b', "qRewrite", 'b', Move.Left),
                new("qRewrite", '#', "qReturn", '#', Move.Right),
                new("qReturn", '_', "qReturn", '_', Move.Right),
                new("qReturn", 'a', "qReturn", 'a', Move.Right),
                new("qReturn", 'b', "qReturn", 'b', Move.Right),
                new("qReturn", '#', "qAccept", '#', Move.Stay),
            },
        };

    public static IReadOnlyList<MachineDefinition> All =>
    [
        // 1. Function Evaluation
        AbbInverter,
        BitwiseComplement,
        BinaryIncrement,
        BitwiseOR,
        BitwiseAND,
        // 2. Decision
        AnBn,
        Palindrome,
        BracketBalance,
        AnBnCn,
        A2nBn,
        // 3. Search
        FindFirstOne,
        // 4. Optimization
        MinUnary,
        // 5. Counting
        CountAs,
        // 6. Transduction
        EraseMarkers,
    ];
}

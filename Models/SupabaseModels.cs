using Supabase.Postgrest.Attributes;
using Supabase.Postgrest.Models;

namespace TuringMachineVisualizer.Models;

// SavedMachineRecord lives in SavedMachineRecord.cs.

[Table("solver_runs")]
public class SolverRunRecord : BaseModel
{
    [PrimaryKey("id", false)]
    public long Id { get; set; }

    [Column("user_id")]
    public string UserId { get; set; } = "";

    [Column("solver_type")]
    public string SolverType { get; set; } = "";

    [Column("input_payload")]
    public string InputPayload { get; set; } = "";

    [Column("output_payload")]
    public string OutputPayload { get; set; } = "";
}

[Table("missions")]
public class MissionRow : BaseModel
{
    [PrimaryKey("id", true)]
    public string Id { get; set; } = "";

    [Column("title")]
    public string Title { get; set; } = "";

    [Column("detail")]
    public string Detail { get; set; } = "";

    [Column("xp")]
    public int Xp { get; set; }

    [Column("target")]
    public int Target { get; set; } = 1;

    [Column("sort")]
    public int Sort { get; set; }
}

[Table("mission_progress")]
public class MissionProgressRow : BaseModel
{
    [PrimaryKey("mission_id", true)]
    public string MissionId { get; set; } = "";

    [Column("user_id")]
    public string UserId { get; set; } = "";

    [Column("progress")]
    public int Progress { get; set; }

    [Column("completed_at")]
    public DateTime? CompletedAt { get; set; }
}

[Table("user_progress")]
public class UserProgressRow : BaseModel
{
    [PrimaryKey("user_id", true)]
    public string UserId { get; set; } = "";

    [Column("xp")]
    public int Xp { get; set; }

    [Column("level")]
    public int Level { get; set; } = 1;

    [Column("streak")]
    public int Streak { get; set; }
}

public sealed record MissionView(
    string Id,
    string Title,
    string Detail,
    int Xp,
    int Progress,
    int Target,
    bool Done
)
{
    public int Percent => Target <= 0 ? 0 : Progress * 100 / Target;
}

public sealed record QuestLog(int Xp, int Level, int Streak, IReadOnlyList<MissionView> Missions)
{
    public const int XpPerLevel = 1000; // keep in sync with user_progress.level in schema.sql
    public int XpIntoLevel => Xp % XpPerLevel;
}

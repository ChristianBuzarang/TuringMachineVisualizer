using System.Text.Json;
using System.Text.Json.Serialization;
using Supabase.Postgrest.Attributes;
using Supabase.Postgrest.Models;
using TuringMachineVisualizer.Core;

namespace TuringMachineVisualizer.Models;

[Table("saved_machines")]
public class SavedMachineRecord : BaseModel
{
    // Supabase.Postgrest 8.15+ serializes and deserializes with System.Text.Json.
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [PrimaryKey("id", false)]
    public long Id { get; set; }

    [Column("user_id")]
    public string UserId { get; set; } = "";

    [Column("title")]
    public string Title { get; set; } = "";

    [Column("description")]
    public string Description { get; set; } = "";

    [Column("blank_symbol")]
    public string BlankSymbol { get; set; } = "_";

    [Column("initial_state")]
    public string InitialState { get; set; } = "q0";

    [Column("accept_state")]
    public string AcceptState { get; set; } = "qAccept";

    [Column("reject_state")]
    public string RejectState { get; set; } = "qReject";

    [Column("sample_input")]
    public string SampleInput { get; set; } = "";

    [Column("definition_json")]
    public JsonElement DefinitionJson { get; set; }

    [Column("deleted_at")]
    public DateTime? DeletedAt { get; set; }

    // Never sent on insert or update: the database fills it in (default now()). Sending an
    // explicit null or a default DateTime would be rejected or would overwrite that default.
    [Column("created_at", JsonIgnoreCondition.WhenWritingNull, ignoreOnInsert: true, ignoreOnUpdate: true)]
    public DateTime? CreatedAt { get; set; }

    public MachineDefinition ToDefinition()
    {
        MachineDefinition? def = null;
        try
        {
            if (DefinitionJson.ValueKind == JsonValueKind.Object)
                def = JsonSerializer.Deserialize<MachineDefinition>(
                    DefinitionJson.GetRawText(),
                    JsonOpts
                );
        }
        catch
        {
            // Rows saved by older builds may hold unreadable JSON; fall back to the flat columns.
        }

        if (def is not null && def.Rules.Count > 0)
            return def;

        return new MachineDefinition
        {
            Title = Title,
            Description = Description,
            Blank = string.IsNullOrEmpty(BlankSymbol) ? '_' : BlankSymbol[0],
            InitialState = InitialState,
            AcceptState = AcceptState,
            RejectState = RejectState,
            SampleInput = SampleInput,
        };
    }

    public static SavedMachineRecord FromDefinition(string userId, MachineDefinition def) =>
        new()
        {
            UserId = userId,
            Title = def.Title,
            Description = def.Description,
            BlankSymbol = def.Blank.ToString(),
            InitialState = def.InitialState,
            AcceptState = def.AcceptState,
            RejectState = def.RejectState,
            SampleInput = def.SampleInput,
            DefinitionJson = JsonSerializer.SerializeToElement(def, JsonOpts),
        };
}

using Supabase.Gotrue;
using TuringMachineVisualizer.Core;
using TuringMachineVisualizer.Models;
using PgConstants = Supabase.Postgrest.Constants;

namespace TuringMachineVisualizer.Services;

public sealed class SupabaseService
{
    private readonly Supabase.Client? _client;
    private readonly LocalStorageSessionHandler _sessionHandler;
    private bool _initialized;

    public SupabaseService(Supabase.Client? client, LocalStorageSessionHandler sessionHandler)
    {
        _client = client;
        _sessionHandler = sessionHandler;
    }

    public event Action? AuthStateChanged;
    public event Action? ProgressChanged;

    public User? CurrentUser => _client?.Auth.CurrentUser;
    public bool IsAuthenticated => CurrentUser is not null;
    public bool IsConfigured => _client is not null;

    /// <summary>Latest level, XP and missions for the signed-in user (null when signed out).</summary>
    public QuestLog? Quest { get; private set; }

    /// <summary>Why the quest log couldn't load, if it couldn't.</summary>
    public string? QuestError { get; private set; }

    private const string NotConfiguredMessage =
        "Cloud saving is not configured for this deployment.";

    // ── Initialisation ────────────────────────────────────────────────────────

    public async Task InitializeAsync()
    {
        if (_initialized)
            return;
        _initialized = true;

        if (_client is null)
        {
            AuthStateChanged?.Invoke();
            return;
        }

        try
        {
            await _client.InitializeAsync();

            var saved = await _sessionHandler.LoadSessionAsync();
            if (saved?.AccessToken is not null && saved.RefreshToken is not null)
            {
                try
                {
                    await _client.Auth.SetSession(saved.AccessToken, saved.RefreshToken);
                }
                catch
                {
                    _sessionHandler.DestroySession();
                }
            }

            if (IsAuthenticated)
                await RefreshQuestAsync();
        }
        catch
        {
            // Keep app running even if Supabase cannot be reached at startup
        }

        AuthStateChanged?.Invoke();
    }

    // ── Auth ──────────────────────────────────────────────────────────────────

    public async Task<(bool Success, string? Error, string? Notice)> SignInAsync(
        string email,
        string password
    )
    {
        if (_client is null)
            return (false, NotConfiguredMessage, null);
        try
        {
            var session = await _client.Auth.SignIn(email, password);
            if (session?.User is null)
                return (false, "Email or password is incorrect.", null);
            _sessionHandler.SaveSession(session);
            await RefreshQuestAsync();
            AuthStateChanged?.Invoke();
            return (true, null, null);
        }
        catch (Exception ex)
        {
            return (false, Friendly(ex), null);
        }
    }

    public async Task<(bool Success, string? Error, string? Notice)> SignUpAsync(
        string email,
        string password,
        string displayName
    )
    {
        if (_client is null)
            return (false, NotConfiguredMessage, null);
        try
        {
            var options = new SignUpOptions
            {
                // A database trigger copies this into profiles.display_name.
                Data = new Dictionary<string, object> { ["display_name"] = displayName },
            };
#pragma warning disable CS0618
            var session = await _client.Auth.SignUp(email, password, options);
#pragma warning restore CS0618

            // With email confirmation turned on, Supabase returns no session until the
            // emailed link is clicked. Say so instead of pretending the user is signed in.
            if (session?.User is null || session.AccessToken is null)
                return (true, null, "Check your email and confirm your address, then sign in.");

            _sessionHandler.SaveSession(session);
            await RefreshQuestAsync();
            AuthStateChanged?.Invoke();
            return (true, null, null);
        }
        catch (Exception ex)
        {
            return (false, Friendly(ex), null);
        }
    }

    public async Task SignOutAsync()
    {
        if (_client is null)
            return;
        try
        {
            await _client.Auth.SignOut();
        }
        catch
        {
            // Even if the server call fails (offline), clear the local session.
        }
        _sessionHandler.DestroySession();
        Quest = null;
        QuestError = null;
        ProgressChanged?.Invoke();
        AuthStateChanged?.Invoke();
    }

    // ── CRUD: saved_machines ──────────────────────────────────────────────────

    public async Task<(List<SavedMachineRecord> Machines, string? Error)> GetMyMachinesAsync()
    {
        if (_client is null)
            return (new(), NotConfiguredMessage);
        if (!IsAuthenticated)
            return (new(), null);
        try
        {
            var response = await _client
                .From<SavedMachineRecord>()
                .Filter("deleted_at", PgConstants.Operator.Is, "null")
                .Order("updated_at", PgConstants.Ordering.Descending)
                .Get();
            return (response.Models ?? new(), null);
        }
        catch (Exception ex)
        {
            return (new(), Friendly(ex));
        }
    }

    public async Task<(SavedMachineRecord? Record, string? Error)> SaveMachineAsync(
        MachineDefinition def
    )
    {
        if (_client is null)
            return (null, NotConfiguredMessage);
        if (CurrentUser?.Id is null)
            return (null, "Not signed in.");
        try
        {
            var record = SavedMachineRecord.FromDefinition(CurrentUser.Id, def);
            var response = await _client.From<SavedMachineRecord>().Insert(record);
            return (response.Models.FirstOrDefault(), null);
        }
        catch (Exception ex)
        {
            return (null, Friendly(ex));
        }
    }

    public async Task<(bool Success, string? Error)> UpdateMachineAsync(
        long id,
        MachineDefinition def
    )
    {
        if (_client is null)
            return (false, NotConfiguredMessage);
        if (CurrentUser?.Id is null)
            return (false, "Not signed in.");
        try
        {
            var record = SavedMachineRecord.FromDefinition(CurrentUser.Id, def);
            await _client
                .From<SavedMachineRecord>()
                .Where(m => m.Id == id)
                .Set(m => m.Title, record.Title)
                .Set(m => m.Description, record.Description)
                .Set(m => m.SampleInput, record.SampleInput)
                .Set(m => m.DefinitionJson, record.DefinitionJson)
                .Update();
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, Friendly(ex));
        }
    }

    public async Task<(bool Success, string? Error)> DeleteMachineAsync(long id)
    {
        if (_client is null)
            return (false, NotConfiguredMessage);
        try
        {
#pragma warning disable CS8603
            await _client
                .From<SavedMachineRecord>()
                .Where(m => m.Id == id)
                .Set(m => m.DeletedAt, (DateTime?)DateTime.UtcNow)
                .Update();
#pragma warning restore CS8603
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, Friendly(ex));
        }
    }

    // ── Solver history ────────────────────────────────────────────────────────

    public async Task<(bool Success, string? Error)> SaveSolverRunAsync(
        string solverType,
        string input,
        string output
    )
    {
        if (_client is null)
            return (false, NotConfiguredMessage);
        if (CurrentUser?.Id is null)
            return (false, "Not signed in.");
        try
        {
            await _client
                .From<SolverRunRecord>()
                .Insert(
                    new SolverRunRecord
                    {
                        UserId = CurrentUser.Id,
                        SolverType = solverType,
                        InputPayload = Clip(input, 4000),
                        OutputPayload = Clip(output, 20000),
                    }
                );
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, Friendly(ex));
        }
    }

    public async Task<(List<SolverRunRecord> Runs, string? Error)> GetRecentRunsAsync(
        int limit = 30
    )
    {
        if (_client is null || !IsAuthenticated)
            return (new(), null);
        try
        {
            var response = await _client
                .From<SolverRunRecord>()
                .Order("id", PgConstants.Ordering.Descending)
                .Limit(limit)
                .Get();
            return (response.Models ?? new(), null);
        }
        catch (Exception ex)
        {
            return (new(), Friendly(ex));
        }
    }

    // ── Quest log ─────────────────────────────────────────────────────────────

    public async Task RefreshQuestAsync()
    {
        if (_client is null || !IsAuthenticated)
        {
            Quest = null;
            QuestError = null;
            ProgressChanged?.Invoke();
            return;
        }

        try
        {
            var missions = (
                await _client
                    .From<MissionRow>()
                    .Order("sort", PgConstants.Ordering.Ascending)
                    .Get()
            ).Models;
            var mine = (await _client.From<MissionProgressRow>().Get()).Models.ToDictionary(x =>
                x.MissionId
            );
            var me = (await _client.From<UserProgressRow>().Get()).Models.FirstOrDefault();

            Quest = new QuestLog(
                me?.Xp ?? 0,
                me?.Level ?? 1,
                me?.Streak ?? 0,
                missions
                    .Select(m =>
                    {
                        mine.TryGetValue(m.Id, out var p);
                        return new MissionView(
                            m.Id,
                            m.Title,
                            m.Detail,
                            m.Xp,
                            Math.Min(p?.Progress ?? 0, m.Target),
                            m.Target,
                            p?.CompletedAt is not null
                        );
                    })
                    .ToList()
            );
            QuestError = null;
        }
        catch (Exception ex)
        {
            QuestError = Friendly(ex);
        }
        ProgressChanged?.Invoke();
    }

    /// <summary>
    /// Awards mission progress through the server-side function, which validates the mission
    /// and awards XP once. Never throws: a failed award must not break the run that caused it.
    /// </summary>
    public async Task RecordMissionAsync(string missionId, int amount = 1)
    {
        if (_client is null || !IsAuthenticated)
            return;
        try
        {
            await _client.Rpc(
                "record_mission_progress",
                new Dictionary<string, object> { ["p_mission"] = missionId, ["p_amount"] = amount }
            );
            await RefreshQuestAsync();
        }
        catch (Exception ex)
        {
            QuestError = Friendly(ex);
        }
    }

    // ── Connectivity ──────────────────────────────────────────────────────────

    /// <summary>
    /// Quick connectivity check. Any answer from the server (even "permission denied" for a
    /// signed-out visitor) means it is reachable; only network failures count as offline.
    /// </summary>
    public async Task<bool> PingAsync()
    {
        if (_client is null)
            return false;
        try
        {
            await _client.From<SavedMachineRecord>().Limit(1).Get();
            return true;
        }
        catch (Exception ex)
        {
            return ex is not (HttpRequestException or OperationCanceledException);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

    private static string Friendly(Exception ex)
    {
        var m = ex.Message ?? "";
        bool Has(string t) => m.Contains(t, StringComparison.OrdinalIgnoreCase);

        // 42501 = the table exists but the signed-in role has no GRANT on it.
        if (Has("42501") || Has("permission denied"))
            return "The database is missing permissions. Run database/schema.sql in the Supabase SQL editor (its GRANT section), then try again.";
        if (Has("23503") || Has("saved_machines_user_id_fkey"))
            return "Database foreign key mismatch (saved_machines_user_id_fkey). Re-run database/schema.sql in the Supabase SQL Editor to point saved_machines.user_id to auth.users(id).";
        if (Has("invalid login"))
            return "Email or password is incorrect.";
        if (Has("already registered") || Has("already exists"))
            return "That email is already registered. Try signing in.";
        if (Has("not confirmed"))
            return "Confirm your email first, then sign in.";
        if (Has("password should"))
            return "That password is too weak. Use at least 8 characters.";
        if (Has("rate limit") || Has("too many"))
            return "Too many attempts. Wait a minute and try again.";
        if (Has("failed to fetch") || ex is HttpRequestException)
            return "Can't reach Supabase. Check your connection and project URL.";
        if (Has("jwt") || Has("not authenticated"))
            return "Your session expired. Sign in again.";
        return $"Something went wrong: {m}";
    }
}

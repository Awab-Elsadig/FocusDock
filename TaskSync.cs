using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace FocusDock;

internal sealed class TaskSync(Uri endpoint, string token, string stateFile)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 2 * 1024 * 1024
    };
    internal sealed record Snapshot(List<DockTask> Items, string Revision, bool SupportsSteps = false, bool SupportsOrder = false);
    internal sealed record Result(Snapshot State, HashSet<Guid> ReconciledDeletes);
    private sealed record Changes(string ExpectedRevision, List<DockTask> Items, List<Guid> DeletedIds,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<Guid>? Order = null);

    private const int Batch = 100;

    // The last snapshot received, reused when the server answers "not modified".
    private Snapshot? _last;

    internal static TaskSync? FromSettings(string dataFolder)
    {
        static string? Get(string name) => Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User)
            ?? Environment.GetEnvironmentVariable(name);
        var key = Get("FOCUSDOCK_TASKS_TOKEN")?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 256 ||
            key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) ||
            !Uri.TryCreate(Get("FOCUSDOCK_FOCUS_URL")?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/api/focus-dock") return null;
        return new TaskSync(new Uri(uri, "/api/focus-dock/tasks"), key, Path.Combine(dataFolder, "task-sync-snapshot.json"));
    }

    private async Task<Snapshot?> RequestAsync(Changes? changes = null)
    {
        using var request = new HttpRequestMessage(changes is null ? HttpMethod.Get : HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (changes is not null) request.Content = JsonContent.Create(changes, options: Json);
        if (changes is null && _last is not null) request.Headers.TryAddWithoutValidation("If-None-Match", $"\"{_last.Revision}\"");
        using var response = await Client.SendAsync(request);
        if (changes is null && response.StatusCode == System.Net.HttpStatusCode.NotModified) return _last;
        if (!response.IsSuccessStatusCode) return null;
        var state = Validate(await response.Content.ReadFromJsonAsync<Snapshot>(Json));
        if (state is not null) _last = state;
        return state;
    }

    private static Snapshot? Validate(Snapshot? state) =>
        state is { Items: not null, Revision.Length: > 0 } &&
        state.Items.All(t => t is { Title.Length: > 0 and <= 120, Tint: >= -1 and < TaskStore.TintCount } && t.Id != Guid.Empty) &&
        state.Items.All(t => t.StepList.All(s => s is { Title.Length: > 0 and <= 120 } && s.Id != Guid.Empty) &&
            t.StepList.Select(s => s.Id).Distinct().Count() == t.StepList.Length) &&
        state.Items.Select(t => t.Id).Distinct().Count() == state.Items.Count ? state : null;

    internal async Task<Result?> ExchangeAsync(List<DockTask> local, HashSet<Guid> explicitlyDeleted)
    {
        var seen = ReadBaseline();
        var baseline = seen.ToDictionary(t => t.Id);
        var next = await RequestAsync();
        if (next is null) return null;
        var remote = next.Items.ToDictionary(t => t.Id);
        var localIds = local.Select(t => t.Id).ToHashSet();
        var writes = new List<DockTask>();
        // An Awabio without subtask sync refuses them, so there they stay on this PC.
        void Send(DockTask task) => writes.Add(next.SupportsSteps ? task with { Steps = task.StepList } : task with { Steps = null });
        foreach (var item in local)
        {
            baseline.TryGetValue(item.Id, out var before);
            remote.TryGetValue(item.Id, out var online);
            if (online is null)
            {
                // Unchanged here and gone online: it was deleted there. An earlier copy without subtasks says nothing about them.
                if (before is null || item != (before.Steps is null ? before with { Steps = item.Steps } : before)) Send(item);
                continue;
            }
            if (item == before) continue;
            var merged = item.MergeInto(before, online);
            if (merged != (online.Steps is null ? online with { Steps = merged.Steps } : online)) Send(merged);
        }
        var deletes = explicitlyDeleted.Where(id => !localIds.Contains(id) &&
            remote.TryGetValue(id, out var online) && baseline.TryGetValue(id, out var before) && before == online).ToList();
        // Send the order only if it was rearranged here: otherwise it differs from what was last seen
        // only by newer tasks at the end, and whatever Awabio has now wins.
        List<Guid>? order = null;
        var here = local.Select(t => t.Id).ToList();
        var expected = seen.Select(t => t.Id).Where(localIds.Contains).Concat(here.Where(id => !baseline.ContainsKey(id)));
        if (next.SupportsOrder && !here.SequenceEqual(expected))
        {
            var desired = here.Concat(next.Items.Select(t => t.Id).Where(id => !localIds.Contains(id))).ToList();
            if (!desired.SequenceEqual(next.Items.Select(t => t.Id).Concat(here.Where(id => !remote.ContainsKey(id))))) order = desired;
        }
        while (writes.Count > Batch || deletes.Count > 500)
        {
            var sentWrites = writes.Take(Batch).ToList();
            var sentDeletes = deletes.Take(500).ToList();
            next = await RequestAsync(new Changes(next.Revision, sentWrites, sentDeletes));
            if (next is null) return null;
            writes.RemoveRange(0, sentWrites.Count);
            deletes.RemoveRange(0, sentDeletes.Count);
        }
        var result = writes.Count == 0 && deletes.Count == 0 && order is null
            ? next
            : await RequestAsync(new Changes(next.Revision, writes, deletes, order));
        return result is null ? null : new Result(result, explicitlyDeleted.Where(id => !localIds.Contains(id)).ToHashSet());
    }

    private List<DockTask> ReadBaseline()
    {
        try { return File.Exists(stateFile) ? Validate(JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(stateFile), Json))?.Items ?? [] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    internal void SaveBaseline(Snapshot state)
    {
        var temp = stateFile + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, Json));
        File.Move(temp, stateFile, overwrite: true);
    }
}

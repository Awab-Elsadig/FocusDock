using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FocusDock;

internal sealed record DockStep(Guid Id, string Title, bool Done = false);

// Steps is null when they are unknown: saved before subtasks synced, or sent by an Awabio without subtask sync.
internal sealed record DockTask(Guid Id, string Title, bool Waiting = false, DateTimeOffset? Done = null, int Tint = -1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DockStep[]? Steps = null)
{
    internal DockStep[] StepList => Steps ?? [];

    public bool Equals(DockTask? other) => other is not null && Id == other.Id && Title == other.Title && Waiting == other.Waiting
        && Done == other.Done && Tint == other.Tint && StepList.AsSpan().SequenceEqual(other.StepList);
    public override int GetHashCode() => HashCode.Combine(Id, Title, Waiting, Done, Tint, StepList.Length);

    // Keeps what changed here since "before" and takes everything else from the online copy.
    internal DockTask MergeInto(DockTask? before, DockTask online) => before is null ? this with { Steps = MergeSteps(null, Steps, online.Steps) } : this with
    {
        Title = Title == before.Title ? online.Title : Title,
        Done = Done == before.Done ? online.Done : Done,
        Waiting = Waiting == before.Waiting ? online.Waiting : Waiting,
        Tint = Tint == before.Tint ? online.Tint : Tint,
        Steps = MergeSteps(before.Steps, Steps, online.Steps)
    };

    // Without a known earlier state nothing is removed or unticked: both checklists are joined.
    private static DockStep[]? MergeSteps(DockStep[]? before, DockStep[]? here, DockStep[]? online)
    {
        if (online is null) return here;
        if (here is null) return online;
        var old = (before ?? []).ToDictionary(s => s.Id);
        var mine = here.ToDictionary(s => s.Id);
        var there = online.Select(s => s.Id).ToHashSet();
        var merged = new List<DockStep>();
        foreach (var step in online)
        {
            old.TryGetValue(step.Id, out var was);
            if (!mine.TryGetValue(step.Id, out var own)) { if (was != step) merged.Add(step); } // Removed here, unless it changed online.
            else if (was is null) merged.Add(own with { Done = own.Done || step.Done });
            else merged.Add(new DockStep(step.Id, own.Title == was.Title ? step.Title : own.Title, own.Done == was.Done ? step.Done : own.Done));
        }
        // Added here, or removed online after it changed here.
        merged.AddRange(here.Where(step => !there.Contains(step.Id) && (!old.TryGetValue(step.Id, out var was) || was != step)));
        // Rearranged here: keep this order. Otherwise the online order stands.
        var known = (before ?? []).Select(s => s.Id).ToList();
        if (!here.Select(s => s.Id).Where(old.ContainsKey).SequenceEqual(known.Where(mine.ContainsKey)))
        {
            var place = here.Select((s, i) => (s.Id, i)).ToDictionary(p => p.Id, p => p.i);
            merged = merged.OrderBy(s => place.GetValueOrDefault(s.Id, int.MaxValue)).ToList();
        }
        return [.. merged];
    }
}

internal sealed class TaskStore(string file)
{
    private const int HistoryLimit = 20;
    public const int TintCount = 8;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public List<DockTask> Items { get; private set; } = Normalize(Read(file) ?? Read(file + ".bak") ?? []);
    public IEnumerable<DockTask> Active => Items.Where(t => t.Done is null);
    public IEnumerable<DockTask> History => Items.Where(t => t.Done is not null).OrderByDescending(t => t.Done).Take(HistoryLimit);
    internal bool SyncEnabled { get; set; }

    // Subtasks used to live in dock-details.json. That file is left as it was.
    internal void AdoptSteps(IReadOnlyDictionary<Guid, DockStep[]> saved) =>
        Items = Items.Select(t => t.Steps is null ? t with { Steps = saved.GetValueOrDefault(t.Id) ?? [] } : t).ToList();
    private string DeleteJournalFile => file + ".sync-deleted";
    internal HashSet<Guid> ReadDeletes()
    {
        try { return File.Exists(DeleteJournalFile) ? JsonSerializer.Deserialize<HashSet<Guid>>(File.ReadAllText(DeleteJournalFile)) ?? [] : []; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return []; }
    }
    private void SaveDeletes(HashSet<Guid> deletes)
    {
        var temp = DeleteJournalFile + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(deletes));
        File.Move(temp, DeleteJournalFile, overwrite: true);
    }
    internal void ApplySync(IReadOnlyList<DockTask> captured, IReadOnlyList<DockTask> remote, HashSet<Guid> reconciledDeletes, bool followOrder = false)
    {
        var originals = captured.ToDictionary(t => t.Id);
        var now = Items.ToDictionary(t => t.Id);
        var pendingDeletes = ReadDeletes();
        var byId = remote.ToDictionary(t => t.Id);
        var merged = new List<DockTask>();
        foreach (var item in Items)
        {
            byId.TryGetValue(item.Id, out var online);
            // Changed here while the sync was running: keep that change on top of what came back.
            if (!originals.TryGetValue(item.Id, out var before) || item != before)
                merged.Add(before is null || online is null ? item : item.MergeInto(before, online));
            else if (online is not null) merged.Add(online.Steps is null ? online with { Steps = item.Steps } : online);
        }
        foreach (var item in remote)
            if (!now.ContainsKey(item.Id) && (!pendingDeletes.Contains(item.Id) || reconciledDeletes.Contains(item.Id))) merged.Add(item);
        // Take Awabio's order, unless the list was rearranged here while the sync was running.
        if (followOrder && Items.Select(t => t.Id).Where(originals.ContainsKey).SequenceEqual(captured.Select(t => t.Id).Where(now.ContainsKey)))
        {
            var place = remote.Select((t, i) => (t.Id, i)).ToDictionary(p => p.Id, p => p.i);
            merged = merged.OrderBy(t => place.GetValueOrDefault(t.Id, int.MaxValue)).ToList();
        }
        if (!Items.SequenceEqual(merged)) Commit(merged);
        if (pendingDeletes.RemoveWhere(id => Items.Any(t => t.Id == id) || reconciledDeletes.Contains(id)) > 0)
            SaveDeletes(pendingDeletes);
    }
    private Guid? UndoId { get; set; }
    private (DockTask Task, int Position)? _deleted;
    public bool CanUndo => UndoId.HasValue || _deleted.HasValue;
    public bool UndoIsDelete => _deleted.HasValue;

    public bool Add(string text)
    {
        var title = text.Trim();
        if (title.Length is 0 or > 120) return false;
        var tint = ((Items.LastOrDefault()?.Tint ?? -1) + 1) % TintCount;
        Commit([.. Items, new DockTask(Guid.NewGuid(), title, Tint: tint, Steps: [])]);
        return true;
    }

    public void Move(Guid id, Guid target, bool below)
    {
        var next = Items.ToList();
        var item = next.Find(t => t.Id == id);
        if (item is null || id == target) return;
        next.Remove(item);
        var at = next.FindIndex(t => t.Id == target);
        if (at < 0) return;
        next.Insert(below ? at + 1 : at, item);
        Commit(next);
    }

    public void ToggleWaiting(Guid id) => Change(id, t => t.Done is null ? t with { Waiting = !t.Waiting } : t);

    public void Rename(Guid id, string text)
    {
        var title = text.Trim();
        if (title.Length is > 0 and <= 120) Change(id, t => t with { Title = title });
    }

    public void RenameStep(Guid id, Guid step, string text)
    {
        var title = text.Trim();
        if (title.Length is > 0 and <= 120)
            Change(id, t => t with { Steps = t.StepList.Select(s => s.Id == step ? s with { Title = title } : s).ToArray() });
    }

    public void MoveStep(Guid id, Guid step, Guid target, bool below) => Change(id, t =>
    {
        var next = t.StepList.ToList();
        var item = next.Find(s => s.Id == step);
        if (item is null || step == target) return t;
        next.Remove(item);
        var at = next.FindIndex(s => s.Id == target);
        if (at < 0) return t;
        next.Insert(below ? at + 1 : at, item);
        return t with { Steps = [.. next] };
    });

    public const int StepLimit = 20;

    internal DockStep[] Steps(Guid id) => Items.Find(t => t.Id == id)?.StepList ?? [];

    public void AddStep(Guid id, string text)
    {
        var title = text.Trim();
        if (title.Length is > 0 and <= 120 && Steps(id).Length < StepLimit)
            Change(id, t => t with { Steps = [.. t.StepList, new DockStep(Guid.NewGuid(), title)] });
    }

    public void ToggleStep(Guid id, Guid step, bool done) =>
        Change(id, t => t with { Steps = t.StepList.Select(s => s.Id == step ? s with { Done = done } : s).ToArray() });

    public void DeleteStep(Guid id, Guid step) =>
        Change(id, t => t with { Steps = t.StepList.Where(s => s.Id != step).ToArray() });

    public void Complete(Guid id)
    {
        if (!Active.Any(t => t.Id == id)) return;
        Change(id, t => t with { Done = DateTimeOffset.UtcNow });
        UndoId = id;
        _deleted = null;
    }

    public void Restore(Guid id)
    {
        if (!History.Any(t => t.Id == id)) return;
        Change(id, t => t with { Done = null });
        if (UndoId == id) UndoId = null;
    }

    public void Delete(Guid id)
    {
        int position = Items.FindIndex(task => task.Id == id);
        if (position < 0) return;
        var task = Items[position];
        if (SyncEnabled)
        {
            var deletes = ReadDeletes();
            if (deletes.Add(id)) SaveDeletes(deletes);
        }
        Commit(Items.Where(candidate => candidate.Id != id).ToList());
        _deleted = (task, position);
        UndoId = null;
    }

    public void UndoLast()
    {
        if (_deleted is { } deleted)
        {
            var next = Items.ToList();
            next.Insert(Math.Min(deleted.Position, next.Count), deleted.Task);
            Commit(next);
            _deleted = null;
        }
        else if (UndoId is Guid id) Restore(id);
    }

    private void Change(Guid id, Func<DockTask, DockTask> modify)
        => Commit(Items.Select(t => t.Id == id ? modify(t) : t).ToList());

    private void Commit(List<DockTask> next)
    {
        var old = next.Where(t => t.Done is not null).OrderByDescending(t => t.Done)
            .Skip(HistoryLimit).Select(t => t.Id).ToHashSet();
        if (!SyncEnabled) next.RemoveAll(t => old.Contains(t.Id));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
        if (File.Exists(file)) File.Replace(temp, file, file + ".bak");
        else File.Move(temp, file);
        Items = next;
    }

    private static List<DockTask> Normalize(List<DockTask> items)
    {
        int prev = -1;
        return items.Select(t =>
        {
            if (t.Tint == -1) return t;
            prev = t.Tint is >= 0 and < TintCount ? t.Tint : (prev + 1) % TintCount;
            return t with { Tint = prev };
        }).ToList();
    }

    private static List<DockTask>? Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<List<DockTask>>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
}
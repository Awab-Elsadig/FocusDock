using System.IO;
using System.Text.Json;

namespace FocusDock;

internal sealed record DockStep(Guid Id, string Title, bool Done = false);

// Device-local UI state. Keep the existing task-sync wire format unchanged.
internal sealed class DockDetails(string file)
{
    internal sealed record State(bool Unread, Dictionary<Guid, DockStep[]> Steps);
    private State _state = Read(file);
    internal bool Unread => _state.Unread;
    internal DockStep[] Steps(Guid id) => _state.Steps.GetValueOrDefault(id) ?? [];

    internal void RemoteTasksChanged(bool open) { if (!open && !_state.Unread) Save(_state with { Unread = true }); }
    internal void ReadUpdates() { if (_state.Unread) Save(_state with { Unread = false }); }
    internal void AddStep(Guid id, string title)
    {
        title = title.Trim();
        var steps = Steps(id);
        if (title.Length is > 0 and <= 120 && steps.Length < 20)
            SetSteps(id, [.. steps, new DockStep(Guid.NewGuid(), title)]);
    }
    internal void ToggleStep(Guid id, Guid step, bool done) =>
        SetSteps(id, Steps(id).Select(value => value.Id == step ? value with { Done = done } : value).ToArray());
    internal void DeleteStep(Guid id, Guid step) =>
        SetSteps(id, Steps(id).Where(value => value.Id != step).ToArray());

    private void SetSteps(Guid id, DockStep[] steps)
    {
        var next = new Dictionary<Guid, DockStep[]>(_state.Steps);
        if (steps.Length == 0) next.Remove(id); else next[id] = steps;
        Save(_state with { Steps = next });
    }
    private void Save(State state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(state));
        File.Move(temp, file, overwrite: true);
        _state = state;
    }
    private static State Read(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<State>(File.ReadAllText(path)) is { Steps: not null } state)
                return state;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) {}
        return new State(false, []);
    }
}

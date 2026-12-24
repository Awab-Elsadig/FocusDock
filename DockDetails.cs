using System.IO;
using System.Text.Json;

namespace FocusDock;

// Whether there is something new to look at, on this PC only.
// Steps holds the subtasks saved before they moved into the synced tasks. It is only read, never changed.
internal sealed class DockDetails(string file)
{
    internal sealed record State(bool Unread, Dictionary<Guid, DockStep[]> Steps);
    private State _state = Read(file);
    internal bool Unread => _state.Unread;
    internal IReadOnlyDictionary<Guid, DockStep[]> SavedSteps => _state.Steps;

    internal void RemoteTasksChanged(bool open) { if (!open && !_state.Unread) Save(_state with { Unread = true }); }
    internal void ReadUpdates() { if (_state.Unread) Save(_state with { Unread = false }); }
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

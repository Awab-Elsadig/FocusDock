using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FocusDock;

// Two-way sync against a small stand-in for Awabio on this PC. Part of --self-test; it never reaches the real one.
internal static class SyncTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static void Expect(bool ok, string problem) { if (!ok) throw new Exception("Sync: " + problem); }

    private sealed class FakeAwabio : IDisposable
    {
        private readonly HttpListener _listener = new();
        internal readonly Uri Address;
        internal List<DockTask> Items = [];
        internal bool SupportsSteps, SupportsOrder;
        internal int Posts, Refused, Revision;

        internal FakeAwabio()
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Address = new Uri($"http://localhost:{port}/");
            _listener.Prefixes.Add(Address.ToString());
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                    try { Answer(await _listener.GetContextAsync()); }
                    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
            });
        }

        internal void Edit(Guid id, Func<DockTask, DockTask> change) { Items = Items.Select(t => t.Id == id ? change(t) : t).ToList(); Revision++; }

        private void Answer(HttpListenerContext context)
        {
            if (context.Request.HttpMethod == "POST")
            {
                Posts++;
                var body = JsonNode.Parse(new StreamReader(context.Request.InputStream).ReadToEnd())!;
                var items = body["items"]!.AsArray();
                // The current Awabio refuses fields it does not know.
                if (!SupportsOrder && body["order"] is not null || !SupportsSteps && items.Any(item => item!.AsObject().ContainsKey("steps")) || (string?)body["expectedRevision"] != "r" + Revision)
                {
                    Refused++;
                    context.Response.StatusCode = 400;
                    context.Response.Close();
                    return;
                }
                foreach (var item in items.Select(item => item.Deserialize<DockTask>(Json)!))
                    if (Items.FindIndex(t => t.Id == item.Id) is >= 0 and var at) Items[at] = item; else Items.Add(item);
                var gone = body["deletedIds"].Deserialize<HashSet<Guid>>()!;
                Items.RemoveAll(t => gone.Contains(t.Id));
                if (body["order"]?.Deserialize<List<Guid>>() is { } order)
                    Items = Items.OrderBy(t => order.IndexOf(t.Id) is >= 0 and var i ? i : int.MaxValue).ToList();
                Revision++;
            }
            var sent = Items.Select(t => t with { Steps = SupportsSteps ? t.StepList : null }).ToList();
            var state = JsonSerializer.SerializeToNode(new { items = sent, revision = "r" + Revision }, Json)!;
            if (SupportsSteps) state["supportsSteps"] = true;
            if (SupportsOrder) state["supportsOrder"] = true;
            var bytes = JsonSerializer.SerializeToUtf8Bytes(state);
            context.Response.ContentType = "application/json";
            context.Response.OutputStream.Write(bytes);
            context.Response.Close();
        }

        public void Dispose() => _listener.Close();
    }

    internal static void Run(string folder)
    {
        Directory.CreateDirectory(folder);
        using var awabio = new FakeAwabio();
        Guid paper = Guid.NewGuid(), video = Guid.NewGuid(), old = Guid.NewGuid();
        DockStep one = new(Guid.NewGuid(), "One", true), two = new(Guid.NewGuid(), "Two"), three = new(Guid.NewGuid(), "Three");
        var tasksFile = Path.Combine(folder, "tasks.json");
        var stateFile = Path.Combine(folder, "state.json");

        // Exactly what the previous version left on disk: no Steps in either task file, subtasks in dock-details.json.
        List<DockTask> before = [new(paper, "Paper", Waiting: true, Tint: 1), new(video, "Video"), new(old, "Old", Done: DateTimeOffset.UnixEpoch)];
        File.WriteAllText(tasksFile, JsonSerializer.Serialize(before));
        File.WriteAllText(stateFile, JsonSerializer.Serialize(new { items = before, revision = "r0" }, Json));
        Expect(!File.ReadAllText(tasksFile).Contains("Steps"), "the old file format was not reproduced.");
        var details = Path.Combine(folder, "dock-details.json");
        File.WriteAllText(details, JsonSerializer.Serialize(new { Unread = false, Steps = new Dictionary<Guid, DockStep[]> { [paper] = [one, two], [old] = [three] } }));
        var untouched = File.ReadAllText(details);
        awabio.Items = [.. before];

        var store = new TaskStore(tasksFile) { SyncEnabled = true };
        store.AdoptSteps(new DockDetails(details).SavedSteps);
        var sync = new TaskSync(awabio.Address, "test", stateFile);
        void Exchange(Action? during = null)
        {
            var captured = store.Items.ToList();
            var result = Task.Run(() => sync.ExchangeAsync(captured, store.ReadDeletes())).GetAwaiter().GetResult() ?? throw new Exception("Sync: the exchange failed.");
            during?.Invoke();
            store.ApplySync(captured, result.State.Items, result.ReconciledDeletes, result.State.SupportsOrder);
            sync.SaveBaseline(result.State);
        }
        DockTask Here(Guid id) => store.Items.Single(t => t.Id == id);
        DockTask There(Guid id) => awabio.Items.Single(t => t.Id == id);

        // An Awabio that does not know subtasks yet.
        Exchange();
        Expect(awabio.Posts == 0 && store.Steps(paper).SequenceEqual([one, two]), "subtasks were lost or sent to an older Awabio.");
        store.ToggleWaiting(video);
        Exchange();
        Expect(There(video).Waiting && awabio.Refused == 0 && store.Steps(paper).Length == 2, "status did not reach an older Awabio.");

        // The first sync after Awabio learns about subtasks.
        awabio.SupportsSteps = true;
        awabio.Revision++;
        Exchange();
        Expect(There(paper) is { Waiting: true } && There(paper).StepList.SequenceEqual([one, two]) && There(old).StepList.SequenceEqual([three])
            && There(old).Done == DateTimeOffset.UnixEpoch, "existing subtasks were not uploaded as they were.");
        var posts = awabio.Posts;
        Exchange();
        Expect(awabio.Posts == posts, "an unchanged dock kept sending.");

        // Different changes on both sides.
        awabio.Edit(paper, t => t with { Waiting = false, Steps = [one, two with { Done = true }] });
        store.AddStep(paper, "Added here");
        Exchange();
        foreach (var side in new[] { Here(paper), There(paper) })
            Expect(!side.Waiting && side.StepList.Length == 3 && side.StepList[1].Done && side.StepList[2].Title == "Added here", "changes from both sides were not merged.");

        // Ticks, renames, removals and Done from each side.
        store.ToggleStep(paper, one.Id, false);
        store.DeleteStep(old, three.Id);
        awabio.Edit(paper, t => t with { Steps = [t.StepList[0] with { Title = "One, renamed" }, t.StepList[2]] });
        awabio.Edit(video, t => t with { Done = DateTimeOffset.UnixEpoch });
        Exchange();
        foreach (var side in new[] { Here(paper), There(paper) })
            Expect(side.StepList.Length == 2 && side.StepList[0] == one with { Title = "One, renamed", Done = false }, "a tick and a rename of one subtask were not both kept.");
        Expect(There(old).StepList.Length == 0 && Here(video) is { Waiting: true, Done: not null }, "a removal or a completion did not cross over.");

        // Subtasks rearranged here reach Awabio, and an order set there comes back.
        store.MoveStep(paper, store.Steps(paper)[1].Id, store.Steps(paper)[0].Id, below: false);
        var turned = store.Steps(paper).Select(s => s.Id).ToArray();
        Exchange();
        Expect(store.Steps(paper).Select(s => s.Id).SequenceEqual(turned) && There(paper).StepList.Select(s => s.Id).SequenceEqual(turned), "the subtask order did not sync.");
        awabio.Edit(paper, t => t with { Steps = [.. t.StepList.Reverse()] });
        Exchange();
        Expect(store.Steps(paper).Select(s => s.Id).SequenceEqual(turned.Reverse()), "a subtask order from Awabio was not followed.");

        // Something changes here while Awabio is answering, and Awabio has news of its own.
        var fresh = new DockStep(Guid.NewGuid(), "From Awabio");
        awabio.Edit(paper, t => t with { Steps = [.. t.StepList, fresh] });
        Exchange(during: () => store.ToggleStep(paper, one.Id, true));
        Exchange();
        foreach (var side in new[] { Here(paper), There(paper) })
            Expect(side.StepList.Contains(fresh) && side.StepList[0].Done, "a change made during a sync undid one from Awabio.");

        // Deleting a task there removes it here, and it does not come back.
        awabio.Items.RemoveAll(t => t.Id == video);
        awabio.Revision++;
        Exchange();
        Expect(store.Items.All(t => t.Id != video) && awabio.Items.All(t => t.Id != video), "a task deleted in Awabio came back.");
        Expect(new TaskStore(tasksFile).Items.SequenceEqual(store.Items) && File.ReadAllText(details) == untouched, "subtasks did not survive a restart, or the old file changed.");
        // Order: kept here while Awabio cannot store it, sent once it can, then shared both ways.
        List<Guid> Mine() => store.Items.Select(t => t.Id).ToList();
        List<Guid> Theirs() => awabio.Items.Select(t => t.Id).ToList();
        store.Add("Third");
        Exchange();
        store.Move(old, paper, below: false);
        Exchange();
        var arranged = Mine();
        Expect(arranged[0] == old && !arranged.SequenceEqual(Theirs()), "the order was lost or sent to an older Awabio.");
        awabio.SupportsOrder = true;
        awabio.Revision++;
        Exchange();
        Expect(Mine().SequenceEqual(arranged) && Theirs().SequenceEqual(arranged), "the dock order did not reach Awabio.");
        posts = awabio.Posts;
        Exchange();
        Expect(awabio.Posts == posts, "an unchanged order kept being sent.");
        awabio.Items.Reverse();
        awabio.Revision++;
        Exchange();
        Expect(Mine().SequenceEqual(Theirs()) && awabio.Posts == posts, "an order from Awabio was not followed.");
        store.Move(Mine()[2], Mine()[0], below: false);
        arranged = Mine();
        Exchange();
        Expect(Mine().SequenceEqual(arranged) && Theirs().SequenceEqual(arranged), "a new drag did not reach Awabio.");
        Expect(awabio.Refused == 0, "Awabio refused a request.");
    }
}

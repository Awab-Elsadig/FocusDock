using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FocusDock;

// Runs from "FocusDock.exe --self-test report.txt [image folder]" on throwaway data.
internal sealed partial class DockWindow
{
    private static void Expect(bool ok, string problem) { if (!ok) throw new Exception(problem); }

    private static void Click(ButtonBase? button)
    {
        if (button is null) throw new Exception("Control missing.");
        if (button is System.Windows.Controls.CheckBox box) box.IsChecked = box.IsChecked != true;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private TaskRow Row(Guid id) => _list?.Row<TaskRow>(Key("task", id)) ?? throw new Exception("Task row missing.");
    private DoneRow Finished(Guid id) => _list?.Row<DoneRow>(Key("done", id) + _store.Items.Single(t => t.Id == id).Title) ?? throw new Exception("Done row missing.");

    internal void TestInteractions()
    {
        Expect(_view == View.Closed, "Dock did not start closed.");
        Go(View.Open);
        foreach (var font in new[] { Jakarta, JakartaSemi })
            Expect(new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var glyph)
                && glyph.FamilyNames.Values.Any(name => name.Contains("Plus Jakarta Sans")), "Bundled font did not resolve: " + font.Source);
        _composer!.Text = "Edit video"; AddTask();
        _composer!.Text = "Make PDF"; AddTask();
        var video = _store.Active.First(x => !x.Waiting).Id;
        var pdf = _store.Active.Last().Id;

        _store.AddStep(video, "Test step");
        Render();
        var step = _store.Steps(video).Single();
        Expect(_list!.Row<StepRow>(Key("step", step.Id)) is null, "Subtasks must start hidden.");
        Click(Row(video).Steps);
        Click(_list.Row<StepRow>(Key("step", step.Id))!.Box);
        Expect(_store.Steps(video).Single().Done && _store.Active.Any(t => t.Id == video), "Completing a subtask must not complete its task.");
        Click(Row(video).Steps);
        Expect(_list.Row<StepRow>(Key("step", step.Id)) is null, "Subtasks did not hide again.");

        Click(Row(video).Wait);
        Expect(_list.Row<TaskRow>(Key("task", video)) is null, "A waiting task must leave Active.");
        Click(_tabs[1]);
        Click(Row(video).Done);
        Expect(_store.Active.Single().Id == pdf && _store.History.Single().Waiting, "Completing a waiting task failed.");
        Click(_undo);
        Expect(_store.Active.Count() == 2 && _store.Active.First().Waiting, "Undo failed.");
        Click(_tabs[0]);
        Click(Row(pdf).Done);
        Click(_tabs[2]);
        Click(Finished(pdf).Restore);
        Expect(_store.Active.Count() == 2, "Restore failed.");
        Click(_tabs[1]);
        Click(Row(video).Delete);
        Expect(_store.Active.Single().Id == pdf && _store.UndoIsDelete, "Delete removed the wrong task.");
        Click(_undo);
        Expect(_store.Active.First().Id == video && _store.Active.First().Waiting, "Undo delete did not restore order and state.");
        Click(_tabs[0]);
        Click(Row(pdf).Done);
        Click(_tabs[2]);
        Click(Finished(pdf).Delete);
        Expect(!_store.History.Any(), "Deleting from Done failed.");
        Click(_undo);
        Click(Finished(pdf).Restore);

        // Editing titles.
        Click(_tabs[1]);
        Row(video).Caption.Begin();
        Row(video).Caption.Box!.Text = "  Edit the video  ";
        Row(video).Caption.Finish(save: true);
        Expect(_store.Items.Single(x => x.Id == video).Title == "Edit the video", "Renaming a task failed.");
        Row(video).Caption.Begin();
        Row(video).Caption.Box!.Text = "Thrown away";
        Row(video).Caption.Finish(save: false);
        Row(video).Caption.Begin();
        Row(video).Caption.Box!.Text = "   ";
        Row(video).Caption.Finish(save: true);
        Expect(_store.Items.Single(x => x.Id == video).Title == "Edit the video", "A cancelled or empty edit changed the title.");
        _store.RenameStep(video, _store.Steps(video).Single().Id, "Renamed step");
        Expect(_store.Steps(video).Single().Title == "Renamed step", "Renaming a subtask failed.");

        Click(_header);
        Expect(_view == View.Closed && _host.Width == NotchSize.Width, "Close failed.");
        Expect(_count!.Text == "1", "Closed count must leave out waiting tasks.");
        Go(View.Open);
        OnDeactivated(EventArgs.Empty);
        Expect(_view == View.Closed, "Clicking outside did not close the dock.");
        Click(_plus);
        Expect(_view == View.Quick, "Quick add did not open.");
        Click(_quick);
        Expect(_view == View.Closed, "The close button did not close quick add.");
        Click(_plus);
        _composer!.Text = "Quick one";
        Click(_quick);
        Expect(_view == View.Closed && _store.Active.Last().Title == "Quick one", "The add button did not save.");
        _store.Delete(_store.Active.Last().Id);

        var area = new Rect(0, 0, 1600, 900);
        foreach (var (point, edge) in new[] {
            (new Point(400, 5), DockEdge.Top), (new Point(4, 390), DockEdge.Left), (new Point(1590, 580), DockEdge.Right) })
        {
            var snap = DockPlacement.Snap(point, area);
            Expect(snap.Edge == edge, "Nearest edge was not selected.");
            SetPlacement(snap, animate: false);
            Expect(DockPlacement.Read(_placementPath) == snap, "Dock position was not saved.");
            var panel = snap.Position(area, PanelWidth, 300);
            Expect(area.Contains(new Rect(panel, new Size(PanelWidth, 300))), "Open panel is outside its work area.");
        }
    }

    internal string TestMotion(string? images)
    {
        void Shot(string name)
        {
            if (images is null) return;
            const double scale = 2;
            var pixels = new RenderTargetBitmap((int)(ActualWidth * scale), (int)(ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var picture = new DrawingVisual();
            using (var draw = picture.RenderOpen())
            {
                draw.DrawRectangle(Brush("#3A3F48"), null, new Rect(0, 0, ActualWidth, ActualHeight));
                draw.DrawRectangle(new VisualBrush((Visual)Content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, ActualWidth, ActualHeight) }, null, new Rect(0, 0, ActualWidth, ActualHeight));
            }
            pixels.Render(picture);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(pixels));
            Directory.CreateDirectory(images);
            using var file = File.Create(Path.Combine(images, name + ".png"));
            png.Save(file);
        }
        List<double> Watch(Func<double> value, int ms)
        {
            var seen = new List<double>();
            void Tick(object? s, EventArgs e) => seen.Add(value());
            CompositionTarget.Rendering += Tick;
            Pump(TimeSpan.FromMilliseconds(ms));
            CompositionTarget.Rendering -= Tick;
            return seen;
        }
        static int Between(List<double> seen) => seen.Where(v => v > seen.Min() + .5 && v < seen.Max() - .5).Select(v => Math.Round(v, 1)).Distinct().Count();
        static double Jump(List<double> seen) => seen.Zip(seen.Skip(1), (a, b) => Math.Abs(b - a)).DefaultIfEmpty().Max();

        // The running app sets this itself; without it a sync would come back on another thread.
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        SetPlacement(DockPlacement.Default, animate: false);
        Left = -5000;
        Opacity = 0;
        Show();
        Pump(TimeSpan.FromMilliseconds(80));
        Shot("1-closed");
        Click(_plus);
        Pump(TimeSpan.FromMilliseconds(500));
        Expect(Math.Abs(_host.ActualWidth - QuickSize.Width) < 1, "Quick add did not settle.");
        Shot("2-quick-add");
        _composer!.Text = "Call the lab";
        Pump(TimeSpan.FromMilliseconds(300));
        Shot("2-quick-typed");
        _composer.Text = "";
        Go(View.Closed);
        Pump(TimeSpan.FromMilliseconds(400));
        Expect(Math.Abs(_host.ActualWidth - NotchSize.Width) < 1 && Math.Abs(_host.ActualHeight - NotchSize.Height) < 1, "Close did not settle at the notch.");

        // Opening triggers a sync that brings a new task while the panel is still opening.
        var arriving = new DockTask(Guid.NewGuid(), "Task that arrives from Awabio");
        var send = true;
        _exchange = async (items, _) =>
        {
            await System.Threading.Tasks.Task.Delay(150);
            var next = send ? items.Append(arriving).ToList() : items;
            send = false;
            return new TaskSync.Result(new TaskSync.Snapshot(next, "test"), []);
        };
        Go(View.Open);
        Pump(TimeSpan.FromMilliseconds(60));
        Expect(_animating, "Opening did not animate.");
        var arrival = Watch(() => _list!.Slot(Key("task", arriving.Id))?.ActualHeight ?? 0, 900);
        Expect(!Motion.On || Between(arrival) >= 4, "Arriving task popped in instead of growing. Frames: " + Between(arrival));
        Expect(_list!.Row<TaskRow>(Key("task", arriving.Id)) is not null, "Arriving task is not shown.");
        Expect(_list.Slot(Key("task", arriving.Id)) is { Shown: 1, Opacity: 1 }, "Arriving task did not settle.");
        var full = arrival.Max();
        // A second one, to tell first-use delay from ordinary motion.
        var second = arriving with { Id = Guid.NewGuid(), Title = "Second arrival" };
        send = true;
        _exchange = async (items, _) => { await System.Threading.Tasks.Task.Delay(50); return new TaskSync.Result(new TaskSync.Snapshot(items.Append(second).DistinctBy(t => t.Id).ToList(), "test"), []); };
        RefreshFromAwabio();
        var again = Watch(() => _list!.Slot(Key("task", second.Id))?.ActualHeight ?? 0, 600);
        Expect(!Motion.On || Between(again) >= 4, "Second arriving task popped in.");
        _exchange = null;

        foreach (var title in new[] { "Get the Brunei Video Ready", "Optimization Team 2: prepare presentation", "Career: applications by Dec 31" }) _store.Add(title);
        var team = _store.Active.Single(t => t.Title.StartsWith("Optimization")).Id;
        foreach (var name in new[] { "Paper approved", "Collect remaining team notes" }) _store.AddStep(team, name);
        _store.ToggleStep(team, _store.Steps(team)[0].Id, true);
        Render();
        Pump(TimeSpan.FromMilliseconds(500));
        Click(Row(team).Steps);
        var opening = Watch(() => _host.ActualHeight, 450);
        Expect(!Motion.On || Between(opening) >= 4, "Opening subtasks did not animate the panel.");
        Shot("3-open");
        Row(team).Caption.Begin();
        Pump(TimeSpan.FromMilliseconds(300));
        Shot("3-editing");
        Row(team).Caption.Finish(save: false);
        Click(Row(team).AddStep);
        Pump(TimeSpan.FromMilliseconds(500));
        Shot("3-subtask");
        Click(Row(team).AddStep);
        Pump(TimeSpan.FromMilliseconds(400));
        // Drag the second subtask above the first.
        var pair = _store.Steps(team).Select(x => x.Id).ToArray();
        var lower = _list!.Slot(Key("step", pair[1]))!;
        Expect(_list.BeginDrag(lower, new Point(100, VisualTreeHelper.GetOffset(lower).Y + 5)), "Subtask drag did not start.");
        _list.DragTo(new Point(100, -200));
        _list.Release();
        Pump(TimeSpan.FromMilliseconds(400));
        Expect(_store.Steps(team).Select(x => x.Id).SequenceEqual([pair[1], pair[0]]), "Subtask order did not change.");
        Expect(_list.Children.IndexOf(lower) == _list.Children.IndexOf(_list.Slot(Key("task", team))) + 1, "Subtask row did not move under its task.");
        _store.MoveStep(team, pair[1], pair[0], below: true);
        Render();
        Pump(TimeSpan.FromMilliseconds(400));
        Row(team).Caption.Finish(save: false);
        Pump(TimeSpan.FromMilliseconds(100));

        // Drag the task with open subtasks to the top, then drag it back.
        string Order() => string.Join("|", _store.Active.Where(x => !x.Waiting).Select(x => x.Title));
        var before = Order();
        var slot = _list!.Slot(Key("task", team))!;
        var start = new Point(100, VisualTreeHelper.GetOffset(slot).Y + 10);
        Expect(_list.BeginDrag(slot, start), "Drag did not start.");
        _list.DragTo(new Point(100, -40));
        Pump(TimeSpan.FromMilliseconds(300));
        Shot("3-dragging");
        _list.Release();
        // Once dropped, nothing may jump back to where it was.
        var landed = Watch(() => VisualTreeHelper.GetOffset(slot).Y + slot.SlideY, 500);
        Expect(!Motion.On || landed.Max() < 40, "The dropped task jumped back to its old place: " + landed.Max());
        // A sync answers in Awabio's own order, which must not undo the new one.
        var server = _store.Items.OrderByDescending(x => x.Title).ToList();
        _exchange = (items, _) => System.Threading.Tasks.Task.FromResult<TaskSync.Result?>(new TaskSync.Result(new TaskSync.Snapshot(server, "test"), []));
        var ordered = Order();
        RefreshFromAwabio();
        Pump(TimeSpan.FromMilliseconds(200));
        _exchange = null;
        Expect(Order() == ordered, "Sync changed the order: " + Order());
        Expect(Order().StartsWith("Optimization") && _list.Children.IndexOf(slot) == 0 && slot.SlideY == 0 && !_list.Dragging, "Drag to the top failed: " + Order());
        var saved = new TaskStore(Path.Combine(Path.GetDirectoryName(_placementPath)!, "tasks.json")).Active.First(x => !x.Waiting).Id;
        Expect(saved == team, "New order was not saved.");
        Expect(_list.Children.IndexOf(_list.Slot(Key("step", _store.Steps(team)[0].Id))) == 1, "Subtasks did not travel with their task.");
        var other = before.Split('|').TakeWhile(x => !x.StartsWith("Optimization")).Count();
        Expect(_list.BeginDrag(slot, new Point(100, 10)), "Second drag did not start.");
        var target = _list.Children.Cast<Reveal>().Where(x => x.Key.StartsWith("task:") && x != slot).ElementAt(other - 1);
        _list.DragTo(new Point(100, 10 + VisualTreeHelper.GetOffset(target).Y + target.ActualHeight - slot.ActualHeight
            - _store.Steps(team).Sum(s => _list.Slot(Key("step", s.Id))!.ActualHeight)));
        _list.Release();
        Pump(TimeSpan.FromMilliseconds(400));
        Expect(Order() == before, "Drag back down failed: " + Order());
        Click(Row(team).AddStep);
        Click(_tabs[1]);
        var switching = Watch(() => _host.ActualHeight, 400);
        Expect(!Motion.On || Between(switching) >= 4, "Switching tabs did not animate.");
        Shot("3-waiting");
        Click(_tabs[0]);
        Pump(TimeSpan.FromMilliseconds(500));
        Click(Row(arriving.Id).Done);
        Pump(TimeSpan.FromMilliseconds(170));
        Shot("4-completing");
        Pump(TimeSpan.FromMilliseconds(700));
        Expect(_list!.Slot(Key("task", arriving.Id)) is null, "Completed row was not removed.");
        Shot("5-undo");
        Click(_undo);
        // Interrupt it half way, as fast clicking does.
        Pump(TimeSpan.FromMilliseconds(80));
        Click(Row(arriving.Id).Done);
        Pump(TimeSpan.FromMilliseconds(230));
        Click(_undo);
        Pump(TimeSpan.FromMilliseconds(800));
        Expect(_list!.Slot(Key("task", arriving.Id)) is { Shown: 1, Opacity: 1 } && Row(arriving.Id).Done.IsChecked == false, "Interrupted row did not recover.");
        Go(View.Closed);
        Pump(TimeSpan.FromMilliseconds(80));
        Go(View.Open);
        Pump(TimeSpan.FromMilliseconds(700));
        Expect(IsOpen && !_animating && Math.Abs(_host.ActualHeight - PanelRect().Height) < 2, "Interrupted close did not settle open.");

        SetPlacement(new DockPlacement(DockEdge.Right, .4), animate: false);
        Go(View.Closed);
        Pump(TimeSpan.FromMilliseconds(500));
        Shot("6-closed-side");
        Hide();
        return $"arrival: {Between(arrival)} in-between frames, largest step {Jump(arrival):0.0} of {full:0}px; second: {Between(again)} frames, largest step {Jump(again):0.0}px";
    }

    internal void TestRetries()
    {
        int calls = 0;
        bool online = false;
        _syncRetry.Interval = TimeSpan.FromMilliseconds(20);
        _exchange = (items, _) =>
        {
            calls++;
            return System.Threading.Tasks.Task.FromResult(online ? new TaskSync.Result(new TaskSync.Snapshot(items, "test"), []) : null);
        };
        RefreshFromAwabio();
        Pump(TimeSpan.FromMilliseconds(700));
        Expect(calls == 1 + MaxRetries && _syncGaveUp && !_syncRetry.IsEnabled, $"Expected 1 try and {MaxRetries} retries, got {calls} calls.");
        online = true;
        RefreshFromAwabio();
        Pump(TimeSpan.FromMilliseconds(200));
        Expect(calls == 2 + MaxRetries && !_syncGaveUp && !_syncRetry.IsEnabled, "Sync did not recover, or it kept running with nothing to do.");
        _exchange = null;
    }

    private void Pump(TimeSpan duration)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher) { Interval = duration };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}

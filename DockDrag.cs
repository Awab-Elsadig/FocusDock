using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FocusDock;

// Drag a task or a subtask by its row to reorder it. A task takes its open subtasks with it.
internal sealed partial class RowList
{
    private sealed record Block(Guid Id, List<Reveal> Rows, double Top, double Height);

    private List<Block> _blocks = [];
    private int _from, _to;
    private Point _press, _grab;
    private Reveal? _pressed;
    private bool _dropping;
    private DispatcherTimer? _edge;

    // (task moved, task it landed next to, true when it landed below that task)
    internal Action<Guid, Guid, bool>? Moved;
    internal Action<Guid, Guid, Guid, bool>? StepMoved; // (task, subtask moved, subtask it landed next to, below)
    internal Action? Released;
    private Guid? _stepsOf;
    internal bool Dragging { get; private set; }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        _pressed = null;
        // Buttons, checkboxes and text boxes keep their own clicks.
        for (var node = e.OriginalSource as DependencyObject; node is Visual && node != this; node = VisualTreeHelper.GetParent(node))
        {
            if (node is ButtonBase or TextBox) return;
            if (node is Reveal { Child: TaskRow or StepRow } row) { _pressed = row; _press = e.GetPosition(this); return; }
        }
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        var at = e.GetPosition(this);
        if (Dragging) { if (!_dropping) DragTo(at); return; }
        if (_pressed is null || e.LeftButton != MouseButtonState.Pressed) return;
        if (Math.Abs(at.Y - _press.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        if (!BeginDrag(_pressed, _press)) return;
        CaptureMouse();
        Cursor = Cursors.SizeNS;
        _edge = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) => ScrollAtEdge(), Dispatcher);
        DragTo(at);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        _pressed = null;
        if (!Dragging || _dropping) return;
        e.Handled = true;
        Release();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // Something else took the mouse, so put everything back.
        if (Dragging && !_dropping && ReferenceEquals(e.OriginalSource, this)) { _to = _from; Release(); }
    }

    internal bool BeginDrag(Reveal row, Point at)
    {
        if (Dragging || Children.Cast<Reveal>().Any(child => child.Leaving)) return false;
        _blocks = [];
        _stepsOf = null;
        if (row.Child is StepRow) return BeginStepDrag(row, at);
        List<Reveal>? rows = null;
        Guid id = default;
        double top = 0;
        void Close()
        {
            if (rows is not null) _blocks.Add(new Block(id, rows, top, rows.Sum(r => r.ActualHeight)));
        }
        foreach (Reveal child in Children)
        {
            if (child.Key.StartsWith("task:"))
            {
                Close();
                rows = [child];
                id = Guid.Parse(child.Key["task:".Length..]);
                top = VisualTreeHelper.GetOffset(child).Y;
            }
            else rows?.Add(child);
        }
        Close();
        return Lift(row, at);
    }

    // Subtasks only move among the others of the same task.
    private bool BeginStepDrag(Reveal row, Point at)
    {
        var all = Children.Cast<Reveal>().ToList();
        var first = all.IndexOf(row);
        if (first < 0) return false;
        while (first > 0 && all[first - 1].Child is StepRow) first--;
        if (first == 0 || !all[first - 1].Key.StartsWith("task:")) return false;
        _stepsOf = Guid.Parse(all[first - 1].Key["task:".Length..]);
        foreach (var step in all.Skip(first).TakeWhile(child => child.Child is StepRow))
            _blocks.Add(new Block(Guid.Parse(step.Key["step:".Length..]), [step], VisualTreeHelper.GetOffset(step).Y, step.ActualHeight));
        return Lift(row, at);
    }

    private bool Lift(Reveal row, Point at)
    {
        _from = _to = _blocks.FindIndex(block => block.Rows[0] == row);
        if (_from < 0 || _blocks.Count < 2) return false;
        Dragging = true;
        _dropping = false;
        _grab = at;
        foreach (var moving in _blocks[_from].Rows) { SetZIndex(moving, 2); (moving.Child as ToolRow)?.Lift(true); }
        return true;
    }

    internal void DragTo(Point at)
    {
        var mine = _blocks[_from];
        var last = _blocks[^1];
        var shift = Math.Clamp(at.Y - _grab.Y, _blocks[0].Top - mine.Top, last.Top + last.Height - mine.Height - mine.Top);
        foreach (var row in mine.Rows) row.Shift(shift, animate: false);
        // It changes places once its leading edge passes the middle of a neighbour.
        var to = _from;
        for (var i = _from + 1; i < _blocks.Count; i++)
            if (mine.Top + mine.Height + shift > _blocks[i].Top + _blocks[i].Height / 2) to = i;
        for (var i = _from - 1; i >= 0; i--)
            if (mine.Top + shift < _blocks[i].Top + _blocks[i].Height / 2) to = i;
        if (to == _to) return;
        _to = to;
        for (var i = 0; i < _blocks.Count; i++)
        {
            if (i == _from) continue;
            var room = i > _from && i <= to ? -mine.Height : i < _from && i >= to ? mine.Height : 0;
            foreach (var row in _blocks[i].Rows) row.Shift(room);
        }
    }

    internal void Release()
    {
        if (!Dragging || _dropping) return;
        _dropping = true;
        _edge?.Stop();
        _edge = null;
        Cursor = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        var mine = _blocks[_from];
        var rest = _to > _from ? _blocks.Skip(_from + 1).Take(_to - _from).Sum(b => b.Height)
            : -_blocks.Skip(_to).Take(_from - _to).Sum(b => b.Height);
        if (_to == _from) foreach (var other in _blocks.Where(b => b != mine)) foreach (var row in other.Rows) row.Shift(0);
        foreach (var row in mine.Rows.Skip(1)) row.Shift(rest);
        mine.Rows[0].Shift(rest, done: Settle);
    }

    // Reorders the real rows and clears the temporary offsets in one step, so nothing jumps.
    private void Settle()
    {
        var mine = _blocks[_from];
        var target = _blocks[_to];
        var order = _blocks.ToList();
        order.RemoveAt(_from);
        order.Insert(_to, mine);
        var at = Children.IndexOf(_blocks[0].Rows[0]);
        var rows = order.SelectMany(block => block.Rows).ToList();
        foreach (var row in rows) Children.Remove(row);
        foreach (var row in rows)
        {
            Children.Insert(at++, row);
            row.Shift(0, animate: false);
            SetZIndex(row, 0);
            (row.Child as ToolRow)?.Lift(false);
        }
        // Lay out now, so the refresh that follows doesn't slide the rows in from their old places.
        UpdateLayout();
        var moved = _from != _to;
        var below = _to > _from;
        Dragging = _dropping = false;
        if (moved && _stepsOf is Guid task) StepMoved?.Invoke(task, mine.Id, target.Id, below);
        else if (moved) Moved?.Invoke(mine.Id, target.Id, below);
        Released?.Invoke();
    }

    private void ScrollAtEdge()
    {
        var parent = VisualTreeHelper.GetParent(this);
        while (parent is not null and not ScrollViewer) parent = VisualTreeHelper.GetParent(parent);
        if (parent is not ScrollViewer view) return;
        var y = Mouse.GetPosition(view).Y;
        var step = y < 24 ? -6 : y > view.ActualHeight - 24 ? 6 : 0;
        if (step == 0) return;
        view.ScrollToVerticalOffset(view.VerticalOffset + step);
        view.UpdateLayout();
        DragTo(Mouse.GetPosition(this));
    }
}

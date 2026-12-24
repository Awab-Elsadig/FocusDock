using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace FocusDock;

// What the dock shows: the closed notch, the quick add box, and the open list.
internal sealed partial class DockWindow
{
    private enum View { Closed, Quick, Open }

    private readonly Grid _stage = new();
    private readonly HashSet<Guid> _openSteps = new();
    private View _view;
    private bool IsOpen => _view == View.Open;
    private enum Tab { Active, Waiting, Done }
    private Tab _tab;
    private bool _justCompleted;
    private Button[] _tabs = [];
    private readonly TranslateTransform _pill = new();
    private Reveal? _entry;
    private Border? _frame;
    private ScrollViewer? _scroll;
    private Button? _quick;
    private Guid? _addStepFor;
    private string _draft = "";
    private Button? _header, _plus, _undo;
    private TextBlock? _count;
    private Border? _dot;
    private TextBox? _composer;
    private RowList? _list;
    private Reveal? _toast, _notice;
    private DateTimeOffset? _toastFor;
    private string? _noticeText;

    private static string Key(string kind, Guid id) => kind + ":" + id;
    private bool OnSide => _placement.Edge != DockEdge.Top;
    private Size NotchSize => OnSide ? new Size(32, 81) : new Size(85, 28);
    private static Size QuickSize => new(Math.Min(280, ExpandedWidth), 46);

    private void Go(View to)
    {
        if (_view == to) return;
        Keyboard.ClearFocus(); // saves a title being edited
        var animate = IsLoaded && IsVisible && Motion.On;
        var from = HostRect();
        var old = _layout;
        StopMotion();
        _view = to;
        if (IsOpen) _tab = Tab.Active;
        _addStepFor = null;
        try { if (IsOpen) _details.ReadUpdates(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        // Hold the panel at its current size while the new content is built, so no full-size frame shows.
        if (animate) { _animating = true; _host.Width = from.Width; _host.Height = from.Height; _host.Margin = Inset(from); }
        Build(animate ? old : null);
        if (animate)
        {
            if (old is not null)
            {
                old.IsHitTestVisible = false;
                Motion.To(old, OpacityProperty, 0, 110, done: () => { if (!ReferenceEquals(old, _layout)) _stage.Children.Remove(old); });
            }
            _layout!.Opacity = 0;
            Motion.To(_layout, OpacityProperty, 1, 180, delay: 70);
            Morph(from, TargetRect(), to == View.Closed ? CollapseMotion : ExpandMotion,
                to == View.Closed ? new CubicEase { EasingMode = EasingMode.EaseInOut } : new QuinticEase { EasingMode = EasingMode.EaseOut }, () =>
                {
                    _animating = false;
                    Place();
                    ClearMotion();
                    if (_renderPending) Render();
                });
        }
        if (to == View.Quick) FocusComposer();
        if (IsOpen) RefreshFromAwabio();
    }

    private void Build(FrameworkElement? fading = null)
    {
        _header = _plus = _undo = null; _count = null; _dot = null; _composer = null; _list = null;
        _toast = _notice = _entry = null; _frame = null; _scroll = null; _quick = null; _tabs = []; _toastFor = null; _noticeText = null;
        foreach (var child in _stage.Children.Cast<UIElement>().Where(child => !ReferenceEquals(child, fading)).ToArray())
            _stage.Children.Remove(child);
        var layout = _view switch { View.Open => BuildOpen(), View.Quick => BuildQuick(), _ => BuildNotch() };
        layout.HorizontalAlignment = HorizontalAlignment.Left;
        layout.VerticalAlignment = VerticalAlignment.Top;
        _layout = layout;
        _stage.Children.Add(layout);
        _shell.CornerRadius = _shadow.CornerRadius = new CornerRadius(IsOpen ? 18 : 14);
        layout.SizeChanged += (_, _) => { if (IsOpen && ReferenceEquals(layout, _layout)) Place(); };
        Fill();
        Reposition();
    }

    // Updates what is on screen in place. Waits if the dock is in the middle of opening or closing.
    private void Render()
    {
        if (_animating || _list?.Dragging == true) { _renderPending = true; return; }
        _renderPending = false;
        Fill();
    }

    private RowList NewList() => new()
    {
        Moved = (id, target, below) => Apply(() => _store.Move(id, target, below)),
        StepMoved = (task, step, target, below) => Apply(() => _store.MoveStep(task, step, target, below)),
        Released = () => { if (_renderPending) Render(); }
    };

    private void Fill()
    {
        if (_view == View.Closed) FillNotch();
        else if (IsOpen) FillList();
    }

    private FrameworkElement BuildNotch()
    {
        var bar = new StackPanel { Orientation = OnSide ? Orientation.Vertical : Orientation.Horizontal };
        _header = Command("0", () => Go(View.Open), "Open Focus Dock", transparent: true, icon: "dock", vertical: OnSide);
        _count = (TextBlock)((StackPanel)_header.Content).Children[1];
        _count.Foreground = Ink;
        _header.Width = OnSide ? 30 : 52; _header.Height = OnSide ? 50 : 26;
        _header.ToolTip = "Click to open · Drag to move";
        WireDrag(_header);
        _plus = Command("", () => Go(View.Quick), "Add a task", transparent: true, icon: "plus");
        _plus.Width = 30; _plus.Height = OnSide ? 28 : 26;
        _plus.ToolTip = "Add a task";
        _header.Padding = _plus.Padding = new Thickness(0);
        _header.ContextMenu = BuildMenu();
        _plus.ContextMenu = BuildMenu();
        _dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Brush("#89D8FF"), Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0), IsHitTestVisible = false };
        var main = new Grid();
        main.Children.Add(_header); main.Children.Add(_dot);
        bar.Children.Add(main);
        bar.Children.Add(new Border { Background = BorderTone, Width = OnSide ? 16 : 1, Height = OnSide ? 1 : 14, VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(_plus);
        return bar;
    }

    private void FillNotch()
    {
        if (_count is null || _dot is null || _header is null) return;
        Motion.Say(_count, _store.Active.Count(t => !t.Waiting).ToString());
        Motion.To(_dot, OpacityProperty, _details.Unread ? 1 : 0, 200);
        AutomationProperties.SetHelpText(_header, _details.Unread ? "New Focus Dock update. Open the dock to clear." : "");
    }

    // A box with one button beside it: close while it is empty, add once something is typed.
    private FrameworkElement BuildQuick()
    {
        var box = Input(_draft, "New task", "New task", out _composer);
        var input = _composer;
        void Submit() { if (AddTask()) Go(_error is null ? View.Closed : View.Open); }
        var button = _quick = Command("", () => { if (string.IsNullOrWhiteSpace(_draft)) Go(View.Closed); else Submit(); }, "Close", transparent: true);
        button.Width = button.Height = 32;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(4, 0, 0, 0);
        bool? typed = null;
        void Dress()
        {
            var now = !string.IsNullOrWhiteSpace(input.Text);
            if (now == typed) return;
            var changed = typed is not null;
            typed = now;
            button.Content = Icons.Mark(now ? "done" : "close", now ? Blue : Muted, 15);
            button.Background = now ? Brush("#22355C") : Brushes.Transparent;
            button.ToolTip = now ? "Add task" : "Close";
            AutomationProperties.SetName(button, now ? "Add task" : "Close");
            if (changed) { button.Opacity = .2; Motion.To(button, OpacityProperty, 1, 180); }
        }
        input.TextChanged += (_, _) => { _draft = input.Text; Dress(); };
        input.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            Submit();
        };
        Dress();
        var row = new DockPanel { Width = QuickSize.Width - 14, Margin = new Thickness(6) };
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(box);
        return row;
    }

    private FrameworkElement TabBar()
    {
        var width = (ExpandedWidth - 2 - 20 - 6) / 3;
        var names = new[] { Tab.Active, Tab.Waiting, Tab.Done };
        var grid = new Grid();
        var pill = new Border { Width = width, Background = Raised, CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransform = _pill };
        _pill.BeginAnimation(TranslateTransform.XProperty, null);
        _pill.X = width * (int)_tab;
        var buttons = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        _tabs = names.Select(tab =>
        {
            var button = Command("", () => SwitchTab(tab), tab + " tasks", transparent: true);
            button.Height = 28; button.Padding = new Thickness(0);
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            line.Children.Add(Text(tab.ToString(), tab == _tab ? Ink : Muted, 12));
            var count = Text("", Muted, 11.5);
            count.Margin = new Thickness(5, 0, 0, 0);
            line.Children.Add(count);
            button.Content = line;
            buttons.Children.Add(button);
            return button;
        }).ToArray();
        grid.Children.Add(pill);
        grid.Children.Add(buttons);
        return new Border { Background = Well, CornerRadius = new CornerRadius(12), Padding = new Thickness(3), Margin = new Thickness(0, 0, 0, 6), Child = grid };
    }

    private void SwitchTab(Tab tab)
    {
        if (tab == _tab || _scroll is null || _frame is null || _entry is null) return;
        var from = _frame.ActualHeight;
        _tab = tab;
        _addStepFor = null;
        Motion.To(_pill, TranslateTransform.XProperty, (ExpandedWidth - 2 - 20 - 6) / 3 * (int)tab, 220);
        _frame.BeginAnimation(HeightProperty, null);
        _frame.Height = double.NaN;
        _scroll.Content = _list = NewList();
        _entry.Show(tab == Tab.Active);
        Render();
        if (!Motion.On || !_frame.IsLoaded || _animating) return;
        _list.Measure(new Size(ExpandedWidth - 22, double.PositiveInfinity));
        var frame = _frame;
        var list = _list;
        frame.Height = from;
        frame.ClipToBounds = true;
        Motion.To(frame, HeightProperty, Math.Min(list.DesiredSize.Height, _scroll.MaxHeight), 220, done: () =>
        {
            if (!ReferenceEquals(list, _list)) return;
            frame.BeginAnimation(HeightProperty, null);
            frame.Height = double.NaN;
            frame.ClipToBounds = false;
        });
        list.Opacity = 0;
        Motion.To(list, OpacityProperty, 1, 200);
    }

    private FrameworkElement BuildOpen()
    {
        var layout = new StackPanel { Width = ExpandedWidth - 2 };
        _header = Command("", () => Go(View.Closed), "Close Focus Dock", transparent: true);
        _header.Template = HeaderTemplate;
        _header.Height = 38; _header.Padding = new Thickness(0);
        _header.ContextMenu = BuildMenu();
        var bar = new DockPanel { Width = ExpandedWidth - 2, Height = 38, Background = Brushes.Transparent };
        var chevron = Icons.Mark(_placement.Edge == DockEdge.Left ? "left" : _placement.Edge == DockEdge.Right ? "right" : "up", Muted, 16);
        chevron.Margin = new Thickness(0, 0, 18, 0);
        DockPanel.SetDock(chevron, Dock.Right);
        bar.Children.Add(chevron);
        var heading = Text("Focus Dock", Ink, 14.5);
        heading.FontFamily = JakartaSemi;
        heading.Margin = new Thickness(18, 0, 0, 0);
        heading.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(heading);
        _header.Content = bar;
        WireDrag(_header);
        layout.Children.Add(_header);

        var body = new StackPanel { Margin = new Thickness(10, 0, 10, 8) };
        layout.Children.Add(body);
        body.Children.Add(TabBar());
        var entry = Input(_draft, "Add a task", "New task", out _composer);
        var input = _composer;
        body.Children.Add(_entry = new Reveal(WithButtons(entry, input, () => { if (AddTask()) input.Text = _draft; }, "Add task"), shown: _tab == Tab.Active));
        input.TextChanged += (_, _) => _draft = input.Text;
        input.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            if (AddTask()) input.Text = _draft;
        };
        _list = NewList();
        _scroll = new ScrollViewer
        {
            Template = Theme.Scroll, Content = _list, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(110, Math.Min(500, SystemParameters.WorkArea.Height * 0.65))
        };
        body.Children.Add(_frame = new Border { Child = _scroll, Margin = new Thickness(0, 6, 0, 0) });
        body.Children.Add(_toast = new Reveal(shown: false));
        body.Children.Add(_notice = new Reveal(shown: false));
        return layout;
    }

    private void FillList()
    {
        if (_list is null) return;
        var rows = new List<RowSpec>();
        var active = _store.Active.Where(t => !t.Waiting).ToArray();
        var waiting = _store.Active.Where(t => t.Waiting).ToArray();
        var history = _store.History.ToArray();
        var counts = new[] { active.Length, waiting.Length, history.Length };
        for (var i = 0; i < _tabs.Length; i++)
        {
            var labels = ((StackPanel)_tabs[i].Content).Children;
            ((TextBlock)labels[0]).Foreground = i == (int)_tab ? Ink : Muted;
            Motion.Say((TextBlock)labels[1], counts[i] == 0 ? "" : counts[i].ToString());
        }
        if (counts[(int)_tab] == 0)
        {
            var nothing = _tab switch { Tab.Active => "Nothing active. Add a task above.", Tab.Waiting => "Nothing waiting.", _ => "Nothing completed yet." };
            rows.Add(new("empty" + _tab, () => Empty(nothing), _ => { }));
        }
        if (_tab == Tab.Active) foreach (var task in active) AddTaskRows(rows, task);
        else if (_tab == Tab.Waiting) foreach (var task in waiting) AddTaskRows(rows, task);
        else foreach (var task in history)
            rows.Add(new(Key("done", task.Id) + task.Title, () => new DoneRow(task, () => Apply(() => _store.Restore(task.Id)),
                () => Apply(() => _store.Delete(task.Id), undoable: true)), _ => { }));
        // A finished task keeps its tick on screen for a moment before its row closes.
        _list.Sync(rows, _justCompleted ? 190 : 0);
        _justCompleted = false;
        FillToast();
        var notice = _error ?? (_syncGaveUp ? "Couldn’t reach Awabio. Your changes are saved here and will be sent next time you open the dock." : null);
        if (_notice is not null && notice != _noticeText)
        {
            _noticeText = notice;
            if (notice is not null)
            {
                var text = Text(notice, _error is null ? Muted : Brush("#FFB7BC"), 11.5, wrap: true);
                text.Margin = new Thickness(8, 8, 8, 2);
                _notice.Child = text;
            }
            _notice.Show(notice is not null);
        }
    }

    private void AddTaskRows(List<RowSpec> rows, DockTask task)
    {
        var id = task.Id;
        var steps = task.StepList;
        var open = _openSteps.Contains(id) && (steps.Length > 0 || _addStepFor == id);
        rows.Add(new(Key("task", id), () => new TaskRow(task,
            done: () => { _justCompleted = true; Apply(() => _store.Complete(id), undoable: true); },
            rename: title => Apply(() => _store.Rename(id, title)),
            wait: () => Apply(() => _store.ToggleWaiting(id)),
            addStep: () => { _addStepFor = _addStepFor == id ? null : id; _openSteps.Add(id); Render(); },
            delete: () => Apply(() => _store.Delete(id), undoable: true),
            steps: () =>
            {
                if (!_openSteps.Remove(id)) _openSteps.Add(id);
                else if (_addStepFor == id) _addStepFor = null;
                Render();
            }), row => ((TaskRow)row).Update(task, steps, open)));
        if (!open) return;
        foreach (var step in steps)
            rows.Add(new(Key("step", step.Id), () => new StepRow(step,
                value => Apply(() => _store.ToggleStep(id, step.Id, value)),
                () => Apply(() => _store.DeleteStep(id, step.Id)),
                title => Apply(() => _store.RenameStep(id, step.Id, title))), row => ((StepRow)row).Update(step)));
        if (_addStepFor == id && steps.Length < TaskStore.StepLimit)
            rows.Add(new(Key("add", id), () => StepInput(id, task.Title), _ => { }));
    }

    private FrameworkElement StepInput(Guid id, string title)
    {
        var input = Input("", "Add a subtask", "New subtask for " + title, out var field);
        void Submit()
        {
            if (string.IsNullOrWhiteSpace(field.Text)) return;
            var text = field.Text;
            field.Text = "";
            Apply(() => _store.AddStep(id, text));
        }
        var box = WithButtons(input, field, Submit, "Add subtask", () => { _addStepFor = null; Render(); });
        box.Margin = new Thickness(28, 3, 2, 5);
        field.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            Submit();
        };
        field.Loaded += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => Keyboard.Focus(field));
        return box;
    }

    private void FillToast()
    {
        if (_toast is null) return;
        DateTimeOffset? wanted = _undoVisible && _store.CanUndo ? _undoExpiresAt : null;
        if (wanted == _toastFor) return;
        _toastFor = wanted;
        if (wanted is { } until)
        {
            _toast.Child = UndoToast(TimeSpan.FromMilliseconds(Math.Max(1, (until - DateTimeOffset.UtcNow).TotalMilliseconds)));
            _toast.Show(true);
        }
        else _toast.Show(false);
    }

    // Puts an add button beside a text box once something is typed, and a close button if there is one to close.
    private static DockPanel WithButtons(FrameworkElement input, TextBox field, Action submit, string name, Action? close = null)
    {
        var row = new DockPanel();
        void Side(Button button)
        {
            button.Focusable = false; // the text box keeps the keyboard
            button.Margin = new Thickness(2, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
        }
        if (close is not null) Side(IconButton("close", close, "Close", "Close"));
        var add = IconButton("done", submit, name, name, lit: false);
        add.Visibility = string.IsNullOrWhiteSpace(field.Text) ? Visibility.Collapsed : Visibility.Visible;
        field.TextChanged += (_, _) =>
        {
            var show = string.IsNullOrWhiteSpace(field.Text) ? Visibility.Collapsed : Visibility.Visible;
            if (add.Visibility == show) return;
            add.Visibility = show;
            add.Opacity = 0;
            Motion.To(add, OpacityProperty, 1, 160);
        };
        Side(add);
        row.Children.Add(input);
        return row;
    }

    private static Grid Input(string text, string hint, string name, out TextBox box)
    {
        var field = box = new TextBox
        {
            Text = text, MaxLength = 120, Height = 32, Template = Theme.Composer, Padding = new Thickness(10, 0, 10, 0),
            VerticalContentAlignment = VerticalAlignment.Center, Foreground = Ink, Background = Well, BorderBrush = BorderTone, CaretBrush = Ink
        };
        AutomationProperties.SetName(field, name);
        var ghost = Text(hint, Muted, 12.5);
        ghost.Margin = new Thickness(14, 0, 6, 0);
        ghost.VerticalAlignment = VerticalAlignment.Center;
        ghost.IsHitTestVisible = false;
        ghost.Opacity = text.Length == 0 ? 1 : 0;
        field.TextChanged += (_, _) => Motion.To(ghost, OpacityProperty, field.Text.Length == 0 ? 1 : 0, field.Text.Length == 0 ? 160 : 60);
        var grid = new Grid();
        grid.Children.Add(field);
        grid.Children.Add(ghost);
        return grid;
    }
}

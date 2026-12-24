using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FocusDock;

// One place for motion, so everything in the dock moves the same way.
internal static class Motion
{
    internal static readonly IEasingFunction Out = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction InOut = new CubicEase { EasingMode = EasingMode.EaseInOut };
    internal const double RowTime = 260;
    internal const double Pace = .8; // one knob for how fast everything moves
    internal static bool On => SystemParameters.ClientAreaAnimation;

    internal static void To<T>(T target, DependencyProperty property, double to, double ms, double delay = 0, bool inOut = false, Action? done = null)
        where T : DependencyObject, IAnimatable
    {
        if (!On) { target.BeginAnimation(property, null); target.SetValue(property, to); done?.Invoke(); return; }
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms * Pace))
            { BeginTime = TimeSpan.FromMilliseconds(delay * Pace), EasingFunction = inOut ? InOut : Out };
        if (done is not null) animation.Completed += (_, _) => done();
        target.BeginAnimation(property, animation);
    }

    internal static void Tint(SolidColorBrush brush, Color to, bool animate = true, double ms = 160)
    {
        if (animate && On) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(ms * Pace)) { EasingFunction = Out });
        else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to; }
    }

    // Changes a label with a short fade instead of a hard swap.
    internal static void Say(TextBlock label, string text)
    {
        if (label.Text == text) return;
        label.Text = text;
        if (On && label.IsLoaded)
            label.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.15, 1, TimeSpan.FromMilliseconds(240 * Pace)) { EasingFunction = Out });
    }
}

// Opens and closes the space its child takes, so nothing around it jumps.
internal sealed class Reveal : Decorator
{
    internal static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(Reveal),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));
    private readonly TranslateTransform _slide = new();
    private int _turn;
    internal string Key = "";
    internal bool Leaving;
    internal double Shown => (double)GetValue(ShownProperty);
    internal double SlideY => _slide.Y;

    internal Reveal(UIElement? child = null, bool shown = true)
    {
        Child = child;
        RenderTransform = _slide;
        if (!shown) { SetValue(ShownProperty, 0d); Opacity = 0; }
    }

    protected override Size MeasureOverride(Size limit)
    {
        if (Child is null) return default;
        Child.Measure(new Size(limit.Width, double.PositiveInfinity));
        return new Size(Child.DesiredSize.Width, Child.DesiredSize.Height * Shown);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new Rect(0, 0, size.Width, Child.DesiredSize.Height));
        return size;
    }

    protected override Geometry? GetLayoutClip(Size size) => Shown < 1 ? new RectangleGeometry(new Rect(size)) : null;

    internal void Show(bool on, double delay = 0, Action? done = null)
    {
        var turn = ++_turn;
        IsHitTestVisible = on;
        // Appear: make room, then fade in. Leave: fade out while the gap closes.
        Motion.To(this, OpacityProperty, on ? 1 : 0, on ? Motion.RowTime : Motion.RowTime * .6, delay + (on ? 70 : 0));
        Motion.To(this, ShownProperty, on ? 1 : 0, Motion.RowTime, delay, inOut: !on, done: () => { if (turn == _turn) done?.Invoke(); });
    }

    // Holds the row away from its place while something is being dragged.
    internal void Shift(double y, bool animate = true, Action? done = null)
    {
        if (animate) { Motion.To(_slide, TranslateTransform.YProperty, y, 160, done: done); return; }
        _slide.BeginAnimation(TranslateTransform.YProperty, null);
        _slide.Y = y;
        done?.Invoke();
    }

    internal void SlideFrom(double offset)
    {
        if (!Motion.On) return;
        _slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(offset, 0, TimeSpan.FromMilliseconds((Motion.RowTime + 40) * Motion.Pace)) { EasingFunction = Motion.Out });
    }
}

internal sealed record RowSpec(string Key, Func<FrameworkElement> Make, Action<FrameworkElement> Update);

// Keeps the same row elements between refreshes and animates only what was added, removed or moved.
internal sealed partial class RowList : StackPanel
{
    private readonly Dictionary<string, Reveal> _rows = new();

    internal T? Row<T>(string key) where T : FrameworkElement =>
        _rows.TryGetValue(key, out var row) && !row.Leaving ? row.Child as T : null;
    internal Reveal? Slot(string key) => _rows.GetValueOrDefault(key);

    internal void Sync(IReadOnlyList<RowSpec> specs, double leaveDelay = 0)
    {
        var animate = Motion.On && IsLoaded;
        double Y(Reveal row) => VisualTreeHelper.GetOffset(row).Y;
        var old = Children.Cast<Reveal>().ToList();
        var before = old.ToDictionary(row => row, row => Y(row) + row.SlideY);
        var added = new List<Reveal>();
        var revived = new List<Reveal>();
        var order = new List<Reveal>();
        foreach (var spec in specs)
        {
            if (!_rows.TryGetValue(spec.Key, out var row))
            {
                _rows[spec.Key] = row = new Reveal(spec.Make(), shown: !animate) { Key = spec.Key };
                added.Add(row);
            }
            else if (row.Leaving) { row.Leaving = false; revived.Add(row); }
            spec.Update((FrameworkElement)row.Child);
            order.Add(row);
        }

        var wanted = order.ToHashSet();
        var leaving = new List<Reveal>();
        for (var i = 0; i < old.Count; i++)
        {
            var row = old[i];
            if (wanted.Contains(row)) continue;
            if (!animate) { _rows.Remove(row.Key); continue; }
            if (!row.Leaving) { row.Leaving = true; leaving.Add(row); }
            // A leaving row closes where it was: straight after the row that was above it.
            order.Insert(i == 0 ? 0 : order.IndexOf(old[i - 1]) + 1, row);
        }

        if (!animate) foreach (var row in old.Where(row => !wanted.Contains(row))) Children.Remove(row);
        for (var i = 0; i < order.Count; i++)
        {
            if (i < Children.Count && ReferenceEquals(Children[i], order[i])) continue;
            Children.Remove(order[i]);
            Children.Insert(i, order[i]);
        }
        if (!animate) return;

        UpdateLayout();
        Reveal? furthest = null;
        double most = .5;
        foreach (var (row, y) in before)
        {
            SetZIndex(row, 0);
            var offset = y - Y(row);
            if (Math.Abs(offset - row.SlideY) <= .5) continue;
            row.SlideFrom(offset);
            if (Math.Abs(offset) > most) { most = Math.Abs(offset); furthest = row; }
        }
        if (furthest is not null) SetZIndex(furthest, 1);
        foreach (var row in added) { row.Show(true); (row.Child as TaskRow)?.Flash(); }
        foreach (var row in revived) row.Show(true);
        foreach (var row in leaving)
            row.Show(false, leaveDelay, () =>
            {
                if (!row.Leaving) return;
                Children.Remove(row);
                _rows.Remove(row.Key);
            });
    }
}

// A row whose action buttons are always visible in their own space, so nothing covers the text.
internal class ToolRow : Border
{
    protected readonly SolidColorBrush Fill = new(Color.FromArgb(0, 0x18, 0x1F, 0x2C));
    protected readonly DockPanel Line = new() { LastChildFill = true };
    protected readonly Grid Main = new();
    internal ToolRow()
    {
        Background = Fill; CornerRadius = new CornerRadius(9);
        Margin = new Thickness(0, 1, 0, 1); MinHeight = 32;
        Child = Line;
        MouseEnter += (_, _) => Shade();
        MouseLeave += (_, _) => Shade();
    }

    // Call before adding anything else to the row, so the buttons sit at its end.
    protected void SetTools(params Button[] tools)
    {
        var strip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) };
        foreach (var tool in tools) strip.Children.Add(tool);
        DockPanel.SetDock(strip, Dock.Right);
        Line.Children.Insert(0, strip);
    }

    private bool _lifted;

    internal void Lift(bool on)
    {
        _lifted = on;
        Shade();
    }

    protected void Shade() => Motion.Tint(Fill,
        _lifted ? Color.FromRgb(0x22, 0x2B, 0x3B) : Color.FromArgb((byte)(IsMouseOver ? 255 : 0), 0x18, 0x1F, 0x2C), IsLoaded);

}

// A title that turns into a text box when clicked. Enter or clicking elsewhere saves, Escape cancels.
internal sealed class TitleText : Grid
{
    internal const string Editing = "edit";
    private readonly Action<string> _save;
    private bool _pressed;
    internal readonly TextBlock Label;
    internal TextBox? Box { get; private set; }

    internal TitleText(string text, Brush color, Action<string> save)
    {
        _save = save;
        Label = DockWindow.Text(text, color, 12.5, wrap: true);
        Label.Margin = new Thickness(33, 5, 4, 5);
        Label.VerticalAlignment = VerticalAlignment.Center;
        // Only the words are clickable, so the empty part of the row is still free to drag.
        Label.HorizontalAlignment = HorizontalAlignment.Left;
        Label.Cursor = Cursors.IBeam;
        Label.MouseLeftButtonDown += (_, _) => _pressed = true;
        Label.MouseLeave += (_, _) => _pressed = false;
        Label.MouseLeftButtonUp += (_, e) =>
        {
            if (!_pressed) return;
            _pressed = false;
            e.Handled = true;
            Begin();
        };
        Children.Add(Label);
    }

    internal void Begin()
    {
        if (Box is not null) return;
        var box = Box = new TextBox
        {
            Text = Label.Text, MaxLength = 120, Tag = Editing, TextWrapping = TextWrapping.Wrap, FontSize = 12.5,
            Template = Theme.Composer, Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(26, 1, 0, 1),
            Foreground = DockWindow.Ink, Background = DockWindow.Well, BorderBrush = DockWindow.BorderTone, CaretBrush = DockWindow.Ink,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(box, "Edit " + Label.Text);
        box.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            Finish(save: e.Key == Key.Enter);
        };
        box.LostKeyboardFocus += (_, _) => Finish(save: true);
        box.Loaded += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
        {
            Keyboard.Focus(box);
            box.CaretIndex = box.Text.Length;
        });
        Label.Visibility = Visibility.Hidden;
        var panel = new DockPanel { Margin = box.Margin, VerticalAlignment = VerticalAlignment.Center };
        box.Margin = default;
        foreach (var (icon, name, save) in new[] { ("close", "Cancel edit", false), ("done", "Save", true) })
        {
            var button = DockWindow.IconButton(icon, () => Finish(save), name, name);
            button.Focusable = false; // clicking must not save before "cancel" is heard
            button.Margin = new Thickness(2, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
        }
        panel.Children.Add(box);
        Children.Add(panel);
    }

    internal void Finish(bool save)
    {
        if (Box is not { } box) return;
        Box = null;
        var text = box.Text.Trim();
        Children.Remove((UIElement)box.Parent);
        Label.Visibility = Visibility.Visible;
        if (!save || text.Length == 0 || text == Label.Text) return;
        Label.Text = text;
        _save(text);
    }
}

internal sealed class TaskRow : ToolRow
{
    private readonly SolidColorBrush _ink = new(((SolidColorBrush)DockWindow.Ink).Color);
    internal readonly TitleText Caption;
    private readonly TextBlock _title, _tally;
    private readonly RotateTransform _turn = new();
    private readonly Border _glow = new() { Background = DockWindow.Blue, CornerRadius = new CornerRadius(8), Opacity = 0, IsHitTestVisible = false };
    private bool _waiting;
    internal readonly CheckBox Done;
    internal readonly Button Wait, AddStep, Delete, Steps;

    internal TaskRow(DockTask task, Action done, Action<string> rename, Action wait, Action addStep, Action delete, Action steps)
    {
        Caption = new TitleText(task.Title, _ink, rename);
        _title = Caption.Label;
        _title.FontFamily = DockWindow.JakartaSemi;
        Done = DockWindow.Box(false, "Complete task " + task.Title, value =>
        {
            if (!value) return;
            Motion.To(_title, OpacityProperty, .55, 200);
            done();
        });
        Done.HorizontalAlignment = HorizontalAlignment.Left;
        AddStep = DockWindow.IconButton("plus", addStep, "Add a subtask to " + task.Title, "Add subtask");
        Wait = DockWindow.IconButton("wait", wait, "Mark waiting: " + task.Title, "Move to Waiting");
        Delete = DockWindow.IconButton("trash", delete, "Delete " + task.Title, "Delete task", danger: true);
        SetTools(AddStep, Wait, Delete);

        _tally = DockWindow.Text("", DockWindow.Muted, 11.5);
        _tally.VerticalAlignment = VerticalAlignment.Center;
        var chevron = Icons.Mark("right", DockWindow.Muted, 13);
        chevron.RenderTransformOrigin = new Point(.5, .5);
        chevron.RenderTransform = _turn;
        chevron.Margin = new Thickness(2, 0, 0, 0);
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        pair.Children.Add(_tally); pair.Children.Add(chevron);
        Steps = DockWindow.Command("", steps, "Subtasks of " + task.Title, transparent: true);
        Steps.Content = pair;
        Steps.Height = 26; Steps.Padding = new Thickness(6, 0, 4, 0); Steps.Margin = new Thickness(0, 0, 2, 0);
        DockPanel.SetDock(Steps, Dock.Right);
        Line.Children.Insert(1, Steps);
        Main.Children.Add(_glow);
        Main.Children.Add(Caption);
        Main.Children.Add(Done);
        Line.Children.Add(Main);
    }

    internal void Update(DockTask task, DockStep[] steps, bool open)
    {
        Motion.Say(_title, task.Title);
        Done.IsChecked = false;
        _title.BeginAnimation(OpacityProperty, null);
        _title.Opacity = 1;
        if (_waiting != task.Waiting)
        {
            _waiting = task.Waiting;
            DockWindow.SetIcon(Wait, _waiting ? "play" : "wait");
            Wait.ToolTip = _waiting ? "Resume" : "Move to Waiting";
            AutomationProperties.SetName(Wait, (_waiting ? "Resume " : "Mark waiting: ") + task.Title);
        }
        AddStep.Visibility = steps.Length < TaskStore.StepLimit ? Visibility.Visible : Visibility.Hidden;
        Appear(Steps, steps.Length > 0);
        if (steps.Length > 0) Motion.Say(_tally, $"{steps.Count(step => step.Done)}/{steps.Length}");
        if (IsLoaded) Motion.To(_turn, RotateTransform.AngleProperty, open ? 90 : 0, 200); else _turn.Angle = open ? 90 : 0;
        Motion.Tint(_ink, ((SolidColorBrush)(task.Waiting ? DockWindow.Muted : DockWindow.Ink)).Color, IsLoaded, 220);
        Shade();
    }

    private static void Appear(UIElement element, bool on)
    {
        if (on == (element.Visibility == Visibility.Visible)) return;
        element.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on && Motion.On) element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
    }

    internal void Flash()
    {
        if (Motion.On) _glow.BeginAnimation(OpacityProperty, new DoubleAnimation(.2, 0, TimeSpan.FromMilliseconds(1100))
            { BeginTime = TimeSpan.FromMilliseconds(120), EasingFunction = Motion.Out });
    }
}

internal sealed class StepRow : ToolRow
{
    internal readonly CheckBox Box;
    private readonly TextBlock _title;
    internal readonly TitleText Caption;

    internal StepRow(DockStep step, Action<bool> toggle, Action delete, Action<string> rename)
    {
        MinHeight = 28;
        Margin = new Thickness(22, 0, 0, 0);
        Caption = new TitleText(step.Title, DockWindow.Ink, rename);
        _title = Caption.Label;
        Box = DockWindow.Box(step.Done, "Subtask: " + step.Title, toggle);
        Box.HorizontalAlignment = HorizontalAlignment.Left;
        SetTools(DockWindow.IconButton("close", delete, "Remove subtask " + step.Title, "Remove subtask", danger: true));
        Main.Children.Add(Caption);
        Main.Children.Add(Box);
        Line.Children.Add(Main);
    }

    internal void Update(DockStep step)
    {
        Motion.Say(_title, step.Title);
        Box.IsChecked = step.Done;
        Motion.Say(_title, step.Title);
        _title.TextDecorations = step.Done ? TextDecorations.Strikethrough : null;
        Motion.To(_title, OpacityProperty, step.Done ? .55 : 1, 160);
    }
}

internal sealed class DoneRow : ToolRow
{
    internal readonly Button Restore, Delete;

    internal DoneRow(DockTask task, Action restore, Action delete)
    {
        Restore = DockWindow.IconButton("undo", restore, "Restore " + task.Title, "Restore");
        Delete = DockWindow.IconButton("trash", delete, "Delete " + task.Title, "Delete task", danger: true);
        SetTools(Restore, Delete);
        var copy = new StackPanel { Margin = new Thickness(10, 4, 8, 4), VerticalAlignment = VerticalAlignment.Center };
        copy.Children.Add(DockWindow.Text(task.Title, DockWindow.Muted, 12.5, wrap: true));
        copy.Children.Add(DockWindow.Text(task.Done!.Value.ToLocalTime().ToString("MMM d, h:mm tt"), DockWindow.Muted, 10.5));
        Main.Children.Add(copy);
        Line.Children.Add(Main);
    }
}

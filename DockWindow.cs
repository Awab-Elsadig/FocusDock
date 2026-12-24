using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FocusDock;

internal sealed partial class DockWindow : Window
{
    private const double PanelWidth = 390;
    private const double ShadowRoom = 24;
    private const double TallestPanel = 720;
    private static readonly TimeSpan ExpandMotion = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan CollapseMotion = TimeSpan.FromMilliseconds(185);
    private static readonly FontFamily Jakarta = new(new Uri("pack://application:,,,/"), "./Assets/#Plus Jakarta Sans");
    internal static readonly FontFamily JakartaSemi = new(new Uri("pack://application:,,,/"), "./Assets/#Plus Jakarta Sans SemiBold");
    private readonly string _placementPath;
    private DockPlacement _placement;
    private Point? _pressPoint;
    private Point _origin;
    private bool _dragging;
    // The window keeps one size; only the panel inside it animates, so nothing flashes on resize.
    private readonly Grid _host = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _shell = new() { BorderThickness = new Thickness(1), ClipToBounds = true };
    private readonly Border _shadow = new()
    {
        Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 5, Direction = 270, Opacity = .4, Color = Colors.Black }
    };
    private FrameworkElement? _layout;
    private bool _animating, _renderPending;
    private int _motion;
    internal static readonly Brush Ink = Brush("#EEF2FA"), Muted = Brush("#8D99B0"), Blue = Brush("#8AB4FF");
    internal static readonly Brush BorderTone = Brush("#1FFFFFFF"), PanelTone = Brush("#10151F");
    internal static readonly Brush Surface = Brush("#181F2C"), Raised = Brush("#222B3B"), Well = Brush("#0B0F17");
    private readonly TaskStore _store;
    private readonly DockDetails _details;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _undoExpiry = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _fullscreenHidden;
    private const int MaxRetries = 5;
    private readonly DispatcherTimer _syncRetry = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly TaskSync? _taskSync;
    private Func<List<DockTask>, HashSet<Guid>, System.Threading.Tasks.Task<TaskSync.Result?>>? _exchange;
    private bool _syncAgain, _tasksBusy, _windowClosed, _syncGaveUp;
    private int _retries;
    private bool _undoVisible;
    private DateTimeOffset _undoExpiresAt;
    private string? _error;

    public DockWindow(TaskStore store, string? placementPath = null)
    {
        _store = store;
        if (placementPath is null)
        {
            _taskSync = TaskSync.FromSettings(Program.DataFolder);
            _store.SyncEnabled = _taskSync is not null;
            if (_taskSync is not null) _exchange = _taskSync.ExchangeAsync;
        }
        _placementPath = placementPath ?? Path.Combine(Program.DataFolder, "placement.json");
        _placement = DockPlacement.Read(_placementPath);
        _details = new DockDetails(Path.Combine(Path.GetDirectoryName(_placementPath)!, "dock-details.json"));
        _store.AdoptSteps(_details.SavedSteps);
        _view = View.Closed;
        Title = "Focus Dock";
        FontFamily = Jakarta;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/FocusDock.ico"));
        FontSize = 13;
        Foreground = Ink;
        Background = Brushes.Transparent;
        AllowsTransparency = true;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        if (!Application.Current.Resources.MergedDictionaries.Contains(Theme.Resources))
            Application.Current.Resources.MergedDictionaries.Add(Theme.Resources);
        _shadow.Background = _shell.Background = PanelTone;
        _shell.BorderBrush = BorderTone;
        _host.Children.Add(_shadow);
        _host.Children.Add(_shell);
        _shell.Child = _stage;
        var root = new Grid();
        root.Children.Add(_host);
        Content = root;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, -20, (GetWindowLong(handle, -20) | 0x80) & ~0x40000);
        };
        Topmost = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape || _view == View.Closed) return;
            if (Keyboard.FocusedElement is TextBox { Tag: TitleText.Editing }) return; // Escape cancels the edit first.
            e.Handled = true;
            if (_addStepFor is not null) { _addStepFor = null; Render(); }
            else Go(View.Closed);
        };
        // Clicking anywhere else in the dock saves the title being edited.
        PreviewMouseDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is TextBox { Tag: TitleText.Editing, Parent: FrameworkElement { Parent: TitleText editor } } && !editor.IsMouseOver)
                Keyboard.ClearFocus();
        };
        Activated += (_, _) => RefreshFromAwabio();
        // Clicking anywhere else closes the dock.
        Deactivated += (_, _) => { if (_view != View.Closed) Go(View.Closed); };
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        Closed += (_, _) => { _windowClosed = true; _syncRetry.Stop(); _watch.Stop(); _undoExpiry.Stop(); SystemEvents.DisplaySettingsChanged -= DisplayChanged; };
        Loaded += (_, _) =>
        {
            _watch.Start();
            RefreshFromAwabio();
        };
        _syncRetry.Tick += (_, _) => { _syncRetry.Stop(); _retries++; _ = SyncTasksAsync(retry: true); };
        _watch.Tick += (_, _) => { UpdateFullscreen(); };
        _undoExpiry.Tick += (_, _) => { _undoExpiry.Stop(); _undoVisible = false; Render(); _ = SyncTasksAsync(); };
        Build();
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr handle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr handle, int index, int value);

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void DisplayChanged(object? sender, EventArgs args) => Dispatcher.InvokeAsync(() =>
    {
        StopMotion();
        Build();
    });

    private static double ExpandedWidth => Math.Min(PanelWidth, SystemParameters.WorkArea.Width - 20);
    private Rect NotchRect() =>
        new(_placement.Position(SystemParameters.WorkArea, NotchSize.Width, NotchSize.Height), NotchSize);
    private Rect HostRect() => new(Left + _host.Margin.Left, Top + _host.Margin.Top, _host.ActualWidth, _host.ActualHeight);
    private Thickness Inset(Rect rect) => new(rect.X - Left, rect.Y - Top, 0, 0);

    private Rect PanelRect()
    {
        _layout!.Measure(new Size(ExpandedWidth - 2, double.PositiveInfinity));
        var size = new Size(ExpandedWidth, _layout.DesiredSize.Height + 2);
        return new(_placement.Position(SystemParameters.WorkArea, size.Width, size.Height), size);
    }

    private Rect TargetRect() => _view switch
    {
        View.Open => PanelRect(),
        View.Quick => new(_placement.Position(SystemParameters.WorkArea, QuickSize.Width, QuickSize.Height), QuickSize),
        _ => NotchRect()
    };

    private void Reposition()
    {
        if (_dragging) return;
        var area = SystemParameters.WorkArea;
        Width = ExpandedWidth + ShadowRoom * 2;
        // Only as tall as the biggest panel, centred where the dock sits.
        var tallest = Math.Min(TallestPanel, area.Height);
        Height = tallest + ShadowRoom * 2;
        BeginAnimation(LeftProperty, null); BeginAnimation(TopProperty, null);
        Left = _placement.Position(area, ExpandedWidth, 0).X - ShadowRoom;
        Top = _placement.Position(area, ExpandedWidth, tallest).Y - ShadowRoom;
        Place();
    }

    private void Place()
    {
        if (_animating || _layout is null) return;
        var rect = TargetRect();
        _host.Width = rect.Width;
        _host.Height = IsOpen ? double.NaN : rect.Height;
        _host.Margin = Inset(rect);
    }

    private void SetPlacement(DockPlacement value, bool animate)
    {
        var from = HostRect().TopLeft;
        void Move()
        {
            _placement = value;
            try { value.Save(_placementPath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _error = "Couldn’t save the dock position to this PC."; }
            StopMotion();
            Build();
        }
        if (!animate || !IsLoaded || !SystemParameters.ClientAreaAnimation) { Move(); return; }

        // Windows moves a transparent window before WPF redraws it, which flashes the old picture
        // in the new place. So blank it, move once the blank frame is on screen, then show it.
        Opacity = 0;
        AfterFrames(() =>
        {
            Move();
            var goal = new Point(Left + _host.Margin.Left, Top + _host.Margin.Top);
            AnimatePosition(LeftProperty, Left + from.X - goal.X, Left);
            AnimatePosition(TopProperty, Top + from.Y - goal.Y, Top);
            AfterFrames(() => Opacity = 1);
        });
    }

    private static void AfterFrames(Action action)
    {
        var frames = 0;
        void Tick(object? sender, EventArgs args)
        {
            if (++frames < 3) return;
            CompositionTarget.Rendering -= Tick;
            action();
        }
        CompositionTarget.Rendering += Tick;
    }

    private void AnimatePosition(DependencyProperty property, double from, double to)
    {
        if (!double.IsFinite(from) || Math.Abs(from - to) < 1) return;
        var slide = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(155))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        BeginAnimation(property, slide);
    }

    private Point PointerOnScreen(MouseEventArgs e)
    {
        var screen = PointToScreen(e.GetPosition(this));
        return PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice.Transform(screen) ?? screen;
    }

    private void WireDrag(Button handle)
    {
        handle.PreviewMouseLeftButtonDown += (_, e) =>
        {
            BeginAnimation(LeftProperty, null); BeginAnimation(TopProperty, null);
            _pressPoint = PointerOnScreen(e);
            _origin = new Point(Left, Top);
        };
        handle.PreviewMouseMove += (_, e) =>
        {
            if (_pressPoint is not Point press || e.LeftButton != MouseButtonState.Pressed) return;
            var delta = PointerOnScreen(e) - press;
            if (!_dragging && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragging = true;
            Left = _origin.X + delta.X; Top = _origin.Y + delta.Y;
            e.Handled = true;
        };
        handle.PreviewMouseLeftButtonUp += (_, e) =>
        {
            _pressPoint = null;
            if (!_dragging) return;
            var point = PointerOnScreen(e);
            e.Handled = true;
            _dragging = false;
            SetPlacement(DockPlacement.Snap(point, SystemParameters.WorkArea), animate: true);
            handle.ReleaseMouseCapture();
        };
        handle.LostMouseCapture += (_, _) =>
        {
            _pressPoint = null;
            if (!_dragging) return;
            _dragging = false;
            Reposition();
        };
    }

    // Animates real size and position (not a scale), so text and corners never stretch.
    private void Morph(Rect from, Rect to, TimeSpan time, IEasingFunction ease, Action done)
    {
        ClearMotion();
        var motion = ++_motion;
        var start = Inset(from);
        var end = Inset(to);
        _host.Width = from.Width; _host.Height = from.Height; _host.Margin = start;
        var height = new DoubleAnimation(from.Height, to.Height, time) { EasingFunction = ease };
        height.Completed += (_, _) =>
        {
            if (motion != _motion) return;
            _host.Width = to.Width; _host.Height = to.Height; _host.Margin = end;
            done();
        };
        _host.BeginAnimation(WidthProperty, new DoubleAnimation(from.Width, to.Width, time) { EasingFunction = ease });
        _host.BeginAnimation(MarginProperty, new ThicknessAnimation(start, end, time) { EasingFunction = ease });
        _host.BeginAnimation(HeightProperty, height);
    }

    private void ClearMotion()
    {
        _host.BeginAnimation(WidthProperty, null);
        _host.BeginAnimation(HeightProperty, null);
        _host.BeginAnimation(MarginProperty, null);
    }

    private void StopMotion()
    {
        _motion++;
        _animating = false;
        ClearMotion();
    }

    private void FocusComposer()
    {
        if (_composer is not TextBox input) return;
        input.Focus();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (ReferenceEquals(input, _composer)) Keyboard.Focus(input);
        });
    }

    private void Apply(Action action, bool undoable = false)
    {
        try
        {
            action();
            _error = null;
            if (undoable && _store.CanUndo)
            {
                _undoVisible = true;
                _undoExpiresAt = DateTimeOffset.UtcNow + _undoExpiry.Interval;
                _undoExpiry.Stop();
                _undoExpiry.Start();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _error = "Couldn’t save to this PC. Try again."; }
        Render();
        Dispatcher.BeginInvoke(() => { _ = SyncTasksAsync(); });
    }

    private bool AddTask()
    {
        if (string.IsNullOrWhiteSpace(_draft)) return false;
        Apply(() => { if (_store.Add(_draft)) _draft = ""; });
        return true;
    }

    private void UpdateFullscreen()
    {
        var hide = ForegroundIsFullscreen();
        if (hide == _fullscreenHidden) return;
        _fullscreenHidden = hide;
        if (hide) { Hide(); return; }
        Reposition();
        Show();
        if (Motion.On) BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop });
    }

    // There is no polling: Awabio is read at startup and when the dock is opened or clicked.
    private void RefreshFromAwabio()
    {
        if (!_tasksBusy) _ = SyncTasksAsync();
    }

    private async System.Threading.Tasks.Task SyncTasksAsync(bool retry = false)
    {
        if (_exchange is null || _windowClosed || _undoVisible) return;
        if (_tasksBusy) { _syncAgain = true; return; }
        _tasksBusy = true;
        _syncRetry.Stop();
        if (!retry) _retries = 0;
        bool synced = false;
        try
        {
            var captured = _store.Items.ToList();
            var deletes = _store.ReadDeletes();
            var state = await _exchange(captured, deletes);
            if (_windowClosed) return;
            if (state is not null)
            {
                var beforeApply = _store.Items.ToArray();
                _store.ApplySync(captured, state.State.Items, state.ReconciledDeletes, state.State.SupportsOrder);
                _taskSync?.SaveBaseline(state.State);
                synced = true;
                if (!beforeApply.SequenceEqual(_store.Items))
                {
                    _details.RemoteTasksChanged(IsOpen);
                    Render();
                }
            }
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException or FormatException)
        {
            // Leave the saved local tasks and pending delete journal alone for the next attempt.
        }
        finally { _tasksBusy = false; }
        // A failed sync is retried once a minute, five times at most. The next change or opening starts over.
        var gaveUp = !synced && _retries >= MaxRetries;
        if (!synced && !gaveUp) _syncRetry.Start();
        if ((synced || gaveUp) && gaveUp != _syncGaveUp) { _syncGaveUp = gaveUp; Render(); }
        if (_syncAgain) { _syncAgain = false; _ = SyncTasksAsync(); }
    }

    private Border UndoToast(TimeSpan remaining)
    {
        var message = _store.UndoIsDelete ? "Task deleted" : "Task completed";
        _undo = Command("Undo", () =>
        {
            _undoExpiry.Stop();
            _undoVisible = false;
            Apply(_store.UndoLast);
        }, "Undo last change", tone: true, icon: "undo");
        _undo.Height = 22;
        _undo.FontSize = 11.5;
        _undo.Padding = new Thickness(8, 0, 8, 0);

        var row = new DockPanel { Margin = new Thickness(10, 3, 3, 3) };
        _undo.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(_undo, Dock.Right);
        row.Children.Add(_undo);
        var label = Text(message, Muted, 11.5);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);

        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });
        content.Children.Add(row);

        var track = new Grid { Background = Raised };
        var progress = new Border
        {
            Background = Blue,
            RenderTransformOrigin = new Point(0, .5)
        };
        var fraction = Math.Clamp(remaining.TotalMilliseconds / _undoExpiry.Interval.TotalMilliseconds, 0, 1);
        var fill = new ScaleTransform(fraction, 1);
        progress.RenderTransform = fill;
        track.Children.Add(progress);
        Grid.SetRow(track, 1);
        content.Children.Add(track);
        fill.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(fraction, 0, remaining));

        return new Border
        {
            Background = Surface,
            BorderBrush = BorderTone,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 6, 0, 0),
            ClipToBounds = true,
            Child = content
        };
    }

    internal static CheckBox Check(string label, bool checkedValue, string description, Action<bool> click)
    {
        var text = Text(label, Ink, 12.5, wrap: true);
        var box = new CheckBox { IsChecked = checkedValue, Foreground = Ink, MinHeight = 26, Content = text };
        AutomationProperties.SetName(box, description);
        box.Click += (_, _) => click(box.IsChecked == true);
        return box;
    }

    // Only the box reacts to the mouse; the title next to it is separate.
    internal static CheckBox Box(bool checkedValue, string description, Action<bool> click)
    {
        var box = new CheckBox { IsChecked = checkedValue, Width = 30, MinHeight = 26, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, description);
        box.Click += (_, _) => click(box.IsChecked == true);
        return box;
    }

    internal static Button IconButton(string icon, Action act, string name, string tip, bool danger = false, bool lit = false)
    {
        var button = Command("", act, name, transparent: true);
        var rest = ((SolidColorBrush)(lit ? Blue : Muted)).Color;
        var over = danger ? Color.FromRgb(0xFF, 0x9B, 0xA6) : ((SolidColorBrush)Blue).Color;
        var brush = new SolidColorBrush(rest);
        button.Tag = brush;
        button.Content = Icons.Mark(icon, brush, 14, filled: lit);
        button.Width = button.Height = 26;
        button.Padding = new Thickness(0);
        button.ToolTip = tip;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.MouseEnter += (_, _) => Motion.Tint(brush, over);
        button.MouseLeave += (_, _) => Motion.Tint(brush, rest);
        return button;
    }

    internal static void SetIcon(Button button, string icon) => button.Content = Icons.Mark(icon, (Brush)button.Tag, 14);

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        var startup = new MenuItem { Header = "Open at Windows sign-in", IsCheckable = true, IsChecked = File.Exists(Program.StartupLink) };
        startup.Click += (_, _) =>
        {
            try { if (startup.IsChecked) Program.EnableStartup(); else File.Delete(Program.StartupLink); }
            catch { MessageBox.Show("Windows couldn’t change the startup shortcut.", "Focus Dock"); }
        };
        menu.Items.Add(startup);
        var move = new MenuItem { Header = "Snap to edge" };
        foreach (var edge in Enum.GetValues<DockEdge>())
        {
            var item = new MenuItem { Header = edge.ToString(), IsCheckable = true, IsChecked = _placement.Edge == edge };
            item.Click += (_, _) => SetPlacement(new DockPlacement(edge, 0.5), animate: true);
            move.Items.Add(item);
        }
        menu.Items.Add(move);
        var quit = new MenuItem { Header = "Quit Focus Dock" };
        quit.Click += (_, _) => Close();
        menu.Items.Add(quit);
        return menu;
    }

    private static TextBlock Empty(string text)
    {
        var block = Text(text, Muted, wrap: true);
        block.Margin = new Thickness(0, 16, 0, 16);
        block.TextAlignment = TextAlignment.Center;
        return block;
    }

    internal static TextBlock Text(string text, Brush color, double size = 13, bool wrap = false) => new()
    {
        Text = text, Foreground = color, FontSize = size, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap
    };

    internal static Button Command(string text, Action act, string name, bool tone = false, bool transparent = false, string? icon = null, bool vertical = false)
    {
        var button = new Button
        {
            Cursor = Cursors.Hand, Height = 30, Padding = new Thickness(10, 0, 10, 0), FocusVisualStyle = null,
            Foreground = tone ? Blue : Muted, Background = transparent ? Brushes.Transparent : tone ? Brush("#22355C") : Raised,
            FontFamily = JakartaSemi, BorderBrush = transparent ? Brushes.Transparent : BorderTone,
            BorderThickness = new Thickness(0), Template = Theme.Button, HorizontalContentAlignment = HorizontalAlignment.Center
        };
        if (icon is null) button.Content = text;
        else
        {
            var row = new StackPanel
            {
                Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            row.Children.Add(Icons.Mark(icon, tone || transparent ? Blue : Muted, transparent ? 16 : 14));
            if (text.Length > 0) row.Children.Add(new TextBlock
            {
                Text = text, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = vertical ? new Thickness(0, 3, 0, 0) : new Thickness(5, 0, 0, 0)
            });
            button.Content = row;
        }
        button.Click += (_, _) => act();
        AutomationProperties.SetName(button, name);
        return button;
    }

    // The header is a drag handle, so it has no hover fill.
    private static readonly ControlTemplate HeaderTemplate = MakeHeaderTemplate();

    private static ControlTemplate MakeHeaderTemplate()
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        return new ControlTemplate(typeof(Button)) { VisualTree = presenter };
    }

    private static bool ForegroundIsFullscreen()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var window)) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == (uint)Environment.ProcessId) return false;
        var name = new StringBuilder(64);
        GetClassName(hwnd, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)
            && window.Left <= info.Monitor.Left && window.Top <= info.Monitor.Top
            && window.Right >= info.Monitor.Right && window.Bottom >= info.Monitor.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RectNative { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public RectNative Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RectNative rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}

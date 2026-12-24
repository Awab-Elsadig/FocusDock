using System.IO;
using System.Text.Json;
using System.Windows;

namespace FocusDock;

internal enum DockEdge { Top, Left, Right }

internal sealed record DockPlacement(DockEdge Edge, double Offset)
{
    private const double Gap = 2;
    public static DockPlacement Default => new(DockEdge.Top, 0.5);

    public static DockPlacement Snap(Point point, Rect area)
    {
        var top = Math.Abs(point.Y - area.Top);
        var left = Math.Abs(point.X - area.Left);
        var right = Math.Abs(point.X - area.Right);
        var edge = top <= left && top <= right ? DockEdge.Top : left <= right ? DockEdge.Left : DockEdge.Right;
        return new(edge, Math.Clamp(edge == DockEdge.Top
            ? (point.X - area.Left) / area.Width
            : (point.Y - area.Top) / area.Height, 0, 1));
    }

    public Point Position(Rect area, double width, double height)
    {
        double x = Edge switch
        {
            DockEdge.Left => area.Left + Gap,
            DockEdge.Right => area.Right - width - Gap,
            _ => area.Left + area.Width * Offset - width / 2
        };
        double y = Edge == DockEdge.Top ? area.Top + Gap : area.Top + area.Height * Offset - height / 2;
        return new(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width)),
            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height)));
    }

    public static DockPlacement Read(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<DockPlacement>(File.ReadAllText(path)) is { } saved
                && Enum.IsDefined(saved.Edge) && double.IsFinite(saved.Offset))
                return saved with { Offset = Math.Clamp(saved.Offset, 0, 1) };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return Default;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(this));
        File.Move(path + ".new", path, overwrite: true);
    }
}
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FocusDock;

internal static class Icons
{
    private static readonly Dictionary<string, Geometry> Shapes = new()
    {
        ["dock"] = Geometry.Parse("M5 7H19 Q21 7 21 9V15 Q21 17 19 17H5 Q3 17 3 15V9 Q3 7 5 7Z M8 12h.1 M12 12h.1 M16 12h.1"),
        ["down"] = Geometry.Parse("M6 9l6 6 6-6"),
        ["up"] = Geometry.Parse("M6 15l6-6 6 6"),
        ["left"] = Geometry.Parse("M15 6l-6 6 6 6"),
        ["right"] = Geometry.Parse("M9 6l6 6-6 6"),
        ["close"] = Geometry.Parse("M7 7l10 10 M17 7L7 17"),
        ["plus"] = Geometry.Parse("M12 5v14 M5 12h14"),
        ["done"] = Geometry.Parse("M5 12l4 4L19 6"),
        ["wait"] = Geometry.Parse("M9 5v14 M15 5v14"),
        ["play"] = Geometry.Parse("M9 5l11 7-11 7z"),
        ["history"] = Geometry.Parse("M4 10a8 8 0 1 1 1 8 M4 5v5h5 M12 8v5l3 2"),
        ["undo"] = Geometry.Parse("M8 5l-5 5 5 5 M3 10h12a5 5 0 0 1 0 10"),
        ["trash"] = Geometry.Parse("M4 7h16 M9 7V4h6v3 M6 7l1 13h10l1-13 M10 10v7 M14 10v7"),
        ["list"] = Geometry.Parse("M8 6h12 M8 12h12 M8 18h12 M4 6h.1 M4 12h.1 M4 18h.1")
    };

    public static Viewbox Mark(string key, Brush brush, double size = 14, bool filled = false)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new Path
        {
            Data = Shapes[key], Stroke = brush, Fill = filled ? brush : null, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
        });
        return new Viewbox { Width = size, Height = size, Child = canvas, Focusable = false, IsHitTestVisible = false };
    }
}
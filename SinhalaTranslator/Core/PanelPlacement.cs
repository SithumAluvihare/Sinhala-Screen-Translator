namespace SinhalaTranslator.Core;

/// <summary>A rectangle in physical screen pixels.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

/// <summary>
/// Decides where the translation popup goes: beside the selection if there is room
/// (right first, then left), otherwise below or above it, always inside the monitor's work area.
/// </summary>
public static class PanelPlacement
{
    public static (int X, int Y) Place(PixelRect selection, PixelRect workArea, int panelWidth, int panelMaxHeight, int gap)
    {
        var width = Math.Min(panelWidth, workArea.Width);
        var height = Math.Min(panelMaxHeight, workArea.Height);

        // Side placement: top aligned with the selection, moved up if the panel would run off the bottom.
        var sideY = Clamp(selection.Y, workArea.Y, workArea.Bottom - height);

        if (selection.Right + gap + width <= workArea.Right)
            return (selection.Right + gap, sideY);

        if (selection.X - gap - width >= workArea.X)
            return (selection.X - gap - width, sideY);

        var underX = Clamp(selection.X, workArea.X, workArea.Right - width);

        if (selection.Bottom + gap + height <= workArea.Bottom)
            return (underX, selection.Bottom + gap);

        if (selection.Y - gap - height >= workArea.Y)
            return (underX, selection.Y - gap - height);

        // The selection fills the screen: overlap it, right-aligned.
        return (workArea.Right - width, Clamp(selection.Y, workArea.Y, workArea.Bottom - height));
    }

    private static int Clamp(int value, int min, int max) => max < min ? min : Math.Min(Math.Max(value, min), max);
}

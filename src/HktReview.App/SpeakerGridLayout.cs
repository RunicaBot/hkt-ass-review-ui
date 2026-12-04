namespace HktReview.App;

public enum SpeakerGridMove
{
    Left,
    Right,
    Up,
    Down,
}

/// <summary>
/// Column count and keyboard movement for the speaker grid.
/// Order of names is the picker order; this type only places them.
/// </summary>
public static class SpeakerGridLayout
{
    public const double ColumnWidth = 188;

    public const int MinColumns = 3;

    public const int MaxColumns = 5;

    public static int ColumnCount(double availableWidth, int itemCount)
    {
        if (itemCount <= 1)
        {
            return 1;
        }

        var width = availableWidth is > 0 and < 10000 ? availableWidth : 960;
        var fit = (int)Math.Floor((width - 24) / ColumnWidth);
        var columns = Math.Clamp(fit, MinColumns, MaxColumns);
        return Math.Min(columns, itemCount);
    }

    public static IReadOnlyList<string> Matching(IEnumerable<string> names, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return names.ToList();
        }

        var term = query.Trim();
        return names.Where(name => name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static int Move(int index, int count, int columns, SpeakerGridMove move)
    {
        if (count <= 0 || columns <= 0)
        {
            return -1;
        }

        var current = index < 0 ? 0 : index;
        var next = move switch
        {
            SpeakerGridMove.Left => current - 1,
            SpeakerGridMove.Right => current + 1,
            SpeakerGridMove.Up => current - columns,
            SpeakerGridMove.Down => current + columns,
            _ => current,
        };
        return Math.Clamp(next, 0, count - 1);
    }
}

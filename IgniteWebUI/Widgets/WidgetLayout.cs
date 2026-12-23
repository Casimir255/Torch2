namespace IgniteWebUI.Widgets;

/// <summary>
/// Keeps widgets on the grid without overlaps, and moves them up into free space. Every method returns the widgets in
/// the order it got them.
/// </summary>
public static class WidgetLayout
{
    public const int Columns = 12;
    private const int MaxHeight = 20;
    private const int MaxRow = 1000;

    /// <summary>Repairs positions that overlap or don't fit.</summary>
    public static List<WidgetPlacement> Settle(IReadOnlyList<WidgetPlacement> items)
    {
        var placed = new List<WidgetPlacement>();
        foreach (var item in Sorted(items.Select(Fit)))
            placed.Add(PushDown(item, placed));
        return InOrderOf(items, Compact(placed));
    }

    /// <summary>Gives one widget a new position or size. The others make room.</summary>
    public static List<WidgetPlacement> Change(IReadOnlyList<WidgetPlacement> items, WidgetPlacement changed)
    {
        changed = Fit(changed);
        var before = items.FirstOrDefault(i => i.Id == changed.Id);
        var placed = new List<WidgetPlacement> { changed };
        foreach (var item in Sorted(items.Where(i => i.Id != changed.Id).Select(Fit)))
        {
            placed.Add(Overlaps(item, changed) && TradePlaces(item, changed, before, placed) is { } traded ? traded : PushDown(item, placed));
        }

        return InOrderOf(items, Compact(placed));
    }

    /// <summary>Puts a widget where the changed one was, or above it, when it fits there.</summary>
    private static WidgetPlacement? TradePlaces(WidgetPlacement item, WidgetPlacement changed, WidgetPlacement? before, List<WidgetPlacement> placed)
    {
        var above = item with { Y = changed.Y - item.Height };
        if (above.Y >= 0 && !placed.Any(p => Overlaps(p, above)))
            return above;
        if (before == null || item.Width > before.Width || item.Height > before.Height)
            return null;
        var there = item with { X = before.X, Y = before.Y };
        return placed.Any(p => Overlaps(p, there)) ? null : there;
    }

    /// <summary>Adds a widget at the first place with enough room.</summary>
    public static List<WidgetPlacement> Add(IReadOnlyList<WidgetPlacement> items, WidgetPlacement added)
    {
        added = Fit(added with { X = 0, Y = 0 });
        for (var y = 0; ; y++)
        {
            for (var x = 0; x <= Columns - added.Width; x++)
            {
                var spot = added with { X = x, Y = y };
                if (!items.Any(i => Overlaps(i, spot)))
                    return Settle([.. items, spot]);
            }
        }
    }

    /// <summary>From top to bottom, then left to right.</summary>
    public static IEnumerable<WidgetPlacement> Sorted(IEnumerable<WidgetPlacement> items) => items.OrderBy(i => i.Y).ThenBy(i => i.X);

    public static bool Overlaps(WidgetPlacement a, WidgetPlacement b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private static WidgetPlacement Fit(WidgetPlacement item)
    {
        var width = Math.Clamp(item.Width, 1, Columns);
        return item with
        {
            Width = width,
            Height = Math.Clamp(item.Height, 1, MaxHeight),
            X = Math.Clamp(item.X, 0, Columns - width),
            Y = Math.Clamp(item.Y, 0, MaxRow)
        };
    }

    private static WidgetPlacement PushDown(WidgetPlacement item, List<WidgetPlacement> placed)
    {
        while (placed.FirstOrDefault(p => Overlaps(p, item)) is { } blocker)
            item = item with { Y = blocker.Y + blocker.Height };
        return item;
    }

    private static List<WidgetPlacement> Compact(List<WidgetPlacement> items)
    {
        var result = new List<WidgetPlacement>();
        foreach (var item in Sorted(items))
        {
            var top = result.Where(r => r.X < item.X + item.Width && item.X < r.X + r.Width).Select(r => r.Y + r.Height).DefaultIfEmpty(0).Max();
            result.Add(item with { Y = top });
        }

        return result;
    }

    private static List<WidgetPlacement> InOrderOf(IReadOnlyList<WidgetPlacement> order, List<WidgetPlacement> items)
    {
        var byId = items.ToDictionary(i => i.Id);
        var result = order.Where(o => byId.ContainsKey(o.Id)).Select(o => byId[o.Id]).ToList();
        result.AddRange(items.Where(i => order.All(o => o.Id != i.Id)));
        return result;
    }
}

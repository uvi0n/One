namespace DynamicIsland.Services;

/// <summary>Persisted catalog, tile order and sizes for One's collapsed Widget style (not the Slot desktop widgets).</summary>
public sealed record OneWidgetTile(string Kind, bool Wide = false);

public sealed record OneWidgetLayout(string Size, IReadOnlyList<OneWidgetTile> Tiles)
{
    internal static readonly IReadOnlyList<string> Catalog = Array.AsReadOnly(new[] { "music", "clock", "calendar", "weather", "system" });
    public static OneWidgetLayout Music { get; } = new("normal", Array.AsReadOnly(new[] { new OneWidgetTile("music", true) }));
    public static OneWidgetLayout Dashboard { get; } = new("normal", Array.AsReadOnly(new[]
    {
        new OneWidgetTile("music", true), new OneWidgetTile("clock"),
        new OneWidgetTile("calendar"), new OneWidgetTile("weather"), new OneWidgetTile("system"),
    }));

    public static OneWidgetLayout Normalize(OneWidgetLayout? layout)
    {
        if (layout == null) return Music;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var tiles = new List<OneWidgetTile>(Catalog.Count);
        if (layout.Tiles != null)
            foreach (var tile in layout.Tiles)
            {
                if (tile != null && Catalog.Contains(tile.Kind) && seen.Add(tile.Kind)) tiles.Add(tile);
                if (tiles.Count == Catalog.Count) break;
            }
        var size = layout.Size is "small" or "large" ? layout.Size : "normal";
        return new OneWidgetLayout(size, tiles.Count == 0 ? Music.Tiles : tiles.AsReadOnly());
    }

    internal OneWidgetLayout Resize(string size) => Normalize(this with { Size = size });
    internal OneWidgetLayout Toggle(string kind)
    {
        if (!Catalog.Contains(kind)) return this;
        if (!Tiles.Any(t => t.Kind == kind)) return Normalize(this with { Tiles = [.. Tiles, new(kind, kind == "music")] });
        return Tiles.Count == 1 ? this : Normalize(this with { Tiles = Tiles.Where(t => t.Kind != kind).ToArray() });
    }

    internal OneWidgetLayout Move(int index, int delta)
    {
        int destination = index + delta;
        if (index < 0 || index >= Tiles.Count || destination < 0 || destination >= Tiles.Count) return this;
        var tiles = Tiles.ToArray();
        (tiles[index], tiles[destination]) = (tiles[destination], tiles[index]);
        return this with { Tiles = Array.AsReadOnly(tiles) };
    }

    internal OneWidgetLayout Widen(int index) => index < 0 || index >= Tiles.Count ? this :
        this with { Tiles = Array.AsReadOnly(Tiles.Select((t, i) => i == index ? t with { Wide = !t.Wide } : t).ToArray()) };

    internal (int Row, int Col, int Span)[] Positions()
    {
        if (Tiles.Count == 1) return [(0, 0, 2)];
        int row = 0, col = 0;
        var result = new (int, int, int)[Tiles.Count];
        for (int i = 0; i < Tiles.Count; i++)
        {
            if (Tiles[i].Wide && col == 1) { row++; col = 0; }
            int span = Tiles[i].Wide ? 2 : 1;
            result[i] = (row, col, span);
            col += span;
            if (col == 2) { row++; col = 0; }
        }
        return result;
    }

    internal double Width => Size switch { "small" => 352, "large" => 552, _ => 436 };
    internal double Height => 39 + 74 * (Positions()[^1].Row + 1);
}

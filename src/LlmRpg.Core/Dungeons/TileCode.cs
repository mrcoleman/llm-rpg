namespace LlmRpg.Core.Dungeons;

/// <summary>Dungeon tile identity; chars exist only at the map-text boundary.</summary>
public enum TileCode
{
    Wall,
    Floor,
    Door,
    LockedDoor,
    Chest,
    StairsUp,
    StairsDown,
    Teleport,
    MonsterSpawn,
    QuestTrigger,
    PointOfInterest,
    Entrance,
    Exit,
    Decor,
    Water,
    Sewage,
    Pit,
    Lava,
    Mire,
    Void,
}

/// <summary>Char ↔ <see cref="TileCode"/> mapping, from a single source-of-truth table.</summary>
public static class TileCodeChars
{
    private static readonly (TileCode Code, char Char)[] Table =
    [
        (TileCode.Wall, '#'),
        (TileCode.Floor, '.'),
        (TileCode.Door, '+'),
        (TileCode.LockedDoor, 'D'),
        (TileCode.Chest, 'C'),
        (TileCode.StairsUp, 'U'),
        (TileCode.StairsDown, 'N'),
        (TileCode.Teleport, 'T'),
        (TileCode.MonsterSpawn, 'M'),
        (TileCode.QuestTrigger, 'Q'),
        (TileCode.PointOfInterest, 'P'),
        (TileCode.Entrance, 'E'),
        (TileCode.Exit, 'X'),
        (TileCode.Decor, '*'),
        (TileCode.Water, '~'),
        (TileCode.Sewage, '%'),
        (TileCode.Pit, '^'),
        (TileCode.Lava, '='),
        (TileCode.Mire, ':'),
        (TileCode.Void, '_'),
    ];

    private static readonly Dictionary<char, TileCode> CharToCode =
        Table.ToDictionary(entry => entry.Char, entry => entry.Code);

    private static readonly Dictionary<TileCode, char> CodeToChar =
        Table.ToDictionary(entry => entry.Code, entry => entry.Char);

    /// <summary>Maps a map char to its <see cref="TileCode"/> (case-sensitive).</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="c"/> is not a tile-code char.</exception>
    public static TileCode FromChar(char c) =>
        CharToCode.TryGetValue(c, out var code) ? code
            : throw new ArgumentException($"'{c}' is not a tile code (spec Appendix A.2).", nameof(c));

    /// <summary>The map char for <paramref name="code"/>.</summary>
    /// <exception cref="KeyNotFoundException">Thrown when <paramref name="code"/> is not a defined enum value.</exception>
    public static char ToChar(this TileCode code) =>
        CodeToChar.TryGetValue(code, out var c) ? c
            : throw new KeyNotFoundException($"{code} has no tile char (spec Appendix A.2).");
}
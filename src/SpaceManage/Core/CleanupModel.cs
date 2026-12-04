namespace SpaceManage.Core;

public enum CleanupKind { Files, RecycleBin }

/// <summary>One folder (or file pattern inside a folder) that a cleanup category may empty.</summary>
public sealed class CleanupLocation
{
    public required string Path { get; init; }
    /// <summary>File name pattern, e.g. "*" or "thumbcache_*.db".</summary>
    public string Pattern { get; init; } = "*";
    public bool Recursive { get; init; } = true;
    /// <summary>Only files not modified for at least this long are touched (protects files that are in use right now).</summary>
    public TimeSpan MinAge { get; init; } = TimeSpan.Zero;
    public bool RequiresAdmin { get; init; }
    /// <summary>Sub-folders (full paths) to leave alone, e.g. ones that have their own category.</summary>
    public IReadOnlyList<string> Excludes { get; init; } = Array.Empty<string>();
}

public sealed class CleanupDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string Group { get; init; }
    public string Glyph { get; init; } = "IconDelete";
    /// <summary>Extra advice shown on the card, e.g. "Close Chrome first".</summary>
    public string? Note { get; init; }
    public bool SelectedByDefault { get; init; }
    public CleanupKind Kind { get; init; } = CleanupKind.Files;
    public IReadOnlyList<CleanupLocation> Locations { get; init; } = Array.Empty<CleanupLocation>();
}

public enum BlockReason { None, NeedsAdmin, NoAccess }

public sealed record LocationMeasurement(CleanupLocation Location, long Bytes, long Files, BlockReason Block)
{
    public bool Blocked => Block != BlockReason.None;
}

public sealed record CategoryMeasurement(long Bytes, long Files, IReadOnlyList<LocationMeasurement> Locations);

public sealed record CleanResult(long BytesFreed, long FilesDeleted, long FilesSkipped);

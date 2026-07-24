namespace FileIntegrityMonitor.Domain;

public enum ChangeKind
{
    Created,
    Deleted,
    Modified,
    MetadataChanged,
    Renamed
}

public sealed class ChangeRecord
{
    public required ChangeKind Kind { get; init; }
    public required string Path { get; init; }
    public string? OldPath { get; init; }
    public string? OldHash { get; init; }
    public string? NewHash { get; init; }
    public long? OldLength { get; init; }
    public long? NewLength { get; init; }
    public string? Details { get; init; }

    public string Fingerprint()
        => string.Join('|', Kind, OldPath ?? string.Empty, Path, OldHash ?? string.Empty,
            NewHash ?? string.Empty, OldLength?.ToString() ?? string.Empty,
            NewLength?.ToString() ?? string.Empty, Details ?? string.Empty);
}

namespace FileIntegrityMonitor.Domain;

public sealed class ScanResult
{
    public required DateTime StartedUtc { get; init; }
    public required DateTime FinishedUtc { get; init; }
    public required List<FileRecord> Files { get; init; }
    public required HashSet<string> EncounteredPaths { get; init; }
    public required List<string> UnavailablePrefixes { get; init; }
    public required List<ScanIssue> Issues { get; init; }
}

public sealed class ScanIssue
{
    public required string Path { get; init; }
    public required string Kind { get; init; }
    public required string Message { get; init; }
}

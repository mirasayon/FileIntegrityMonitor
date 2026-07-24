namespace FileIntegrityMonitor.Domain;

public sealed class AuditRecord
{
    public required DateTime TimestampUtc { get; init; }
    public required long Sequence { get; init; }
    public required string EventType { get; init; }
    public required string Source { get; init; }
    public string? Path { get; init; }
    public string? OldPath { get; init; }
    public string? OldHash { get; init; }
    public string? NewHash { get; init; }
    public long? OldLength { get; init; }
    public long? NewLength { get; init; }
    public string? Details { get; init; }
    public required string PreviousRecordHash { get; init; }
    public required string RecordHash { get; init; }
}

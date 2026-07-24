namespace FileIntegrityMonitor.Domain;

public sealed class BaselineDocument
{
    public int SchemaVersion { get; init; } = 1;
    public DateTime GeneratedUtc { get; init; }
    public string HashAlgorithm { get; init; } = "SHA-256";
    public required List<FileRecord> Files { get; init; }
    public required string ContentHash { get; init; }
}

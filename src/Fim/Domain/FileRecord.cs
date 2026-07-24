namespace FileIntegrityMonitor.Domain;

public sealed class FileRecord
{
    public required string FullPath { get; init; }
    public required string TargetRoot { get; init; }
    public required string Sha256 { get; init; }
    public long Length { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
    public FileAttributes Attributes { get; init; }
}

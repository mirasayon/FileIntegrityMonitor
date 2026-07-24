using System.Security.Cryptography;
using System.Text.Json;
using FileIntegrityMonitor.Domain;
using FileIntegrityMonitor.Infrastructure;

namespace FileIntegrityMonitor.Services;

public sealed class AuditLog
{
    public const string FileName = "audit.jsonl";
    private const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    public string GetPath(string stateDirectory) => Path.Combine(stateDirectory, FileName);

    public async Task AppendChangesAsync(
        string stateDirectory,
        IEnumerable<ChangeRecord> changes,
        string source,
        CancellationToken cancellationToken)
    {
        var records = changes.Select(change => new PendingAuditRecord
        {
            EventType = change.Kind.ToString(),
            Source = source,
            Path = change.Path,
            OldPath = change.OldPath,
            OldHash = change.OldHash,
            NewHash = change.NewHash,
            OldLength = change.OldLength,
            NewLength = change.NewLength,
            Details = change.Details
        });

        await AppendAsync(stateDirectory, records, cancellationToken);
    }

    public Task AppendSystemAsync(
        string stateDirectory,
        string eventType,
        string source,
        string? path,
        string? details,
        CancellationToken cancellationToken)
        => AppendAsync(
            stateDirectory,
            [
                new PendingAuditRecord
                {
                    EventType = eventType,
                    Source = source,
                    Path = path,
                    Details = details
                }
            ],
            cancellationToken);

    public async Task<AuditVerificationResult> VerifyAsync(
        string stateDirectory,
        CancellationToken cancellationToken)
    {
        var path = GetPath(stateDirectory);
        if (!File.Exists(path))
        {
            return new AuditVerificationResult(true, 0, "Журнал ещё не создан.");
        }

        var expectedSequence = 1L;
        var previousHash = GenesisHash;
        var lineNumber = 0;

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            AuditRecord record;
            try
            {
                record = JsonSerializer.Deserialize<AuditRecord>(line, JsonDefaults.Compact)
                    ?? throw new JsonException("Пустая запись.");
            }
            catch (JsonException exception)
            {
                return new AuditVerificationResult(
                    false,
                    lineNumber,
                    $"Строка {lineNumber}: некорректный JSON: {exception.Message}");
            }

            if (record.Sequence != expectedSequence)
            {
                return new AuditVerificationResult(
                    false,
                    lineNumber,
                    $"Строка {lineNumber}: ожидался sequence={expectedSequence}, получен {record.Sequence}.");
            }

            if (!string.Equals(record.PreviousRecordHash, previousHash, StringComparison.OrdinalIgnoreCase))
            {
                return new AuditVerificationResult(
                    false,
                    lineNumber,
                    $"Строка {lineNumber}: нарушена ссылка на предыдущую запись.");
            }

            var computedHash = ComputeRecordHash(record);
            if (!string.Equals(record.RecordHash, computedHash, StringComparison.OrdinalIgnoreCase))
            {
                return new AuditVerificationResult(
                    false,
                    lineNumber,
                    $"Строка {lineNumber}: хеш записи не совпадает.");
            }

            previousHash = record.RecordHash;
            expectedSequence++;
        }

        return new AuditVerificationResult(
            true,
            expectedSequence - 1,
            $"Цепочка корректна. Проверено записей: {expectedSequence - 1}.");
    }

    private async Task AppendAsync(
        string stateDirectory,
        IEnumerable<PendingAuditRecord> pendingRecords,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(stateDirectory);
        var path = GetPath(stateDirectory);
        var tail = ReadTail(path);
        var sequence = tail.Sequence;
        var previousHash = tail.Hash;

        await using var stream = new FileStream(
            path,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 16 * 1024,
            options: FileOptions.Asynchronous | FileOptions.WriteThrough);
        await using var writer = new StreamWriter(stream);

        foreach (var pending in pendingRecords)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sequence++;

            var withoutHash = new AuditRecord
            {
                TimestampUtc = DateTime.UtcNow,
                Sequence = sequence,
                EventType = pending.EventType,
                Source = pending.Source,
                Path = pending.Path,
                OldPath = pending.OldPath,
                OldHash = pending.OldHash,
                NewHash = pending.NewHash,
                OldLength = pending.OldLength,
                NewLength = pending.NewLength,
                Details = pending.Details,
                PreviousRecordHash = previousHash,
                RecordHash = string.Empty
            };

            var record = new AuditRecord
            {
                TimestampUtc = withoutHash.TimestampUtc,
                Sequence = withoutHash.Sequence,
                EventType = withoutHash.EventType,
                Source = withoutHash.Source,
                Path = withoutHash.Path,
                OldPath = withoutHash.OldPath,
                OldHash = withoutHash.OldHash,
                NewHash = withoutHash.NewHash,
                OldLength = withoutHash.OldLength,
                NewLength = withoutHash.NewLength,
                Details = withoutHash.Details,
                PreviousRecordHash = withoutHash.PreviousRecordHash,
                RecordHash = ComputeRecordHash(withoutHash)
            };

            await writer.WriteLineAsync(JsonSerializer.Serialize(record, JsonDefaults.Compact));
            previousHash = record.RecordHash;
        }

        await writer.FlushAsync(cancellationToken);
        stream.Flush(flushToDisk: true);
    }

    private static AuditTail ReadTail(string path)
    {
        if (!File.Exists(path))
        {
            return new AuditTail(0, GenesisHash);
        }

        string? lastLine = null;
        foreach (var line in File.ReadLines(path))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                lastLine = line;
            }
        }

        if (lastLine is null)
        {
            return new AuditTail(0, GenesisHash);
        }

        var record = JsonSerializer.Deserialize<AuditRecord>(lastLine, JsonDefaults.Compact)
            ?? throw new InvalidDataException("Последняя запись audit.jsonl повреждена.");
        return new AuditTail(record.Sequence, record.RecordHash);
    }

    private static string ComputeRecordHash(AuditRecord record)
    {
        var payload = new AuditHashPayload
        {
            TimestampUtc = record.TimestampUtc,
            Sequence = record.Sequence,
            EventType = record.EventType,
            Source = record.Source,
            Path = record.Path,
            OldPath = record.OldPath,
            OldHash = record.OldHash,
            NewHash = record.NewHash,
            OldLength = record.OldLength,
            NewLength = record.NewLength,
            Details = record.Details,
            PreviousRecordHash = record.PreviousRecordHash
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonDefaults.Compact);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private sealed class PendingAuditRecord
    {
        public required string EventType { get; init; }
        public required string Source { get; init; }
        public string? Path { get; init; }
        public string? OldPath { get; init; }
        public string? OldHash { get; init; }
        public string? NewHash { get; init; }
        public long? OldLength { get; init; }
        public long? NewLength { get; init; }
        public string? Details { get; init; }
    }

    private sealed class AuditHashPayload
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
    }

    private sealed record AuditTail(long Sequence, string Hash);
}

public sealed record AuditVerificationResult(bool IsValid, long RecordsChecked, string Message);

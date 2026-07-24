using System.Security.Cryptography;
using FileIntegrityMonitor.Configuration;
using FileIntegrityMonitor.Domain;

namespace FileIntegrityMonitor.Services;

public sealed class HashService
{
    public async Task<FileRecord> CreateRecordAsync(
        string fullPath,
        string targetRoot,
        FimConfig config,
        CancellationToken cancellationToken)
    {
        Exception? lastException = null;

        for (var attempt = 1; attempt <= config.MaxHashRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var before = new FileInfo(fullPath);
                before.Refresh();
                if (!before.Exists)
                {
                    throw new FileNotFoundException("Файл исчез до начала хеширования.", fullPath);
                }

                if (config.MaxFileSizeBytes > 0 && before.Length > config.MaxFileSizeBytes)
                {
                    throw new IOException(
                        $"Размер файла {before.Length} байт превышает maxFileSizeBytes={config.MaxFileSizeBytes}.");
                }

                await using var stream = new FileStream(
                    fullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 128 * 1024,
                    options: FileOptions.Asynchronous | FileOptions.SequentialScan);

                using var sha256 = SHA256.Create();
                var hash = await sha256.ComputeHashAsync(stream, cancellationToken);

                var after = new FileInfo(fullPath);
                after.Refresh();
                if (!after.Exists)
                {
                    throw new FileNotFoundException("Файл исчез во время хеширования.", fullPath);
                }

                if (before.Length != after.Length || before.LastWriteTimeUtc != after.LastWriteTimeUtc)
                {
                    throw new IOException("Файл изменился во время хеширования.");
                }

                return new FileRecord
                {
                    FullPath = fullPath,
                    TargetRoot = targetRoot,
                    Sha256 = Convert.ToHexString(hash),
                    Length = after.Length,
                    LastWriteTimeUtc = after.LastWriteTimeUtc,
                    Attributes = after.Attributes
                };
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                lastException = exception;
                if (attempt < config.MaxHashRetries)
                {
                    await Task.Delay(config.HashRetryDelayMilliseconds * attempt, cancellationToken);
                }
            }
        }

        throw new IOException(
            $"Не удалось получить стабильный SHA-256 файла после {config.MaxHashRetries} попыток: {fullPath}",
            lastException);
    }
}

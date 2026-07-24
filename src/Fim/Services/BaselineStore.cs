using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FileIntegrityMonitor.Domain;
using FileIntegrityMonitor.Infrastructure;

namespace FileIntegrityMonitor.Services;

public sealed class BaselineStore
{
    public const string FileName = "baseline.json";

    public string GetPath(string stateDirectory) => Path.Combine(stateDirectory, FileName);

    public async Task<BaselineDocument?> LoadAsync(string stateDirectory, CancellationToken cancellationToken)
    {
        var path = GetPath(stateDirectory);
        if (!File.Exists(path))
        {
            return null;
        }

        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var document = await JsonSerializer.DeserializeAsync<BaselineDocument>(
            stream,
            JsonDefaults.Pretty,
            cancellationToken)
            ?? throw new InvalidDataException("Baseline-файл пуст или поврежден.");

        if (document.SchemaVersion != 1)
        {
            throw new InvalidDataException($"Неподдерживаемая версия baseline: {document.SchemaVersion}.");
        }

        var expected = ComputeContentHash(document.Files);
        if (!string.Equals(expected, document.ContentHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "Контрольная сумма baseline не совпадает. Файл поврежден или был изменен вручную.");
        }

        return document;
    }

    public async Task<BaselineDocument> SaveAsync(
        string stateDirectory,
        IEnumerable<FileRecord> files,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(stateDirectory);
        var ordered = files.OrderBy(x => x.FullPath, PathUtilities.PathComparer).ToList();
        var document = new BaselineDocument
        {
            GeneratedUtc = DateTime.UtcNow,
            Files = ordered,
            ContentHash = ComputeContentHash(ordered)
        };

        var path = GetPath(stateDirectory);
        var temporaryPath = path + ".tmp";
        var json = JsonSerializer.Serialize(document, JsonDefaults.Pretty) + Environment.NewLine;
        await File.WriteAllTextAsync(temporaryPath, json, cancellationToken);
        File.Move(temporaryPath, path, overwrite: true);
        return document;
    }

    public static string ComputeContentHash(IEnumerable<FileRecord> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (var file in files.OrderBy(x => x.FullPath, StringComparer.Ordinal))
        {
            Append(hash, file.FullPath);
            Append(hash, file.TargetRoot);
            Append(hash, file.Sha256);
            Append(hash, file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Append(hash, file.LastWriteTimeUtc.ToUniversalTime().Ticks.ToString(
                System.Globalization.CultureInfo.InvariantCulture));
            Append(hash, ((int)file.Attributes).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void Append(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        hash.AppendData(bytes);
        hash.AppendData([0]);
    }
}

using FileIntegrityMonitor.Configuration;
using FileIntegrityMonitor.Domain;
using FileIntegrityMonitor.Infrastructure;

namespace FileIntegrityMonitor.Services;

public sealed class SnapshotComparer
{
    public List<ChangeRecord> Compare(
        BaselineDocument baseline,
        ScanResult current,
        FimConfig config)
    {
        var oldMap = baseline.Files.ToDictionary(x => x.FullPath, PathUtilities.PathComparer);
        var newMap = current.Files.ToDictionary(x => x.FullPath, PathUtilities.PathComparer);

        var created = newMap.Values
            .Where(x => !oldMap.ContainsKey(x.FullPath))
            .OrderBy(x => x.FullPath, PathUtilities.PathComparer)
            .ToList();

        var deleted = oldMap.Values
            .Where(x => !newMap.ContainsKey(x.FullPath))
            .Where(x => !current.EncounteredPaths.Contains(x.FullPath))
            .Where(x => !IsUnavailable(x.FullPath, current.UnavailablePrefixes))
            .OrderBy(x => x.FullPath, PathUtilities.PathComparer)
            .ToList();

        var changes = DetectRenames(created, deleted);

        foreach (var file in created)
        {
            changes.Add(new ChangeRecord
            {
                Kind = ChangeKind.Created,
                Path = file.FullPath,
                NewHash = file.Sha256,
                NewLength = file.Length
            });
        }

        foreach (var file in deleted)
        {
            changes.Add(new ChangeRecord
            {
                Kind = ChangeKind.Deleted,
                Path = file.FullPath,
                OldHash = file.Sha256,
                OldLength = file.Length
            });
        }

        foreach (var pair in oldMap)
        {
            if (!newMap.TryGetValue(pair.Key, out var currentFile))
            {
                continue;
            }

            var oldFile = pair.Value;
            if (!string.Equals(oldFile.Sha256, currentFile.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                changes.Add(new ChangeRecord
                {
                    Kind = ChangeKind.Modified,
                    Path = currentFile.FullPath,
                    OldHash = oldFile.Sha256,
                    NewHash = currentFile.Sha256,
                    OldLength = oldFile.Length,
                    NewLength = currentFile.Length
                });
                continue;
            }

            if (config.DetectMetadataChanges &&
                (oldFile.LastWriteTimeUtc != currentFile.LastWriteTimeUtc ||
                 oldFile.Attributes != currentFile.Attributes))
            {
                changes.Add(new ChangeRecord
                {
                    Kind = ChangeKind.MetadataChanged,
                    Path = currentFile.FullPath,
                    OldHash = oldFile.Sha256,
                    NewHash = currentFile.Sha256,
                    OldLength = oldFile.Length,
                    NewLength = currentFile.Length,
                    Details = $"mtime: {oldFile.LastWriteTimeUtc:O} -> {currentFile.LastWriteTimeUtc:O}; " +
                              $"attributes: {oldFile.Attributes} -> {currentFile.Attributes}"
                });
            }
        }

        return changes
            .OrderBy(x => x.Kind)
            .ThenBy(x => x.Path, PathUtilities.PathComparer)
            .ToList();
    }

    private static List<ChangeRecord> DetectRenames(
        List<FileRecord> created,
        List<FileRecord> deleted)
    {
        var changes = new List<ChangeRecord>();
        var createdByIdentity = created
            .GroupBy(Identity)
            .ToDictionary(
                group => group.Key,
                group => new Queue<FileRecord>(group.OrderBy(x => x.FullPath, PathUtilities.PathComparer)),
                StringComparer.Ordinal);

        var renamedCreated = new HashSet<string>(PathUtilities.PathComparer);
        var renamedDeleted = new HashSet<string>(PathUtilities.PathComparer);

        foreach (var oldFile in deleted)
        {
            if (!createdByIdentity.TryGetValue(Identity(oldFile), out var candidates) || candidates.Count == 0)
            {
                continue;
            }

            var newFile = candidates.Dequeue();
            renamedCreated.Add(newFile.FullPath);
            renamedDeleted.Add(oldFile.FullPath);
            changes.Add(new ChangeRecord
            {
                Kind = ChangeKind.Renamed,
                Path = newFile.FullPath,
                OldPath = oldFile.FullPath,
                OldHash = oldFile.Sha256,
                NewHash = newFile.Sha256,
                OldLength = oldFile.Length,
                NewLength = newFile.Length
            });
        }

        created.RemoveAll(x => renamedCreated.Contains(x.FullPath));
        deleted.RemoveAll(x => renamedDeleted.Contains(x.FullPath));
        return changes;
    }

    private static string Identity(FileRecord file) => $"{file.Sha256}:{file.Length}";

    private static bool IsUnavailable(string path, IEnumerable<string> unavailablePrefixes)
        => unavailablePrefixes.Any(prefix => PathUtilities.IsSameOrUnder(path, prefix));
}

using FileIntegrityMonitor.Configuration;
using FileIntegrityMonitor.Domain;
using FileIntegrityMonitor.Infrastructure;

namespace FileIntegrityMonitor.Services;

public sealed class FileInventoryScanner
{
    private readonly HashService _hashService;
    private readonly GlobMatcher _globMatcher;

    public FileInventoryScanner(HashService hashService, GlobMatcher globMatcher)
    {
        _hashService = hashService;
        _globMatcher = globMatcher;
    }

    public async Task<ScanResult> ScanAsync(LoadedConfig loaded, CancellationToken cancellationToken)
    {
        var startedUtc = DateTime.UtcNow;
        var files = new Dictionary<string, FileRecord>(PathUtilities.PathComparer);
        var encountered = new HashSet<string>(PathUtilities.PathComparer);
        var unavailablePrefixes = new List<string>();
        var issues = new List<ScanIssue>();

        foreach (var target in loaded.Value.Targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var targetPath = PathUtilities.ExpandPath(target.Path, loaded.ConfigDirectory);

            if (File.Exists(targetPath))
            {
                await ProcessFileAsync(
                    targetPath,
                    targetPath,
                    Path.GetFileName(targetPath),
                    target,
                    loaded,
                    files,
                    encountered,
                    issues,
                    cancellationToken);
                continue;
            }

            if (Directory.Exists(targetPath))
            {
                await ScanDirectoryAsync(
                    targetPath,
                    target,
                    loaded,
                    files,
                    encountered,
                    unavailablePrefixes,
                    issues,
                    cancellationToken);
                continue;
            }

            issues.Add(new ScanIssue
            {
                Path = targetPath,
                Kind = "MissingTarget",
                Message = "Целевой файл или каталог не существует. Объекты из baseline будут отмечены как удалённые."
            });
        }

        return new ScanResult
        {
            StartedUtc = startedUtc,
            FinishedUtc = DateTime.UtcNow,
            Files = files.Values.OrderBy(x => x.FullPath, PathUtilities.PathComparer).ToList(),
            EncounteredPaths = encountered,
            UnavailablePrefixes = unavailablePrefixes,
            Issues = issues
        };
    }

    private async Task ScanDirectoryAsync(
        string root,
        WatchTarget target,
        LoadedConfig loaded,
        Dictionary<string, FileRecord> files,
        HashSet<string> encountered,
        List<string> unavailablePrefixes,
        List<ScanIssue> issues,
        CancellationToken cancellationToken)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();

            if (PathUtilities.IsSameOrUnder(directory, loaded.StateDirectory))
            {
                continue;
            }

            IEnumerable<string> childFiles;
            try
            {
                childFiles = Directory.EnumerateFiles(directory).ToArray();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                unavailablePrefixes.Add(directory);
                issues.Add(new ScanIssue
                {
                    Path = directory,
                    Kind = "DirectoryReadError",
                    Message = exception.Message
                });
                continue;
            }

            foreach (var file in childFiles)
            {
                var normalized = PathUtilities.NormalizePath(file);
                var relative = PathUtilities.NormalizeForMatch(Path.GetRelativePath(root, normalized));
                await ProcessFileAsync(
                    normalized,
                    root,
                    relative,
                    target,
                    loaded,
                    files,
                    encountered,
                    issues,
                    cancellationToken);
            }

            if (!target.IncludeSubdirectories)
            {
                continue;
            }

            IEnumerable<string> childDirectories;
            try
            {
                childDirectories = Directory.EnumerateDirectories(directory).ToArray();
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                unavailablePrefixes.Add(directory);
                issues.Add(new ScanIssue
                {
                    Path = directory,
                    Kind = "DirectoryEnumerationError",
                    Message = exception.Message
                });
                continue;
            }

            foreach (var childDirectory in childDirectories)
            {
                var normalized = PathUtilities.NormalizePath(childDirectory);
                if (PathUtilities.IsSameOrUnder(normalized, loaded.StateDirectory))
                {
                    continue;
                }

                var relative = PathUtilities.NormalizeForMatch(Path.GetRelativePath(root, normalized)) + "/";
                if (IsExcluded(relative, PathUtilities.NormalizeForMatch(normalized) + "/", target, loaded.Value))
                {
                    continue;
                }

                try
                {
                    var attributes = File.GetAttributes(normalized);
                    if (!loaded.Value.FollowSymbolicLinks && attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        issues.Add(new ScanIssue
                        {
                            Path = normalized,
                            Kind = "SymbolicLinkSkipped",
                            Message = "Каталог-ссылка пропущен: followSymbolicLinks=false."
                        });
                        continue;
                    }
                }
                catch (Exception exception) when (
                    exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    unavailablePrefixes.Add(normalized);
                    issues.Add(new ScanIssue
                    {
                        Path = normalized,
                        Kind = "AttributesReadError",
                        Message = exception.Message
                    });
                    continue;
                }

                pending.Push(normalized);
            }
        }
    }

    private async Task ProcessFileAsync(
        string fullPath,
        string targetRoot,
        string relativePath,
        WatchTarget target,
        LoadedConfig loaded,
        Dictionary<string, FileRecord> files,
        HashSet<string> encountered,
        List<ScanIssue> issues,
        CancellationToken cancellationToken)
    {
        if (PathUtilities.IsSameOrUnder(fullPath, loaded.StateDirectory))
        {
            return;
        }

        var normalizedRelative = PathUtilities.NormalizeForMatch(relativePath);
        var normalizedFull = PathUtilities.NormalizeForMatch(fullPath);

        if (!_globMatcher.IsMatch(normalizedRelative, target.Includes) ||
            IsExcluded(normalizedRelative, normalizedFull, target, loaded.Value))
        {
            return;
        }

        encountered.Add(fullPath);

        try
        {
            var attributes = File.GetAttributes(fullPath);
            if (!loaded.Value.FollowSymbolicLinks && attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                issues.Add(new ScanIssue
                {
                    Path = fullPath,
                    Kind = "SymbolicLinkSkipped",
                    Message = "Файл-ссылка пропущен: followSymbolicLinks=false."
                });
                return;
            }

            var record = await _hashService.CreateRecordAsync(
                fullPath,
                targetRoot,
                loaded.Value,
                cancellationToken);
            files.TryAdd(fullPath, record);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            issues.Add(new ScanIssue
            {
                Path = fullPath,
                Kind = "FileReadError",
                Message = exception.Message
            });
        }
    }

    private bool IsExcluded(
        string relativePath,
        string fullPath,
        WatchTarget target,
        FimConfig config)
        => _globMatcher.IsMatch(relativePath, target.Excludes) ||
           _globMatcher.IsMatch(relativePath, config.GlobalExcludes) ||
           _globMatcher.IsMatch(fullPath, config.GlobalExcludes);
}

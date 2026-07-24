using System.Threading.Channels;
using FileIntegrityMonitor.Configuration;
using FileIntegrityMonitor.Domain;
using FileIntegrityMonitor.Infrastructure;

namespace FileIntegrityMonitor.Services;

public sealed class MonitorRunner
{
    private readonly FileInventoryScanner _scanner;
    private readonly SnapshotComparer _comparer;
    private readonly AuditLog _auditLog;
    private readonly ConsoleReporter _reporter;
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private readonly Channel<RawFsEvent> _events = Channel.CreateBounded<RawFsEvent>(
        new BoundedChannelOptions(4096)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });
    private HashSet<string> _activeChanges = new(StringComparer.Ordinal);
    private HashSet<string> _activeIssues = new(StringComparer.Ordinal);

    public MonitorRunner(
        FileInventoryScanner scanner,
        SnapshotComparer comparer,
        AuditLog auditLog,
        ConsoleReporter reporter)
    {
        _scanner = scanner;
        _comparer = comparer;
        _auditLog = auditLog;
        _reporter = reporter;
    }

    public async Task RunAsync(
        LoadedConfig loaded,
        BaselineDocument baseline,
        CancellationToken cancellationToken)
    {
        using var watcherCollection = CreateWatchers(loaded);

        _reporter.Info(
            $"Мониторинг запущен. Baseline: {baseline.Files.Count} файлов; " +
            $"полная сверка каждые {loaded.Value.PeriodicScanSeconds} сек.");
        _reporter.Info("Для остановки нажмите Ctrl+C.");

        await RunScanAsync("startup", loaded, baseline, cancellationToken);

        var eventTask = ProcessEventsAsync(loaded, baseline, cancellationToken);
        var periodicTask = RunPeriodicScansAsync(loaded, baseline, cancellationToken);
        await Task.WhenAll(eventTask, periodicTask);
    }

    private async Task ProcessEventsAsync(
        LoadedConfig loaded,
        BaselineDocument baseline,
        CancellationToken cancellationToken)
    {
        while (await _events.Reader.WaitToReadAsync(cancellationToken))
        {
            var batch = new List<RawFsEvent>();
            DrainEvents(batch);

            while (true)
            {
                await Task.Delay(loaded.Value.DebounceMilliseconds, cancellationToken);
                var countBefore = batch.Count;
                DrainEvents(batch);
                if (batch.Count == countBefore)
                {
                    break;
                }
            }

            var hasWatcherError = batch.Any(x => x.Kind == "WatcherError");
            var source = hasWatcherError ? "watcher-error" : "filesystem-event";
            await RunScanAsync(source, loaded, baseline, cancellationToken);
        }
    }

    private async Task RunPeriodicScansAsync(
        LoadedConfig loaded,
        BaselineDocument baseline,
        CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(loaded.Value.PeriodicScanSeconds));
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            await RunScanAsync("periodic", loaded, baseline, cancellationToken);
        }
    }

    private async Task RunScanAsync(
        string source,
        LoadedConfig loaded,
        BaselineDocument baseline,
        CancellationToken cancellationToken)
    {
        await _scanGate.WaitAsync(cancellationToken);
        try
        {
            var scan = await _scanner.ScanAsync(loaded, cancellationToken);
            var changes = _comparer.Compare(baseline, scan, loaded.Value);
            var currentFingerprints = changes.Select(x => x.Fingerprint()).ToHashSet(StringComparer.Ordinal);
            var newChanges = changes
                .Where(x => !_activeChanges.Contains(x.Fingerprint()))
                .ToList();
            var resolvedCount = _activeChanges.Count(x => !currentFingerprints.Contains(x));

            if (newChanges.Count > 0)
            {
                _reporter.Warning(
                    $"Обнаружены новые отклонения: {newChanges.Count} (источник запуска: {source}).");
                _reporter.PrintChanges(newChanges);
                await _auditLog.AppendChangesAsync(
                    loaded.StateDirectory,
                    newChanges,
                    source,
                    cancellationToken);
            }

            if (resolvedCount > 0)
            {
                _reporter.Success($"Отклонения, которые больше не наблюдаются: {resolvedCount}.");
                await _auditLog.AppendSystemAsync(
                    loaded.StateDirectory,
                    "DeviationResolved",
                    source,
                    null,
                    $"Resolved deviations: {resolvedCount}",
                    cancellationToken);
            }

            var issueFingerprints = scan.Issues
                .Select(IssueFingerprint)
                .ToHashSet(StringComparer.Ordinal);
            var newIssues = scan.Issues
                .Where(issue => !_activeIssues.Contains(IssueFingerprint(issue)))
                .ToList();

            if (newIssues.Count > 0)
            {
                _reporter.PrintIssues(newIssues);
                foreach (var issue in newIssues)
                {
                    await _auditLog.AppendSystemAsync(
                        loaded.StateDirectory,
                        "ScanIssue",
                        source,
                        issue.Path,
                        $"{issue.Kind}: {issue.Message}",
                        cancellationToken);
                }
            }

            _activeChanges = currentFingerprints;
            _activeIssues = issueFingerprints;
        }
        finally
        {
            _scanGate.Release();
        }
    }

    private WatcherCollection CreateWatchers(LoadedConfig loaded)
    {
        var watchers = new List<FileSystemWatcher>();

        foreach (var target in loaded.Value.Targets)
        {
            var targetPath = PathUtilities.ExpandPath(target.Path, loaded.ConfigDirectory);
            string watchDirectory;
            string filter;
            bool includeSubdirectories;

            if (Directory.Exists(targetPath))
            {
                watchDirectory = targetPath;
                filter = "*";
                includeSubdirectories = target.IncludeSubdirectories;
            }
            else
            {
                watchDirectory = Path.GetDirectoryName(targetPath) ?? loaded.ConfigDirectory;
                filter = Path.GetFileName(targetPath);
                includeSubdirectories = false;

                if (!Directory.Exists(watchDirectory))
                {
                    _reporter.Warning(
                        $"Watcher не создан для отсутствующего пути: {targetPath}. " +
                        "Периодическая сверка продолжит проверку.");
                    continue;
                }
            }

            var watcher = new FileSystemWatcher(watchDirectory, filter)
            {
                IncludeSubdirectories = includeSubdirectories,
                NotifyFilter = NotifyFilters.FileName |
                               NotifyFilters.DirectoryName |
                               NotifyFilters.LastWrite |
                               NotifyFilters.Size |
                               NotifyFilters.Attributes,
                InternalBufferSize = 32 * 1024
            };

            watcher.Created += (_, args) => Enqueue("Created", args.FullPath, null, loaded.StateDirectory);
            watcher.Changed += (_, args) => Enqueue("Changed", args.FullPath, null, loaded.StateDirectory);
            watcher.Deleted += (_, args) => Enqueue("Deleted", args.FullPath, null, loaded.StateDirectory);
            watcher.Renamed += (_, args) => Enqueue("Renamed", args.FullPath, args.OldFullPath, loaded.StateDirectory);
            watcher.Error += (_, args) =>
                _events.Writer.TryWrite(new RawFsEvent(
                    "WatcherError",
                    watchDirectory,
                    null,
                    args.GetException()?.Message));
            watcher.EnableRaisingEvents = true;
            watchers.Add(watcher);
        }

        return new WatcherCollection(watchers);
    }

    private void Enqueue(string kind, string path, string? oldPath, string stateDirectory)
    {
        try
        {
            if (PathUtilities.IsSameOrUnder(path, stateDirectory) ||
                (oldPath is not null && PathUtilities.IsSameOrUnder(oldPath, stateDirectory)))
            {
                return;
            }
        }
        catch (Exception)
        {
            // A malformed transient path must not terminate the watcher callback.
        }

        _events.Writer.TryWrite(new RawFsEvent(kind, path, oldPath, null));
    }

    private void DrainEvents(List<RawFsEvent> target)
    {
        while (_events.Reader.TryRead(out var fileEvent))
        {
            target.Add(fileEvent);
        }
    }

    private static string IssueFingerprint(ScanIssue issue)
        => $"{issue.Kind}|{issue.Path}|{issue.Message}";

    private sealed record RawFsEvent(string Kind, string Path, string? OldPath, string? Details);

    private sealed class WatcherCollection : IDisposable
    {
        private readonly IReadOnlyList<FileSystemWatcher> _watchers;

        public WatcherCollection(IReadOnlyList<FileSystemWatcher> watchers)
        {
            _watchers = watchers;
        }

        public void Dispose()
        {
            foreach (var watcher in _watchers)
            {
                watcher.Dispose();
            }
        }
    }
}

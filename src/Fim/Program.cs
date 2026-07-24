using System.Text;
using FileIntegrityMonitor.Cli;
using FileIntegrityMonitor.Configuration;
using FileIntegrityMonitor.Infrastructure;
using FileIntegrityMonitor.Services;

namespace FileIntegrityMonitor;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var reporter = new ConsoleReporter();

        try
        {
            var cli = CliArguments.Parse(args);
            if (cli.Command is "help" or "--help" or "-h")
            {
                PrintHelp();
                return 0;
            }

            using var cancellation = CreateCancellationSource(reporter);
            var configStore = new ConfigStore();
            var scanner = new FileInventoryScanner(new HashService(), new GlobMatcher());
            var baselineStore = new BaselineStore();
            var comparer = new SnapshotComparer();
            var auditLog = new AuditLog();

            return cli.Command switch
            {
                "init" => await InitializeAsync(
                    cli,
                    configStore,
                    scanner,
                    baselineStore,
                    auditLog,
                    reporter,
                    cancellation.Token),
                "baseline" => await RebuildBaselineAsync(
                    cli,
                    configStore,
                    scanner,
                    baselineStore,
                    auditLog,
                    reporter,
                    cancellation.Token),
                "scan" => await ScanAsync(
                    cli,
                    configStore,
                    scanner,
                    baselineStore,
                    comparer,
                    auditLog,
                    reporter,
                    cancellation.Token),
                "watch" => await WatchAsync(
                    cli,
                    configStore,
                    scanner,
                    baselineStore,
                    comparer,
                    auditLog,
                    reporter,
                    cancellation.Token),
                "status" => await StatusAsync(
                    cli,
                    configStore,
                    baselineStore,
                    auditLog,
                    reporter,
                    cancellation.Token),
                "verify-log" => await VerifyLogAsync(
                    cli,
                    configStore,
                    auditLog,
                    reporter,
                    cancellation.Token),
                _ => UnknownCommand(cli.Command)
            };
        }
        catch (OperationCanceledException)
        {
            reporter.Info("Операция остановлена.");
            return 130;
        }
        catch (Exception exception)
        {
            reporter.Error(exception.Message);
            return 1;
        }
    }

    private static async Task<int> InitializeAsync(
        CliArguments cli,
        ConfigStore configStore,
        FileInventoryScanner scanner,
        BaselineStore baselineStore,
        AuditLog auditLog,
        ConsoleReporter reporter,
        CancellationToken cancellationToken)
    {
        var created = await configStore.EnsureCreatedAsync(cli.ConfigPath, cancellationToken);
        if (created)
        {
            reporter.Success($"Создана конфигурация: {Path.GetFullPath(cli.ConfigPath)}");
            reporter.Info("Создан безопасный демонстрационный каталог ./monitored.");
        }

        var loaded = await configStore.LoadAsync(cli.ConfigPath, cancellationToken);
        using var processLock = ProcessLock.Acquire(loaded.StateDirectory);

        var existing = await baselineStore.LoadAsync(loaded.StateDirectory, cancellationToken);
        if (existing is not null && !cli.Force)
        {
            reporter.Error("Baseline уже существует. Используйте baseline --force для явной перестройки.");
            return 1;
        }

        return await BuildAndSaveBaselineAsync(
            "BaselineInitialized",
            "init",
            cli.Force,
            loaded,
            scanner,
            baselineStore,
            auditLog,
            reporter,
            cancellationToken);
    }

    private static async Task<int> RebuildBaselineAsync(
        CliArguments cli,
        ConfigStore configStore,
        FileInventoryScanner scanner,
        BaselineStore baselineStore,
        AuditLog auditLog,
        ConsoleReporter reporter,
        CancellationToken cancellationToken)
    {
        var loaded = await configStore.LoadAsync(cli.ConfigPath, cancellationToken);
        using var processLock = ProcessLock.Acquire(loaded.StateDirectory);

        if (!cli.Force)
        {
            reporter.Error("Перестройка доверенного baseline требует флаг --force.");
            return 1;
        }

        return await BuildAndSaveBaselineAsync(
            "BaselineRebuilt",
            "baseline-command",
            force: true,
            loaded,
            scanner,
            baselineStore,
            auditLog,
            reporter,
            cancellationToken);
    }

    private static async Task<int> BuildAndSaveBaselineAsync(
        string eventType,
        string source,
        bool force,
        LoadedConfig loaded,
        FileInventoryScanner scanner,
        BaselineStore baselineStore,
        AuditLog auditLog,
        ConsoleReporter reporter,
        CancellationToken cancellationToken)
    {
        reporter.Info("Сканирование файлов для baseline...");
        var scan = await scanner.ScanAsync(loaded, cancellationToken);
        reporter.PrintIssues(scan.Issues);

        if (scan.Issues.Count > 0 && !force)
        {
            reporter.Error(
                "Baseline не создан: сканирование завершилось с ошибками. " +
                "Исправьте права/пути либо повторите init --force, осознавая риск неполного baseline.");
            return 1;
        }

        var baseline = await baselineStore.SaveAsync(
            loaded.StateDirectory,
            scan.Files,
            cancellationToken);
        await auditLog.AppendSystemAsync(
            loaded.StateDirectory,
            eventType,
            source,
            baselineStore.GetPath(loaded.StateDirectory),
            $"Files: {baseline.Files.Count}; contentHash: {baseline.ContentHash}",
            cancellationToken);

        reporter.Success(
            $"Baseline сохранён: {baseline.Files.Count} файлов, SHA-256 документа {baseline.ContentHash}.");
        return 0;
    }

    private static async Task<int> ScanAsync(
        CliArguments cli,
        ConfigStore configStore,
        FileInventoryScanner scanner,
        BaselineStore baselineStore,
        SnapshotComparer comparer,
        AuditLog auditLog,
        ConsoleReporter reporter,
        CancellationToken cancellationToken)
    {
        var loaded = await configStore.LoadAsync(cli.ConfigPath, cancellationToken);
        using var processLock = ProcessLock.Acquire(loaded.StateDirectory);
        var baseline = await baselineStore.LoadAsync(loaded.StateDirectory, cancellationToken)
            ?? throw new InvalidOperationException("Baseline не найден. Выполните init.");

        var scan = await scanner.ScanAsync(loaded, cancellationToken);
        var changes = comparer.Compare(baseline, scan, loaded.Value);
        reporter.PrintIssues(scan.Issues);

        if (changes.Count == 0)
        {
            reporter.Success($"Изменений нет. Проверено файлов: {scan.Files.Count}.");
        }
        else
        {
            reporter.Warning($"Обнаружено изменений относительно baseline: {changes.Count}.");
            reporter.PrintChanges(changes);
            await auditLog.AppendChangesAsync(
                loaded.StateDirectory,
                changes,
                "manual-scan",
                cancellationToken);
        }

        if (cli.Accept)
        {
            if (scan.Issues.Count > 0 && !cli.Force)
            {
                reporter.Error(
                    "Нельзя принять неполный снимок при наличии ошибок. " +
                    "Исправьте ошибки либо добавьте --force.");
                return 1;
            }

            var accepted = await baselineStore.SaveAsync(
                loaded.StateDirectory,
                scan.Files,
                cancellationToken);
            await auditLog.AppendSystemAsync(
                loaded.StateDirectory,
                "BaselineAccepted",
                "manual-scan",
                baselineStore.GetPath(loaded.StateDirectory),
                $"Files: {accepted.Files.Count}; contentHash: {accepted.ContentHash}",
                cancellationToken);
            reporter.Success("Текущее состояние принято как новый baseline.");
            return 0;
        }

        return changes.Count > 0 ? 2 : 0;
    }

    private static async Task<int> WatchAsync(
        CliArguments cli,
        ConfigStore configStore,
        FileInventoryScanner scanner,
        BaselineStore baselineStore,
        SnapshotComparer comparer,
        AuditLog auditLog,
        ConsoleReporter reporter,
        CancellationToken cancellationToken)
    {
        var loaded = await configStore.LoadAsync(cli.ConfigPath, cancellationToken);
        using var processLock = ProcessLock.Acquire(loaded.StateDirectory);
        var baseline = await baselineStore.LoadAsync(loaded.StateDirectory, cancellationToken)
            ?? throw new InvalidOperationException("Baseline не найден. Выполните init.");

        var runner = new MonitorRunner(scanner, comparer, auditLog, reporter);
        await runner.RunAsync(loaded, baseline, cancellationToken);
        return 0;
    }

    private static async Task<int> StatusAsync(
        CliArguments cli,
        ConfigStore configStore,
        BaselineStore baselineStore,
        AuditLog auditLog,
        ConsoleReporter reporter,
        CancellationToken cancellationToken)
    {
        var loaded = await configStore.LoadAsync(cli.ConfigPath, cancellationToken);
        using var processLock = ProcessLock.Acquire(loaded.StateDirectory);
        var baseline = await baselineStore.LoadAsync(loaded.StateDirectory, cancellationToken);
        var verification = await auditLog.VerifyAsync(loaded.StateDirectory, cancellationToken);

        reporter.Info($"Конфигурация: {loaded.ConfigPath}");
        reporter.Info($"Каталог состояния: {loaded.StateDirectory}");
        reporter.Info($"Целей мониторинга: {loaded.Value.Targets.Count}");

        if (baseline is null)
        {
            reporter.Warning("Baseline отсутствует.");
        }
        else
        {
            reporter.Success(
                $"Baseline: {baseline.Files.Count} файлов, создан {baseline.GeneratedUtc:O}, " +
                $"checksum {baseline.ContentHash}.");
        }

        if (verification.IsValid)
        {
            reporter.Success(verification.Message);
            return 0;
        }

        reporter.Error(verification.Message);
        return 3;
    }

    private static async Task<int> VerifyLogAsync(
        CliArguments cli,
        ConfigStore configStore,
        AuditLog auditLog,
        ConsoleReporter reporter,
        CancellationToken cancellationToken)
    {
        var loaded = await configStore.LoadAsync(cli.ConfigPath, cancellationToken);
        using var processLock = ProcessLock.Acquire(loaded.StateDirectory);
        var verification = await auditLog.VerifyAsync(loaded.StateDirectory, cancellationToken);

        if (verification.IsValid)
        {
            reporter.Success(verification.Message);
            return 0;
        }

        reporter.Error(verification.Message);
        return 3;
    }

    private static CancellationTokenSource CreateCancellationSource(ConsoleReporter reporter)
    {
        var source = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            reporter.Info("Получен сигнал остановки...");
            source.Cancel();
        };
        return source;
    }

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"Неизвестная команда: {command}");
        PrintHelp();
        return 1;
    }

    private static void PrintHelp()
    {
        Console.WriteLine(
            """
            File Integrity Monitor (FIM) — .NET/C#

            Использование:
              fim init [--config PATH] [--force]
                  Создать конфигурацию (если её нет) и доверенный baseline.

              fim scan [--config PATH] [--accept] [--force]
                  Разово сравнить файловую систему с baseline.
                  Код возврата 2 означает, что обнаружены изменения.
                  --accept принимает текущее состояние как новый baseline.

              fim watch [--config PATH]
                  Запустить real-time watcher и периодические полные сверки.

              fim baseline --force [--config PATH]
                  Явно перестроить доверенный baseline.

              fim status [--config PATH]
                  Показать состояние baseline и проверить журнал.

              fim verify-log [--config PATH]
                  Проверить последовательность и hash chain audit.jsonl.

            Основные файлы:
              fimconfig.json       настройки
              .fim/baseline.json   доверенный снимок
              .fim/audit.jsonl     журнал событий с цепочкой SHA-256

            Примеры:
              dotnet run --project src/Fim -- init
              dotnet run --project src/Fim -- scan
              dotnet run --project src/Fim -- watch
              dotnet run --project src/Fim -- scan --accept
            """);
    }
}

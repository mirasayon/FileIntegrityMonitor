using System.Text.Json;
using FileIntegrityMonitor.Infrastructure;

namespace FileIntegrityMonitor.Configuration;

public sealed class ConfigStore
{
    public async Task<bool> EnsureCreatedAsync(string configPath, CancellationToken cancellationToken)
    {
        var fullPath = PathUtilities.NormalizePath(configPath);
        if (File.Exists(fullPath))
        {
            return false;
        }

        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("Не удалось определить каталог конфигурации.");
        Directory.CreateDirectory(directory);

        var config = new FimConfig();
        var json = JsonSerializer.Serialize(config, JsonDefaults.Pretty);
        await File.WriteAllTextAsync(fullPath, json + Environment.NewLine, cancellationToken);

        var demoDirectory = PathUtilities.ExpandPath("./monitored", directory);
        Directory.CreateDirectory(demoDirectory);
        return true;
    }

    public async Task<LoadedConfig> LoadAsync(string configPath, CancellationToken cancellationToken)
    {
        var fullPath = PathUtilities.NormalizePath(configPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(
                $"Конфигурация не найдена: {fullPath}. Сначала выполните команду init.",
                fullPath);
        }

        await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var config = await JsonSerializer.DeserializeAsync<FimConfig>(stream, JsonDefaults.Pretty, cancellationToken)
            ?? throw new InvalidDataException("Конфигурация пуста или имеет неверный формат.");

        Validate(config);
        var configDirectory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("Не удалось определить каталог конфигурации.");
        var stateDirectory = PathUtilities.ExpandPath(config.StateDirectory, configDirectory);

        return new LoadedConfig(fullPath, configDirectory, stateDirectory, config);
    }

    private static void Validate(FimConfig config)
    {
        if (config.SchemaVersion != 1)
        {
            throw new InvalidDataException($"Неподдерживаемая версия конфигурации: {config.SchemaVersion}.");
        }

        if (config.Targets.Count == 0)
        {
            throw new InvalidDataException("В конфигурации должен быть хотя бы один targets[] элемент.");
        }

        if (config.PeriodicScanSeconds < 5)
        {
            throw new InvalidDataException("periodicScanSeconds должен быть не меньше 5.");
        }

        if (config.DebounceMilliseconds < 50)
        {
            throw new InvalidDataException("debounceMilliseconds должен быть не меньше 50.");
        }

        if (config.MaxHashRetries < 1 || config.MaxHashRetries > 20)
        {
            throw new InvalidDataException("maxHashRetries должен находиться в диапазоне 1..20.");
        }

        foreach (var target in config.Targets)
        {
            if (string.IsNullOrWhiteSpace(target.Path))
            {
                throw new InvalidDataException("targets[].path не может быть пустым.");
            }

            if (target.Includes.Count == 0)
            {
                target.Includes.Add("**/*");
            }
        }
    }
}

public sealed record LoadedConfig(
    string ConfigPath,
    string ConfigDirectory,
    string StateDirectory,
    FimConfig Value);

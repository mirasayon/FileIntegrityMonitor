namespace FileIntegrityMonitor.Cli;

public sealed class CliArguments
{
    public string Command { get; private init; } = "help";
    public string ConfigPath { get; private init; } = "fimconfig.json";
    public bool Force { get; private init; }
    public bool Accept { get; private init; }

    public static CliArguments Parse(string[] args)
    {
        if (args.Length == 0)
        {
            return new CliArguments();
        }

        var command = args[0].ToLowerInvariant();
        var configPath = "fimconfig.json";
        var force = false;
        var accept = false;

        for (var index = 1; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--config" or "-c":
                    if (index + 1 >= args.Length)
                    {
                        throw new ArgumentException("После --config требуется путь к JSON-файлу.");
                    }

                    configPath = args[++index];
                    break;
                case "--force":
                    force = true;
                    break;
                case "--accept":
                    accept = true;
                    break;
                case "--help" or "-h":
                    command = "help";
                    break;
                default:
                    throw new ArgumentException($"Неизвестный аргумент: {args[index]}");
            }
        }

        return new CliArguments
        {
            Command = command,
            ConfigPath = configPath,
            Force = force,
            Accept = accept
        };
    }
}

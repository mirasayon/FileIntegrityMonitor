namespace FileIntegrityMonitor.Configuration;

public sealed class FimConfig
{
    public int SchemaVersion { get; set; } = 1;
    public string StateDirectory { get; set; } = ".fim";
    public int PeriodicScanSeconds { get; set; } = 300;
    public int DebounceMilliseconds { get; set; } = 750;
    public int MaxHashRetries { get; set; } = 3;
    public int HashRetryDelayMilliseconds { get; set; } = 150;
    public long MaxFileSizeBytes { get; set; }
    public bool DetectMetadataChanges { get; set; } = true;
    public bool FollowSymbolicLinks { get; set; }
    public List<string> GlobalExcludes { get; set; } =
    [
        "**/.git/**",
        "**/bin/**",
        "**/obj/**",
        "**/*.tmp",
        "**/~*"
    ];

    public List<WatchTarget> Targets { get; set; } =
    [
        new WatchTarget
        {
            Path = "./monitored",
            IncludeSubdirectories = true,
            Includes = ["**/*"]
        }
    ];
}

public sealed class WatchTarget
{
    public required string Path { get; set; }
    public bool IncludeSubdirectories { get; set; } = true;
    public List<string> Includes { get; set; } = ["**/*"];
    public List<string> Excludes { get; set; } = [];
}

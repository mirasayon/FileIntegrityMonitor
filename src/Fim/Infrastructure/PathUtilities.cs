namespace FileIntegrityMonitor.Infrastructure;

public static class PathUtilities
{
    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static StringComparison PathComparison { get; } =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string ExpandPath(string path, string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var expanded = Environment.ExpandEnvironmentVariables(path.Trim());
        if (expanded == "~")
        {
            expanded = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
        else if (expanded.StartsWith($"~{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                 expanded.StartsWith("~/", StringComparison.Ordinal))
        {
            expanded = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                expanded[2..]);
        }

        if (!Path.IsPathRooted(expanded))
        {
            expanded = Path.Combine(baseDirectory, expanded);
        }

        return NormalizePath(expanded);
    }

    public static string NormalizePath(string path)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        return root is not null && PathComparer.Equals(full, root)
            ? full
            : Path.TrimEndingDirectorySeparator(full);
    }

    public static string NormalizeForMatch(string path)
        => path.Replace(Path.DirectorySeparatorChar, '/').Replace(Path.AltDirectorySeparatorChar, '/');

    public static bool IsSameOrUnder(string path, string prefix)
    {
        var normalizedPath = NormalizePath(path);
        var normalizedPrefix = NormalizePath(prefix);

        if (PathComparer.Equals(normalizedPath, normalizedPrefix))
        {
            return true;
        }

        var prefixWithSeparator = normalizedPrefix.EndsWith(Path.DirectorySeparatorChar)
            ? normalizedPrefix
            : normalizedPrefix + Path.DirectorySeparatorChar;
        return normalizedPath.StartsWith(prefixWithSeparator, PathComparison);
    }
}

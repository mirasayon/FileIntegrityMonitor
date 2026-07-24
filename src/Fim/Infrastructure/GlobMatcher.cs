using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace FileIntegrityMonitor.Infrastructure;

public sealed class GlobMatcher
{
    private readonly ConcurrentDictionary<string, Regex> _cache = new(StringComparer.Ordinal);

    public bool IsMatch(string normalizedPath, IEnumerable<string> patterns)
    {
        foreach (var pattern in patterns)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                continue;
            }

            var normalizedPattern = pattern.Replace('\\', '/');
            var regex = _cache.GetOrAdd(normalizedPattern, BuildRegex);
            if (regex.IsMatch(normalizedPath))
            {
                return true;
            }
        }

        return false;
    }

    private static Regex BuildRegex(string pattern)
    {
        var builder = new StringBuilder("^");

        for (var i = 0; i < pattern.Length; i++)
        {
            var character = pattern[i];
            if (character == '*')
            {
                var isDouble = i + 1 < pattern.Length && pattern[i + 1] == '*';
                if (isDouble)
                {
                    i++;
                    var followedBySlash = i + 1 < pattern.Length && pattern[i + 1] == '/';
                    if (followedBySlash)
                    {
                        i++;
                        builder.Append("(?:.*/)?");
                    }
                    else
                    {
                        builder.Append(".*");
                    }
                }
                else
                {
                    builder.Append("[^/]*");
                }
            }
            else if (character == '?')
            {
                builder.Append("[^/]");
            }
            else
            {
                builder.Append(Regex.Escape(character.ToString()));
            }
        }

        builder.Append('$');
        var options = RegexOptions.Compiled | RegexOptions.CultureInvariant;
        if (OperatingSystem.IsWindows())
        {
            options |= RegexOptions.IgnoreCase;
        }

        return new Regex(builder.ToString(), options, TimeSpan.FromSeconds(1));
    }
}

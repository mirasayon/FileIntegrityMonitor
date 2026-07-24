using FileIntegrityMonitor.Domain;

namespace FileIntegrityMonitor.Services;

public sealed class ConsoleReporter
{
    private readonly bool _useColor = !Console.IsOutputRedirected;

    public void Info(string message) => Write("INFO", ConsoleColor.Cyan, message);
    public void Success(string message) => Write("OK", ConsoleColor.Green, message);
    public void Warning(string message) => Write("WARN", ConsoleColor.Yellow, message);
    public void Error(string message) => Write("ERROR", ConsoleColor.Red, message);

    public void PrintChanges(IEnumerable<ChangeRecord> changes)
    {
        foreach (var change in changes)
        {
            var text = change.Kind switch
            {
                ChangeKind.Renamed => $"{change.OldPath} -> {change.Path}",
                _ => change.Path
            };

            var color = change.Kind switch
            {
                ChangeKind.Created => ConsoleColor.Green,
                ChangeKind.Deleted => ConsoleColor.Red,
                ChangeKind.Modified => ConsoleColor.Yellow,
                ChangeKind.MetadataChanged => ConsoleColor.DarkYellow,
                ChangeKind.Renamed => ConsoleColor.Magenta,
                _ => ConsoleColor.Gray
            };

            Write(change.Kind.ToString().ToUpperInvariant(), color, text);
            if (!string.IsNullOrWhiteSpace(change.Details))
            {
                Console.WriteLine($"       {change.Details}");
            }
        }
    }

    public void PrintIssues(IEnumerable<ScanIssue> issues)
    {
        foreach (var issue in issues)
        {
            Warning($"{issue.Kind}: {issue.Path} — {issue.Message}");
        }
    }

    private void Write(string prefix, ConsoleColor color, string message)
    {
        if (_useColor)
        {
            var previous = Console.ForegroundColor;
            Console.ForegroundColor = color;
            Console.Write($"[{prefix}] ");
            Console.ForegroundColor = previous;
            Console.WriteLine(message);
        }
        else
        {
            Console.WriteLine($"[{prefix}] {message}");
        }
    }
}

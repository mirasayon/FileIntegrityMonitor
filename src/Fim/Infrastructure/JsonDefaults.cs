using System.Text.Json;
using System.Text.Json.Serialization;

namespace FileIntegrityMonitor.Infrastructure;

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Pretty = Create(writeIndented: true);
    public static readonly JsonSerializerOptions Compact = Create(writeIndented: false);

    private static JsonSerializerOptions Create(bool writeIndented)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = writeIndented
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}

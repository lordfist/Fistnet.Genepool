#nullable enable
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fistnet.Genepool.Control.Observatory;

/// <summary>One rendered view. Neither the engine nor the scene tree crosses the writer boundary.</summary>
public sealed record ObsCapture(ViewFrame Frame, ViewFrame? Details, object Viewer, byte[]? Png,
    DateTimeOffset CapturedUtc, double ReadbackMs, string? ImageNote);

/// <summary>Store-wide limits, with space for owner pins inside the total. Zero disables a trigger.</summary>
public sealed record ObsPolicy(int BudgetMiB = 256, int PinMiB = 64, int SnapshotsPerRun = 32,
    int CompletedRuns = 10, int MaxDays = 7, int IntervalSeconds = 0, int PopulationDropPercent = 0,
    int DominancePercent = 0)
{
    public void Validate()
    {
        if (BudgetMiB is < 8 or > 4096 || PinMiB < 0 || PinMiB > BudgetMiB - 4 ||
            SnapshotsPerRun is < 1 or > 256 || CompletedRuns is < 1 or > 100 || MaxDays is < 1 or > 3650 ||
            IntervalSeconds is < 0 or > 86400 || PopulationDropPercent is < 0 or > 100 || DominancePercent is < 0 or > 100)
            throw new InvalidDataException("Invalid Observatory policy. Check the limits in SCHEMA.md.");
    }
}

/// <summary>Shared wire conventions for the portable v1 folder.</summary>
public static class ObsJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IncludeFields = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() }
    };

    public static byte[] Bytes(object value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    // Only for small control files under an already checked root, never for a data page.
    public static T Read<T>(string file)
    {
        if ((File.GetAttributes(file) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Expected a regular Observatory file.");
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length is < 1 or > 65536) throw new InvalidDataException("Invalid Observatory control file size.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        ReadOnlySpan<byte> json = bytes;
        if (json.StartsWith(System.Text.Encoding.UTF8.Preamble)) json = json[3..];
        return JsonSerializer.Deserialize<T>(json, Options) ?? throw new InvalidDataException("Empty Observatory record.");
    }
}

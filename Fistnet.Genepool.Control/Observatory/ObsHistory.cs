#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Fistnet.Genepool.Control.Observatory;

/// <summary>One run, one background consumer. Only chart points and small summaries survive an observation.</summary>
public sealed class ObsHistory
{
    private readonly Queue<Bucket> recent = new(), tens = new(), hundreds = new();
    private readonly Queue<object> samples = new();
    private readonly Queue<Alert> events = new();
    private ViewHistory? latest;
    private int? firstSeason;
    private long observedPoints, observedFrames, observedEvents;
    private bool dropping;
    private string? dominant;

    private sealed record Alert(int Season, string Kind, int ThresholdPercent, int Population,
        int? PreviousSeason = null, int? PreviousPopulation = null, string? Key = null, int? Count = null);

    /// <summary>Returns the last new trigger kind, not a promise of a capture at the triggering season.</summary>
    public string? Observe(ViewFrame frame, ObsPolicy policy)
    {
        if (latest != null && frame.Season <= latest.Season) return null;
        string? reason = null;
        foreach (ViewHistory point in frame.History)
        {
            if (point.Season <= (latest?.Season ?? -1) || point.Season > frame.Season) continue;
            reason = Append(point, policy.PopulationDropPercent) ?? reason;
        }
        if (latest?.Season != frame.Season)
        {
            var current = new ViewHistory(frame.Season, frame.Population, frame.LocalFood, frame.StoredFood,
                frame.Births, frame.Deaths, frame.ActionCounts.Sum(a => a.Count));
            reason = Append(current, policy.PopulationDropPercent) ?? reason;
        }

        // The rolling chart has no cell data. Never copy today's species or signals into intervening seasons.
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (ViewCell cell in frame.Cells)
            if (cell.OrganismId.HasValue) counts[cell.PatternKey] = counts.GetValueOrDefault(cell.PatternKey) + 1;
        var top = counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(5)
            .Select(p => new { p.Key, Count = p.Value }).ToArray();
        samples.Enqueue(new { frame.Season, frame.Population, speciesCount = counts.Count, top, gp16 = Signals(frame.Gp16) });
        observedFrames++;
        if (samples.Count > 256) samples.Dequeue();

        int threshold = policy.DominancePercent;
        string? leader = threshold > 0 && top.Length > 0 && frame.Population > 0 &&
            100L * top[0].Count >= (long)threshold * frame.Population ? top[0].Key : null;
        if (leader != null && leader != dominant)
            reason = Record(new Alert(frame.Season, "dominance", threshold, frame.Population, Key: leader, Count: top[0].Count));
        dominant = leader;
        return reason;
    }

    private string? Append(ViewHistory point, int threshold)
    {
        string? reason = null;
        if (latest != null)
        {
            bool drop = threshold > 0 && latest.Population > 0 &&
                100L * (latest.Population - point.Population) >= (long)threshold * latest.Population;
            if (drop && !dropping)
                reason = Record(new Alert(point.Season, "populationDrop", threshold, point.Population, latest.Season, latest.Population));
            dropping = drop;
        }
        firstSeason ??= point.Season;
        latest = point;
        observedPoints++;
        recent.Enqueue(new Bucket(point.Season, point, 1, new(point.Population), new(point.LocalFood), new(point.StoredFood)));
        if (recent.Count > 1000) tens.Enqueue(Compact(recent));
        if (tens.Count > 900) hundreds.Enqueue(Compact(tens));
        if (hundreds.Count > 900) hundreds.Dequeue();
        return reason;
    }

    private string Record(Alert alert)
    {
        observedEvents++;
        events.Enqueue(alert);
        if (events.Count > 128) events.Dequeue();
        return alert.Kind;
    }

    private static object? Signals(ViewGp16Frame? gp)
    {
        if (gp == null) return null;
        // Four channels per cell in board order. Empty cells contribute zero to both sums.
        double[] publishedSum = new double[4], publishedAbsSum = new double[4];
        for (int i = 0; i < gp.Published.Count; i++)
        {
            float value = gp.Published[i];
            publishedSum[i % 4] += value;
            publishedAbsSum[i % 4] += Math.Abs(value);
        }
        int noAction = 0, same = 0, changed = 0;
        if (gp.Influence != null)
            foreach (byte value in gp.Influence)
                switch ((ViewInfluence)value)
                {
                    case ViewInfluence.NoAction: noAction++; break;
                    case ViewInfluence.Same: same++; break;
                    case ViewInfluence.Changed: changed++; break;
                }
        return new { publishedSum, publishedAbsSum, influence = gp.Influence == null ? null : new { noAction, same, changed } };
    }

    private readonly record struct Measure(long Min, long Max, long Sum)
    {
        public Measure(long value) : this(value, value, value) { }
        public Measure Merge(Measure b) => new(Math.Min(Min, b.Min), Math.Max(Max, b.Max), Sum + b.Sum);
    }

    private readonly record struct Bucket(int FirstSeason, ViewHistory End, int Points, Measure Population, Measure Local, Measure Stored);

    // Ten observations (or ten complete buckets), not ten simulated seasons. Preserve the final
    // cumulative counters instead of summing them. Season bounds and point counts reveal gaps.
    private static Bucket Compact(Queue<Bucket> source)
    {
        Bucket a = source.Dequeue();
        for (int i = 1; i < 10; i++)
        {
            Bucket b = source.Dequeue();
            a = new Bucket(a.FirstSeason, b.End, a.Points + b.Points,
                a.Population.Merge(b.Population), a.Local.Merge(b.Local), a.Stored.Merge(b.Stored));
        }
        return a;
    }

    public IReadOnlyDictionary<string, byte[]> Files()
    {
        const int schemaVersion = 1;
        int? throughSeason = latest?.Season;
        byte[] Coarse(Queue<Bucket> tier) => ObsJson.Bytes(new
        {
            schemaVersion, throughSeason,
            columns = new[] { "firstSeason", "lastSeason", "points", "populationMin", "populationMax", "populationSum",
                "localFoodMin", "localFoodMax", "localFoodSum", "storedFoodMin", "storedFoodMax", "storedFoodSum",
                "birthsAtEnd", "deathsAtEnd", "actionCountAtEnd" },
            rows = tier.Select(b => new long[] { b.FirstSeason, b.End.Season, b.Points,
                b.Population.Min, b.Population.Max, b.Population.Sum, b.Local.Min, b.Local.Max, b.Local.Sum,
                b.Stored.Min, b.Stored.Max, b.Stored.Sum, b.End.Births, b.End.Deaths, b.End.ActionCount })
        });
        return new Dictionary<string, byte[]>
        {
            ["history/recent.json"] = ObsJson.Bytes(new
            {
                schemaVersion, throughSeason, firstSeason, observedPoints,
                missingSeasons = (throughSeason ?? -1) + 1L - observedPoints,
                discardedPoints = observedPoints - recent.Count - 10 * tens.Count - 100 * hundreds.Count,
                columns = new[] { "season", "population", "localFood", "storedFood", "births", "deaths", "actionCount" },
                rows = recent.Select(b => b.End).Select(p => new long[]
                    { p.Season, p.Population, p.LocalFood, p.StoredFood, p.Births, p.Deaths, p.ActionCount })
            }),
            ["history/tens.json"] = Coarse(tens),
            ["history/hundreds.json"] = Coarse(hundreds),
            ["history/samples.json"] = ObsJson.Bytes(new { schemaVersion, throughSeason, observedFrames, rows = samples }),
            ["history/events.json"] = ObsJson.Bytes(new { schemaVersion, throughSeason, observedEvents, rows = events })
        };
    }
}

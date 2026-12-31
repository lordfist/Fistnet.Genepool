#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Control.Observatory;

/// <summary>One detached board frame. No board, worker, viewer or filesystem access.</summary>
public static class ObsSnapshot
{
    private const int CellsPerPage = 200, SpeciesPerPage = 512;

    public static IReadOnlyDictionary<string, byte[]> Build(ObsCapture capture, string viewerId, string runId,
        string captureId, string reason)
    {
        ViewFrame frame = capture.Frame;
        CheckFrame(frame);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Add(files, "settings.json", Settings(frame.Options));
        Add(files, "viewer.json", capture.Viewer);
        Add(files, "summary.json", new
        {
            frame.Season, frame.Age, frame.Width, frame.Height, frame.Status, frame.IsRunning,
            hasFault = frame.Fault != null, frame.AcknowledgedCommand, frame.ActualSeasonsPerSecond,
            frame.LastSeasonMilliseconds, frame.TargetSeasonsPerSecond, frame.Population,
            frame.LocalFood, frame.StoredFood, frame.Births, frame.Deaths, frame.GeneCounts, frame.Markers,
            hasSignals = frame.Gp16 != null, hasInfluence = frame.Gp16?.Influence != null
        });
        AddBoard(files, frame);
        AddSpecies(files, frame);
        AddActions(files, frame);
        if (frame.Selected is { } selected) AddSelection(files, selected);

        // The inspector can be held, or a new selection still pending. Its timestamp and
        // identity describe the display, never the source of selected/ or the board.
        ViewFrame? details = capture.Details;
        string? imageNote = capture.ImageNote;
        if (capture.Png is { Length: > 0 and <= 3_750_000 } png) files.Add("screenshot.png", png);
        else imageNote ??= capture.Png == null ? "No viewport image available." : "Empty or oversized viewport image.";
        Add(files, "manifest.json", new
        {
            schemaVersion = 1, viewerId, runId, engineRunId = frame.RunId, captureId, reason,
            build = typeof(ObsSnapshot).Module.ModuleVersionId.ToString("N"),
            capture.CapturedUtc, frame.Season, selectedId = frame.Selected?.Id, brainSeason = frame.Selected?.Brain?.Season,
            detailsEngineRunId = details?.RunId, detailsSeason = details?.Season, detailsSelectedId = details?.Selected?.Id,
            detailsBrainSeason = details?.Selected?.Brain?.Season, imageNote, capture.ReadbackMs,
            files = files.Keys.OrderBy(path => path, StringComparer.Ordinal).ToArray()
        });
        return files;
    }

    // Whitelist the detached settings, not the random source or any mutable engine state.
    internal static object Settings(SimulationRunOptions options) => new
    {
        options.Mode, options.Seed, options.InitialPopulationPercent, options.InitialCellFood,
        options.FoodRegrowthPerAge, options.InitialOrganismFood, options.FounderRepertoire,
        options.CellExecution, options.Policy
    };

    private static void Add(Dictionary<string, byte[]> files, string path, object value)
    {
        byte[] bytes = ObsJson.Bytes(value);
        // Never truncate JSON or publish a partial page. Each file fits a default text read.
        if (bytes.Length > 64 * 1024) throw new InvalidDataException($"Oversized Observatory page: {path}");
        files.Add(path, bytes);
    }

    private static void CheckFrame(ViewFrame frame)
    {
        int count = frame.Cells.Count;
        if (frame.Width <= 0 || frame.Height <= 0 || count > 10_000 || (long)frame.Width * frame.Height != count ||
            frame.SeasonActions.Count > count || frame.ActionCounts.Count > 8 || frame.GeneCounts.Count > 8 ||
            frame.Markers.Count > 64 || frame.Selected is { Genes.Count: > 8 } or { Trace.Count: > 16 } or { Brain.Turns.Count: > 16 })
            throw new InvalidDataException("Unexpected Observatory frame dimensions.");
        if (frame.Gp16 is { } signals && (signals.Season != frame.Season || signals.Published.Count != 4 * count ||
            signals.Influence is { } comparison && comparison.Count != count))
            throw new InvalidDataException("Signal data does not match the board frame.");
    }

    private static T[] Slice<T>(IReadOnlyList<T> source, int offset, int count)
    {
        var result = new T[count];
        for (int i = 0; i < count; i++) result[i] = source[offset + i];
        return result;
    }

    private static void AddBoard(Dictionary<string, byte[]> files, ViewFrame frame)
    {
        // Flat row-major pages. Published follows the final positions; influence refers to
        // the same coordinates before movement. A missing comparison is not ViewInfluence.None.
        for (int offset = 0; offset < frame.Cells.Count; offset += CellsPerPage)
        {
            int count = Math.Min(CellsPerPage, frame.Cells.Count - offset);
            var cells = Slice(frame.Cells, offset, count);
            var published = frame.Gp16 is { } signals ? Slice(signals.Published, 4 * offset, 4 * count) : null;
            // Byte arrays would serialize as base64 instead of a readable list of enum names.
            var influence = frame.Gp16?.Influence is { } compared
                ? Enumerable.Range(offset, count).Select(i => (ViewInfluence)compared[i]).ToArray() : null;
            string path = FormattableString.Invariant($"board/cells-{offset / CellsPerPage:D4}.json");
            Add(files, path, new { frame.Season, frame.Width, frame.Height, offset, cells, published, influence });
        }
    }

    private static void AddSpecies(Dictionary<string, byte[]> files, ViewFrame frame)
    {
        // ViewFrame.Patterns contains only the top twelve. Count all occupied cells instead.
        var all = frame.Cells.Where(cell => cell.OrganismId.HasValue)
            .GroupBy(cell => cell.PatternKey, StringComparer.Ordinal)
            .Select(group => new { group.Key, count = group.Count() })
            .OrderByDescending(entry => entry.count).ThenBy(entry => entry.Key, StringComparer.Ordinal).ToArray();
        for (int offset = 0; offset < Math.Max(1, all.Length); offset += SpeciesPerPage)
        {
            string path = offset == 0 ? "species.json" : FormattableString.Invariant($"species-{offset / SpeciesPerPage:D4}.json");
            Add(files, path, new
            {
                frame.Season, totalSpecies = all.Length, offset,
                species = all[offset..Math.Min(offset + SpeciesPerPage, all.Length)]
            });
        }
    }

    private static void AddActions(Dictionary<string, byte[]> files, ViewFrame frame)
    {
        // ActionCounts is cumulative and committed. SeasonActions is just the completed
        // cohort, including failed attempts, waits and organisms no longer on the board.
        var results = frame.SeasonActions.Select(entry => entry.Action)
            .GroupBy(action => new { action.Action, action.Result })
            .OrderBy(group => group.Key.Action, StringComparer.Ordinal).ThenBy(group => group.Key.Result, StringComparer.Ordinal)
            .Select(group => new
            {
                group.Key.Action, group.Key.Result, count = group.Count(), moved = group.Count(a => a.Moved),
                births = group.Count(a => a.BirthPlaced), mutations = group.Sum(a => a.Mutations),
                foodGathered = group.Sum(a => a.FoodGathered), foodSpent = group.Sum(a => a.FoodSpent),
                foodTransferred = group.Sum(a => a.FoodTransferred), damage = group.Sum(a => a.Damage), healing = group.Sum(a => a.Healing)
            }).ToArray();
        Add(files, "actions.json", new { frame.Season, frame.ActionCounts, observedActors = frame.SeasonActions.Count, results });
    }

    private static void CheckBrain(ViewBrain brain)
    {
        if (brain.Weights.Count > Gp8Kernel.Weights || brain.Activations.Count > 8 || brain.Learned.Count > 8 ||
            brain.Gp16 is { } state && (state.Weights.Count > Gp16Kernel.Weights || state.Activations.Count > 8 || state.Published.Count > 4))
            throw new InvalidDataException("Oversized brain state.");
        foreach (var turn in brain.Turns)
        {
            // A turn without a look has empty arrays, not zero-padded sensor rows.
            if (turn.Genes.Count > 8 || turn.Weights.Count > Gp8Kernel.Weights || turn.Sensors.Count > Gp8Kernel.Inputs ||
                turn.Before.Count > 8 || turn.Learned.Count > 8 || turn.After.Count > 8 || turn.Around.Count > 9)
                throw new InvalidDataException("Oversized decision record.");
            if (turn.Gp16 is { } part && (part.Weights.Count > Gp16Kernel.Weights || part.Before.Count > 8 ||
                part.Received.Count > 8 || part.After.Count > 8 || part.Sent.Count > 4 || part.Published is { Count: > 4 } ||
                part.Sources.Count > 9 || part.Sources.Any(source => source.Values.Count > 4)))
                throw new InvalidDataException("Oversized inference record.");
        }
    }

    private static void AddSelection(Dictionary<string, byte[]> files, ViewOrganism actor)
    {
        Add(files, "selected/organism.json", new
        {
            actor.Id, actor.Parent1Id, actor.Parent2Id, actor.Generation, actor.X, actor.Y, actor.IsAlive,
            actor.Health, actor.Food, actor.LocalFood, actor.Age, actor.SequenceAge, actor.LifetimeSeasons,
            actor.ChildrenObserved, actor.Pattern, trace = actor.Trace.Select(a => new
            {
                a.Season, a.Slot, a.Action, a.Target, a.Result, a.ResourceChangesObserved,
                foodChange = a.ResourceChangesObserved ? a.FoodChange : (int?)null,
                healthChange = a.ResourceChangesObserved ? a.HealthChange : (int?)null,
                reward = a.Slot >= 0 ? a.Reward : (float?)null,
                a.SourceX, a.SourceY, a.DestinationX, a.DestinationY, a.Policy, a.ChoiceLabel,
                a.FoodGathered, a.FoodSpent, a.FoodTransferred, a.Damage, a.Healing, a.BirthPlaced, a.Moved,
                a.TargetX, a.TargetY, a.Mutations, a.BirthX, a.BirthY,
                birthOrganismId = a.BirthOrganismId != 0 ? a.BirthOrganismId : (long?)null
            }).ToArray()
        });
        Add(files, "selected/dna.json", new { actor.Id, actor.Pattern, actor.Genes });
        if (actor.Brain is not { } brain) return;
        CheckBrain(brain);

        // Do not serialize ViewBrain recursively: Turns, LastTurn and LastLook would
        // duplicate whole decisions, which have their own season-specific weights.
        Add(files, "selected/brain.json", new
        {
            actor.Id, brain.Season, brain.Weights, brain.Activations, brain.Learned, brain.Lights,
            brain.SameSpeciesOnly, brain.CheckSpecies, brain.Gp16, turnCount = brain.Turns.Count,
            lastTurnSeason = brain.LastTurn?.Season, lastLookSeason = brain.LastLook?.Season,
            sensorNames = Enumerable.Range(0, BrainExplanation.SensorNames.Count)
                .Select(i => BrainExplanation.SensorName(i, brain.CheckSpecies)).ToArray()
        });
        Add(files, "selected/learning.json", new
        {
            actor.Id, brain.Season, brain.Learned,
            turns = brain.Turns.Select(t => new { t.Season, t.Kind, t.Slot, t.Outcome }).ToArray()
        });
        for (int i = 0; i < brain.Turns.Count; i++)
            Add(files, FormattableString.Invariant($"selected/decisions-{i:D2}.json"), brain.Turns[i]);
    }
}

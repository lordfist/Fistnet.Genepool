#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Fistnet.Genepool.Control.Presentation;

/// <summary>What the Original 2D board shows of a GP16 world instead of food and species colours.</summary>
public enum SignalMode { Off, Activity, Channel1, Channel2, Channel3, Channel4, Influence }

/// <summary>One connection of the followed organism's last watched decision: from a place it read to the place where it decided.</summary>
/// <param name="Source">The place that was read, with what was delivered.</param>
/// <param name="X">Where the decision was made, as is Y. The organism can stand elsewhere now.</param>
/// <param name="Width">Delivered channels: 4 for a neighbour, 2 or 1 for the distant place, 0 when nobody was there.</param>
public sealed record SignalLink(ViewSource Source, int X, int Y, int Width, bool Distant);

/// <summary>One colour of a legend and the words after it.</summary>
public readonly record struct SignalLegendEntry(int Argb, string Text);

/// <summary>Engine-independent rules for showing signals over detached observation values.</summary>
public static class SignalPresentation
{
    public const int Channels = 4;
    public const int ZeroArgb = unchecked((int)0xff5c636c);
    public const int SilentArgb = unchecked((int)0xff303c48);
    /// <summary>An organism on a board without a comparison.</summary>
    public const int QuietOrganismArgb = unchecked((int)0xff46546a);
    private const int NegativeArgb = unchecked((int)0xff3ca0ff), PositiveArgb = unchecked((int)0xffff9628), ActiveArgb = unchecked((int)0xff8cffe1);

    // ---- Colours ----

    /// <summary>Blue below zero, orange above, grey for zero. These two also differ for red-green blind users.</summary>
    public static int SignedArgb(float value) => Blend(ZeroArgb, value < 0 ? NegativeArgb : PositiveArgb, Strength(value));

    /// <summary>One hue from dark to bright, for a value without a sign.</summary>
    public static int ActivityArgb(float value) => Blend(SilentArgb, ActiveArgb, Strength(value));

    public static int InfluenceArgb(ViewInfluence influence) => influence switch
    {
        ViewInfluence.Changed => unchecked((int)0xffffc83c),
        ViewInfluence.Same => unchecked((int)0xff56687e),
        ViewInfluence.NoAction => unchecked((int)0xff303c4c),
        _ => BoardPresentation.OrganismsBackgroundArgb
    };

    /// <summary>The side of a mark within its cell, so that the kinds differ without colour too.</summary>
    public static float InfluenceSide(ViewInfluence influence) => influence switch
    {
        ViewInfluence.Changed => 1, ViewInfluence.Same => .6f, ViewInfluence.NoAction => .4f, _ => 0
    };

    /// <summary>The colour of an organism's cell in Activity or a channel, for a number from <see cref="Value"/>.</summary>
    public static int CellArgb(SignalMode mode, float value) => mode switch
    {
        SignalMode.Activity => ActivityArgb(value),
        >= SignalMode.Channel1 and <= SignalMode.Channel4 => SignedArgb(value),
        SignalMode.Influence => InfluenceArgb((ViewInfluence)(byte)value),
        _ => QuietOrganismArgb
    };

    // Zero has its own colour; everything else starts a clear step away from it. The root spreads the many small values.
    private static float Strength(float value)
    {
        float size = Math.Abs(value);
        return size > 0 ? .3f + .7f * MathF.Sqrt(Math.Min(size, 1)) : 0;
    }

    private static int Blend(int from, int to, float share)
    {
        return unchecked((int)0xff000000) | Part(16) << 16 | Part(8) << 8 | Part(0);
        int Part(int shift)
        {
            int start = from >> shift & 255, end = to >> shift & 255;
            return (int)MathF.Round(start + (end - start) * share);
        }
    }

    // ---- Values ----

    /// <summary>
    /// The number a mode shows for a cell, by its place in ViewFrame.Cells: the largest channel without its sign, one signed channel,
    /// or the <see cref="ViewInfluence"/>, which belongs to the decision made there and not to who stands there now. 0 without data.
    /// </summary>
    public static float Value(ViewGp16Frame? signals, int cell, SignalMode mode)
    {
        if (signals == null || cell < 0) return 0;
        if (mode == SignalMode.Influence) return signals.Influence is { } influence && cell < influence.Count ? influence[cell] : 0;
        int first = cell * Channels;
        if (mode == SignalMode.Off || first + Channels > signals.Published.Count) return 0;
        if (mode != SignalMode.Activity) return signals.Published[first + (mode - SignalMode.Channel1)];
        float largest = 0;
        for (int channel = 0; channel < Channels; channel++) largest = Math.Max(largest, Math.Abs(signals.Published[first + channel]));
        return largest;
    }

    // ---- Words ----

    public static string Name(SignalMode mode) => mode switch
    {
        SignalMode.Off => "Signals: off",
        SignalMode.Activity => "Activity",
        SignalMode.Influence => "Influence of signals",
        _ => $"Channel {ChannelNumber(mode)} · signed"
    };

    public static string Explanation(SignalMode mode) => mode switch
    {
        SignalMode.Off => "The board shows food and species colours.",
        SignalMode.Activity => "The strongest of the four channels of each organism, without its sign, where the organism stands now.",
        SignalMode.Influence => "Would another action have won without the received signals? Marked where each decision was made, before anyone moved.",
        _ => $"Channel {ChannelNumber(mode)} of each organism, where it stands now. Blue is negative, orange is positive, grey is zero."
    };

    /// <summary>The line above the board: what is shown, and for which season. Null for Off or a world without signals.</summary>
    public static string? Status(SignalMode mode, ViewGp16Frame? signals)
    {
        if (signals == null || mode == SignalMode.Off) return null;
        if (mode == SignalMode.Activity) return $"Activity after season {signals.Season:N0} · strongest channel of each organism";
        if (mode != SignalMode.Influence) return $"Channel {ChannelNumber(mode)} after season {signals.Season:N0} · blue is negative, orange is positive";
        return signals.Influence == null ? "Influence appears with the next completed season. Press Step season." :
            $"Influence in season {signals.Season:N0} · marked where each decision was made";
    }

    /// <param name="compared">Influence only: the season shown was compared.</param>
    public static IReadOnlyList<SignalLegendEntry> Legend(SignalMode mode, bool compared = true) => mode switch
    {
        SignalMode.Off => Array.Empty<SignalLegendEntry>(),
        SignalMode.Activity => new SignalLegendEntry[] { new(ActivityArgb(0), "0"), new(ActivityArgb(.1f), "0.1"), new(ActivityArgb(.5f), "0.5"), new(ActivityArgb(1), "1") },
        SignalMode.Influence when !compared => new SignalLegendEntry[] { new(QuietOrganismArgb, "Organism, not compared yet") },
        SignalMode.Influence => new SignalLegendEntry[]
        {
            new(InfluenceArgb(ViewInfluence.Changed), "Another action without signals"), new(InfluenceArgb(ViewInfluence.Same), "Same action"),
            new(InfluenceArgb(ViewInfluence.NoAction), "No action possible")
        },
        _ => new SignalLegendEntry[] { new(SignedArgb(-1), "−1"), new(SignedArgb(-.1f), "−0.1"), new(SignedArgb(0), "0"), new(SignedArgb(.1f), "+0.1"), new(SignedArgb(1), "+1") }
    };

    private static int ChannelNumber(SignalMode mode) => mode is >= SignalMode.Channel1 and <= SignalMode.Channel4 ?
        mode - SignalMode.Channel1 + 1 : throw new ArgumentOutOfRangeException(nameof(mode));

    // ---- Links ----

    /// <summary>
    /// What the followed organism read in its last watched decision. Empty without one, or while another organism is selected.
    /// A place with another species has no link when only the same species is heard: nothing arrived from there.
    /// </summary>
    public static IReadOnlyList<SignalLink> Links(ViewFrame? frame, long? selectedId)
    {
        if (frame?.Selected is not { } selected || selected.Id != selectedId ||
            selected.Brain?.LastLook is not { Gp16: { } signals } turn) return Array.Empty<SignalLink>();
        var links = new List<SignalLink>(signals.Sources.Count);
        for (int index = 0; index < signals.Sources.Count; index++)
        {
            ViewSource source = signals.Sources[index];
            if (source.SpeciesBlocked) continue;
            bool occupied = source.Place == ViewPlace.Neighbour, distant = index == ViewGp16Turn.Distant;
            // Where the distant place lies is worth seeing even when nobody was there; empty neighbours would only be clutter.
            if (occupied || distant)
                links.Add(new SignalLink(source, turn.X, turn.Y, occupied ? BitOperations.PopCount((uint)source.Mask & 15) : 0, distant));
        }
        return links;
    }

    /// <summary>The end of a link in board units: the middle of its source, or for a source outside where the line reaches the edge, less the margin.</summary>
    /// <param name="margin">Below half a cell, so that the origin itself is always inside.</param>
    public static (float X, float Y) LinkEnd(SignalLink link, int width, int height, float margin)
    {
        float fromX = link.X + .5f, fromY = link.Y + .5f, toX = link.Source.X + .5f, toY = link.Source.Y + .5f;
        if (BoardPresentation.ContainsCell(link.Source.X, link.Source.Y, width, height)) return (toX, toY);
        float share = Math.Clamp(Math.Min(Reach(fromX, toX, width), Reach(fromY, toY, height)), 0, 1);
        return (fromX + (toX - fromX) * share, fromY + (toY - fromY) * share);
        float Reach(float from, float to, float size) =>
            to < margin ? (from - margin) / (from - to) : to > size - margin ? (size - margin - from) / (to - from) : 1;
    }
}

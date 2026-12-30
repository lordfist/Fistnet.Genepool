using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;
using static Fistnet.Genepool.GodotViewer.BrainScene;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The colours of a channel value: blue below zero, orange above. Green and red stay for what adds to a sum and what takes away.</summary>
public static class ChannelColor
{
    // For letters and thin marks the full colour of the board, so that small values stay readable.
    private static readonly Color Below = Argb(SignalPresentation.SignedArgb(-1)), Above = Argb(SignalPresentation.SignedArgb(1)), Zero = new("7388a0");
    public static Color Of(float value) => value > 0 ? Above : value < 0 ? Below : Zero;
    /// <summary>A filled tile in the same colour as the board gives this value, and letters that can be read on it.</summary>
    public static Color Tile(float value) => Argb(SignalPresentation.SignedArgb(value));
    public static Color OnTile(float value) => MathF.Abs(value) > .1f ? Main.Background : Main.Ink;
    private static Color Argb(int argb) => Color.Color8((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}

/// <summary>What the received signals changed in the shown decision, in words.</summary>
public sealed partial class BrainImpact : BrainCanvas
{
    protected override bool Applies(BrainScene scene) => scene.HasSignals && scene.Turn != null;

    protected override float Build(BrainScene scene, float width)
    {
        ViewBrainTurn turn = scene.Turn!; SignalEffect effect = Gp16Explanation.Compare(turn);
        float top = Heading(0, width, "WHAT THE SIGNALS CHANGED"), y = top + 3;
        y = Wrapped(12, y, width - 14, Gp16Explanation.ComparisonText(turn, scene.ActionText), 14, effect == SignalEffect.Changed ? Gold : effect == SignalEffect.Same ? Main.Ink : Main.Muted);
        y = Wrapped(12, y, width - 14, effect switch
        {
            SignalEffect.Changed => $"Season {turn.Season:N0}: the received signals changed the choice.",
            SignalEffect.Same => $"Season {turn.Season:N0}: the received signals did not change the choice.",
            _ => scene.Aging ? $"Season {turn.Season:N0} was its aging turn: it thought and sent, but could choose nothing." : $"Season {turn.Season:N0}: none of its eight actions was possible."
        }, 11, Main.Muted) + 3;
        var area = new Rect2(0, top, width, y - top); Color edge = effect == SignalEffect.Changed ? Gold : Line;
        Shape(() => { DrawRect(area, Cell); DrawRect(new Rect2(area.Position, new Vector2(4, area.Size.Y)), edge); });
        Tip(new Rect2(0, 0, width, y), effect == SignalEffect.NotApplicable ? "Without a chosen action there is nothing to compare."
            : "The same frozen decision was calculated again with everything received set to zero.\nIt shows what the signals changed in this one decision, not whether that was good.");
        return y + 2;
    }
}

/// <summary>Where the signals of the shown decision came from: eight neighbours and one distant place, and the eight numbers they became.</summary>
public sealed partial class BrainSources : BrainCanvas
{
    protected override bool Applies(BrainScene scene) => scene.HasSignals;

    protected override float Build(BrainScene scene, float width)
    {
        ViewBrainTurn? turn = scene.Turn;
        bool filtered = scene.Brain!.SameSpeciesOnly;
        float y = Heading(0, width, "SIGNALS IT RECEIVED", "All four channels of the eight neighbours, and one or two channels of one distant place" + (filtered ? ", only from the same species" : "") + ". Nothing here claims that they mean anything.");
        if (turn == null) return Now(scene, y, width);

        ViewGp16Turn part = scene.Signals!;
        y = Wrapped(0, y - 2, width, turn.Season > 1 ? $"Read in season {turn.Season:N0}, sent in season {turn.Season - 1:N0}" : "Read in season 1; nothing had been sent before", 11, Main.Ink) + 3;
        // The distant place is a fourth column beside the 3 × 3 cells.
        const float high = 66; float cell = Math.Min(100, width / 4), aside = cell * 3 + 6;
        for (int i = 0; i < ViewGp16Turn.Distant; i++) { int place = i < 4 ? i : i + 1; Place(part.Sources[i], new Rect2(place % 3 * cell, y + place / 3 * high, cell - 3, high - 3), false); }
        var middle = new Rect2(cell, y + high, cell - 3, high - 3);
        Shape(() => DrawRect(middle.Grow(-.5f), Main.Muted, false, 1)); Text(middle.Position.X, middle.Position.Y + 22, middle.Size.X, 16, "itself", 10, Main.Muted, HorizontalAlignment.Center);
        Tip(middle, $"The organism itself at {turn.X}, {turn.Y}. It does not receive its own signals; its inference neurons remember their own values.");
        ViewSource far = part.Sources[ViewGp16Turn.Distant]; int dx = far.X - turn.X, dy = far.Y - turn.Y, distance = Gp16Explanation.Distance(dx, dy);
        Wrapped(aside, y + high - 34, cell - 8, "Distant place", 10, Main.Ink); Place(far, new Rect2(aside, y + high, cell - 8, high - 3), true);
        float below = Wrapped(aside, y + high * 2 - 1, cell - 8, $"{Way(dx, dy)}, distance {distance}", 10, Main.Muted);
        Tip(new Rect2(aside, y + high * 2 - 1, cell - 8, below - y - high * 2 + 1), "Every organism listens to one place that keeps the same direction and distance from it. It is a place, not a certain organism.\nUp to distance 4 the channels C1 and C2 arrive from there, farther away only C1. Diagonal steps count as one.");
        y = Math.Max(y + high * 3, below) + 2;
        y = Wrapped(0, y, width, "Lines 1–4 are C1–C4. Orange: above zero, blue: below. × and struck out: shown there, but does not reach this far." + (filtered ? " Blocked: another species, so nothing arrives." : ""), 10, Main.Muted) + 6;

        // The eight numbers that all inference neurons got.
        float label = 48, column = Math.Min(76, (width - label) / 4);
        Text(0, y, label, 14, "received", 10, Main.Muted); for (int c = 0; c < 4; c++) Text(label + c * column, y, column - 4, 14, Gp16Explanation.ChannelNames[c], 10, Main.Muted, HorizontalAlignment.Right); y += 15;
        for (int row = 0; row < 2; row++)
        {
            Text(0, y, label, 18, row == 0 ? "nearby" : "distant", 11, Main.Ink);
            for (int c = 0; c < 4; c++)
            {
                float value = part.Received[row * 4 + c]; bool arrived = row == 1 ? far.Delivered(c) : part.Sources.Take(ViewGp16Turn.Distant).Any(source => source.Delivered(c)); string name = Gp16Explanation.ChannelNames[c];
                Number(label + c * column, y, column - 4, 18, Signed(value), arrived ? ChannelColor.Of(value) : Faint);
                Tip(new Rect2(label + c * column, y, column, 18), (row == 0 ? $"{name} of the neighbours, added up and divided by eight: {Exact(value)}" : $"{name} of the distant place: {Exact(value)}") + (arrived ? ""
                    : "\nZero because " + (row == 0 ? part.Sources.Take(ViewGp16Turn.Distant).Any(source => source.SpeciesBlocked) ? "every neighbour was of another species and blocked." : "no neighbour was there."
                        : far.SpeciesBlocked ? "the organism there was of another species and blocked." : far.Place == ViewPlace.Outside ? "the place is beyond the edge." : far.Place == ViewPlace.Empty ? "nobody was there." : name + " does not reach this far.")));
            }
            y += 19;
        }
        return y + 4;
    }

    /// <summary>Nobody there, no cell there, another species that is not heard, and a delivered zero are four different pictures: a dark cell, slanted lines, the word blocked, and a cell with numbers.</summary>
    private void Place(ViewSource source, Rect2 area, bool distant)
    {
        float x = area.Position.X, y = area.Position.Y, width = area.Size.X; string where = distant ? "Distant place" : "Cell";
        Shape(() =>
        {
            if (source.Place != ViewPlace.Outside) DrawRect(area, source.Place == ViewPlace.Empty ? Cell : new Color("22344a"));
            else { Hatch(area, 8, new Color(Line, .6f)); DrawRect(new Rect2(x + 6, y + 23, width - 12, 16), Main.Surface); }
            DrawRect(area.Grow(-.5f), distant ? Main.Muted : Line, false, 1);
        });
        if (source.Place is ViewPlace.Outside or ViewPlace.Empty)
        {
            Text(x, y + 23, width, 16, source.Place == ViewPlace.Outside ? "edge" : "empty", 10, Faint, HorizontalAlignment.Center);
            Tip(area, $"{where} {source.X}, {source.Y}: " + (source.Place == ViewPlace.Outside ? "beyond the edge of the board, so nothing arrives" : "empty, so nothing arrives")); return;
        }
        Number(x + 2, y + 1, width - 4, 13, $"#{source.OrganismId}", Main.Muted, HorizontalAlignment.Center, 9);
        if (source.SpeciesBlocked)
        {
            Text(x, y + 23, width, 16, "blocked", 10, Main.Ink, HorizontalAlignment.Center);
            Tip(area, $"{where} {source.X}, {source.Y}: organism #{source.OrganismId} is of another species, so nothing arrives. It was showing\n" + string.Join("\n", source.Values.Select((value, c) => $"C{c + 1}: {Exact(value)}, blocked"))); return;
        }
        for (int c = 0; c < 4; c++)
        {
            float value = source.Values[c], line = y + 14 + c * 12; bool delivered = source.Delivered(c); var bar = new Rect2(x + 17, line, width - 20, 11);
            Text(x + 2, line, 15, 11, delivered ? (c + 1).ToString() : c + 1 + "×", 9, delivered ? Main.Ink : Faint);
            // A tile and no bar: in this width a bar would run through the digits.
            Shape(() =>
            {
                if (!delivered) { DrawLine(new Vector2(bar.Position.X, line + 6), new Vector2(bar.End.X, line + 6), Faint, 1); return; }
                DrawRect(bar, Cell); if (value != 0) DrawRect(bar, new Color(ChannelColor.Of(value), .15f + .4f * MathF.Min(MathF.Abs(value), 1)));
            });
            Number(bar.Position.X, line, bar.Size.X - 1, 11, Signed(value), delivered ? Main.Ink : Faint, HorizontalAlignment.Right, 10);
        }
        Tip(area, $"{where} {source.X}, {source.Y}: organism #{source.OrganismId} was showing\n" + string.Join("\n", source.Values.Select((value, c) => $"C{c + 1}: {Exact(value)}{(source.Delivered(c) ? ", delivered" : ", does not reach this far")}")));
    }

    /// <summary>Before the first watched turn only the place itself is known.</summary>
    private float Now(BrainScene scene, float y, float width)
    {
        ViewGp16State now = scene.SignalsNow!; int x = scene.Organism!.X + now.OffsetX, line = scene.Organism.Y + now.OffsetY; bool inside = x >= 0 && line >= 0 && x < scene.Board.Width && line < scene.Board.Height;
        y = Wrapped(0, y, width, $"Its distant place lies {Way(now.OffsetX, now.OffsetY)}, at distance {Gp16Explanation.Distance(now.OffsetX, now.OffsetY)}: " +
            (inside ? $"cell {x}, {line}." : "beyond the edge of the board.") + (Gp16Explanation.DistantReach(now.OffsetX, now.OffsetY) == 2 ? " C1 and C2 reach it from there." : " Only C1 reaches it from there."), 12, Main.Ink);
        y = Wrapped(0, y + 2, width, scene.Organism.IsAlive ? $"It also receives all four channels of its eight neighbours. {(scene.Brain!.SameSpeciesOnly ? "Only the same species is heard. " : "")}What arrives appears with the next season." : "It is dead and receives nothing more.", 11, Main.Muted);
        return y + 4;
    }

    private static string Way(int dx, int dy) => string.Join(", ", new[] { dx == 0 ? "" : $"{Math.Abs(dx)} {(dx > 0 ? "right" : "left")}", dy == 0 ? "" : $"{Math.Abs(dy)} {(dy > 0 ? "down" : "up")}" }.Where(text => text.Length > 0));
}

/// <summary>The four channels: what it wanted to send, and what it really showed when the season was over.</summary>
public sealed partial class BrainSent : BrainCanvas
{
    protected override bool Applies(BrainScene scene) => scene.HasSignals;

    protected override float Build(BrainScene scene, float width)
    {
        string same = scene.Brain!.SameSpeciesOnly ? " of the same species" : "";
        ViewBrainTurn? turn = scene.Turn; ViewGp16Turn? part = scene.Signals; bool alive = scene.Organism!.IsAlive; const float label = 26, line = 20; float half = (Math.Min(width, 420) - label) / 2;
        float y = Heading(0, width, turn == null ? "SIGNALS IT SHOWS NOW" : "SIGNALS IT SENT", $"Four numbers between −1 and +1 that others{same} can read one season later. Nothing here claims that they mean anything.");
        Text(label, y, half, 14, turn == null ? "shown now" : "wanted to send", 10, Main.Muted); if (turn != null) Text(label + half, y, half, 14, "shown afterwards", 10, Main.Muted); y += 15;
        for (int c = 0; c < 4; c++)
        {
            string name = Gp16Explanation.ChannelNames[c]; Text(0, y, label, line, name, 12, Main.Ink); var row = new Rect2(0, y, width, line);
            if (part == null) { float value = scene.SignalsNow!.Published[c]; Value(label, y, half, value); Tip(row, $"{name} now, after season {scene.Brain!.Season:N0}: {Exact(value)}"); }
            else
            {
                ChannelSum sum = scene.Channels[c]; Value(label, y, half, sum.Sent);
                if (part.Published is { } shown) Value(label + half, y, half, shown[c]); else Text(label + half, y, half, line, "–", 12, Faint);
                Tip(row, $"{name}, new inference value × inherited weight:\n" + string.Join("\n", sum.Parts.Select(term => $"{term.Name}: {Exact(term.Value)} × {Exact(term.Weight)} = {Exact(term.Product)}")) +
                    $"\nSum z: {Exact(sum.Sum)}, worked out again from the recorded values\nWanted to send, z / (1 + |z|): {Exact(sum.Sent)}\n" + (part.Published is { } read ? $"Shown when the season was over: {Exact(read[c])}" : "It died, so nobody could read it."));
            }
            y += line;
        }
        y = Wrapped(0, y + 2, width, turn == null ? alive ? $"Others{same} can read this in their next decision." : "It is dead: nobody can read anything from it."
            : part!.Published != null ? $"Sent in season {turn.Season:N0}, readable by others{same} in season {turn.Season + 1:N0}." : $"It died in season {turn.Season:N0}: nobody could read what it wanted to send.", 11, turn != null && part!.Published == null ? Gold : Main.Muted);
        return y + 4;
    }

    private void Value(float x, float y, float width, float value)
    {
        var bar = new Rect2(x, y + 5, width - 56, 10); float zero = bar.GetCenter().X, end = zero + Math.Clamp(value, -1, 1) * bar.Size.X / 2;
        Shape(() => { DrawRect(bar, Cell); DrawRect(new Rect2(Math.Min(zero, end), bar.Position.Y, MathF.Abs(end - zero), 10), ChannelColor.Of(value)); DrawLine(new Vector2(zero, bar.Position.Y - 2), new Vector2(zero, bar.End.Y + 2), Main.Muted, 1); });
        Number(x + width - 54, y, 46, 20, Signed(value), ChannelColor.Of(value));
    }
}

using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;
using static Fistnet.Genepool.GodotViewer.BrainScene;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The nine cells as the brain saw them, and the lights it sent itself.</summary>
public sealed partial class BrainLights : BrainCanvas
{
    protected override float Build(BrainScene scene, float width)
    {
        ViewBrainTurn? turn = scene.Turn; ViewBrain brain = scene.Brain!; const float cell = 42, grid = cell * 3; string same = brain.SameSpeciesOnly ? " of the same species" : "";
        float y = Heading(0, width, "LIGHTS A AND B", $"Every organism can show two lights. Neighbours{same} see them one season later. Nothing here claims that they mean anything.");
        float textX = turn == null ? 0 : grid + 14, room = width - textX, textY = y;
        if (turn != null)
        {
            ViewBrainGene aim = turn.Genes[scene.Focus];
            for (int i = 0; i < 9; i++)
            {
                ViewLight seen = turn.Around[i]; var area = new Rect2(i % 3 * cell, y + i / 3 * cell, cell - 2, cell - 2); bool a = (seen.Lights & 1) != 0, b = (seen.Lights & 2) != 0, target = aim.InBounds && (aim.TargetX, aim.TargetY) == (seen.X, seen.Y);
                Shape(() =>
                {
                    if (seen.Place == ViewPlace.Outside) { for (float d = 6; d < cell * 2 - 6; d += 8) DrawLine(area.Position + new Vector2(Math.Max(0, d - area.Size.Y), Math.Min(d, area.Size.Y)), area.Position + new Vector2(Math.Min(d, area.Size.X), Math.Max(0, d - area.Size.X)), new Color(Line, .6f)); }
                    else DrawRect(area, seen.Place == ViewPlace.Empty ? Cell : new Color("22344a"));
                    DrawRect(area.Grow(-.5f), target ? Focused : seen.Place == ViewPlace.Self ? Main.Muted : Line, false, target ? 2 : 1);
                });
                if (seen.Place == ViewPlace.Outside) { Shape(() => DrawRect(new Rect2(area.Position + new Vector2(5, 13), new Vector2(area.Size.X - 10, 14)), Main.Surface)); Text(area.Position.X, area.Position.Y + 12, area.Size.X, 16, "edge", 10, Faint, HorizontalAlignment.Center); }
                else if (seen.Place == ViewPlace.Empty) Text(area.Position.X, area.Position.Y + 12, area.Size.X, 16, "empty", 10, Faint, HorizontalAlignment.Center);
                else
                {
                    Text(area.Position.X, area.Position.Y + 2, area.Size.X, 13, seen.Place == ViewPlace.Self ? "itself" : $"#{seen.OrganismId}", 9, Main.Muted, HorizontalAlignment.Center);
                    if (seen.SpeciesBlocked) Text(area.Position.X, area.Position.Y + 18, area.Size.X, 16, "blocked", 9, Main.Muted, HorizontalAlignment.Center);
                    else { Badge(area.Position + new Vector2(11, 26), 8, false, a); Badge(area.Position + new Vector2(29, 26), 8, true, b); }
                }
                Tip(area, seen.Place switch { ViewPlace.Outside => "Outside the board", ViewPlace.Empty => $"Cell {seen.X}, {seen.Y}: empty", ViewPlace.Self => $"The organism itself at {seen.X}, {seen.Y}. It was showing: {Names(seen.Lights)}. It does not count its own lights.",
                    _ when seen.SpeciesBlocked => $"Organism #{seen.OrganismId} at {seen.X}, {seen.Y} is of another species: its lights were blocked",
                    _ => $"Organism #{seen.OrganismId} at {seen.X}, {seen.Y} was showing: {Names(seen.Lights)}" } + (target ? $"\n{scene.SlotName(scene.Focus)} aims at this cell." : ""));
            }
            string aimed = aim.InBounds ? $"blue frame: target of {scene.SlotWord(scene.Focus)}" : $"{scene.SlotWord(scene.Focus)} aims off the board";
            textY = Wrapped(textX, textY - 2, room, $"Seen in season {turn.Season:N0}", 12, Main.Ink);
            textY = Wrapped(textX, textY, room, turn.Season > 1 ? $"switched on in season {turn.Season - 1:N0}; {aimed}" : $"no lights were sent before; {aimed}", 10, Main.Muted) + 6;
            textY = Wrapped(textX, textY, room, $"Sent in season {turn.Season:N0}", 12, Main.Ink) + 2; Badge(new Vector2(textX + 9, textY + 9), 9, false, (turn.Lights & 1) != 0); Badge(new Vector2(textX + 31, textY + 9), 9, true, (turn.Lights & 2) != 0);
            if (room - 46 >= TextWidth(Names(turn.Lights), 12)) Text(textX + 46, textY, room - 46, 18, Names(turn.Lights), 12, Main.Ink); textY += 21;
            if (scene.LightSums is { } sums)
                Tip(new Rect2(textX, textY - 42, room, 42), $"Each light is on when the parts of all eight neurons add up to more than zero.\nWorked out again from the recorded values, with unrounded numbers:\nlight A {Exact(sums.A)}\nlight B {Exact(sums.B)}");
            textY = Wrapped(textX, textY, room, scene.Aging ? "aging turn: no light" : turn.Kind == ViewTurnKind.NoEligibleGene ? "nothing was possible: no light" : turn.Survived ? $"neighbours{same} could see it in season {turn.Season + 1:N0}" : "it died: nobody could see it", 10, Main.Muted);
            y = Math.Max(y + grid, textY) + 4;
        }
        float before = y;
        y = Wrapped(0, y, width, !scene.Organism!.IsAlive ? "Now: it is dead and shows no light." : $"Showing now, after season {brain.Season:N0}: {Names(brain.Lights)}. " + (turn == null ? "What its neighbours show appears with the next season." : ""), 11, Main.Muted);
        Tip(new Rect2(0, before, width, y - before), scene.Organism.IsAlive ? $"Neighbours{same} see these lights in their next decision." : "The dead show no light.");
        if (turn != null) y = Wrapped(0, y, width, "Filled letter: on. Ring: off." + (brain.SameSpeciesOnly ? " Blocked: another species, so its lights do not arrive." : ""), 10, Main.Muted);
        return y + 4;
    }

    public static string Names(int lights) => (lights & 3) switch { 0 => "A off, B off", 1 => "A on, B off", 2 => "A off, B on", _ => "A on, B on" };
}

/// <summary>The followed seasons since the selection: what was chosen, sent and seen; in a GP16 world also what the signals changed and the four channels.</summary>
public sealed partial class BrainHistory : BrainCanvas
{
    protected override float Build(BrainScene scene, float width)
    {
        const int columns = 16; const float label = 48, line = 18; IReadOnlyList<ViewBrainTurn> turns = scene.Brain!.Turns; float column = Math.Min(30, (width - label) / columns);
        float y = Heading(0, width, "LAST SEASONS SINCE YOU SELECTED IT", "At most sixteen completed seasons, also those that were too fast to be displayed.");
        string same = scene.Brain!.SameSpeciesOnly ? " of the same species" : ""; bool gp16 = scene.IsGp16; string[] names = gp16 ? new[] { "Action", "Effect", "C1", "C2", "C3", "C4", "Sent A", "Sent B", "Saw A", "Saw B" } : new[] { "Slot", "Sent A", "Sent B", "Saw A", "Saw B" };
        int lit = gp16 ? 6 : 1;
        for (int row = 0; row < names.Length; row++) Text(0, y + row * line, label - 4, line, names[row], 11, Main.Muted);
        for (int i = 0; i < columns; i++)
        {
            int index = i - (columns - turns.Count); float x = label + i * column; var area = new Rect2(x, y, column, line * names.Length);
            if (index < 0)
            {
                for (int row = 0; row < names.Length; row++) Text(x, y + row * line, column, line, "·", 11, Faint, HorizontalAlignment.Center);
                Tip(area, "Not watched: this was before you selected the organism, or it did not exist yet."); continue;
            }
            ViewBrainTurn turn = turns[index]; bool shown = ReferenceEquals(turn, scene.Turn);
            Shape(() =>
            {
                DrawRect(area.Grow(-.5f), shown ? new Color("1d2f49") : Cell);
                if (!turn.Looked && turn.Kind != ViewTurnKind.Unknown) for (float d = 4; d < area.Size.Y + area.Size.X; d += 6) DrawLine(area.Position + new Vector2(Math.Max(0, d - area.Size.Y), Math.Min(d, area.Size.Y)), area.Position + new Vector2(Math.Min(d, area.Size.X), Math.Max(0, d - area.Size.X)), new Color(Line, .7f));
            });
            if (!turn.Looked)
            {
                Text(x, y, column, line, turn.Kind switch { ViewTurnKind.Aging => "~", ViewTurnKind.AgeLimit => "†", _ => "?" }, 12, turn.Kind == ViewTurnKind.Unknown ? Main.Muted : Main.Ink, HorizontalAlignment.Center);
                Tip(area, $"Season {turn.Season:N0}: " + turn.Kind switch
                {
                    ViewTurnKind.Aging when gp16 => "aging turn. What it thought and sent was not recorded.",
                    ViewTurnKind.Aging => "aging turn. It did not look, chose nothing and sent no light. This is known, not missing.",
                    ViewTurnKind.AgeLimit => "it had reached the highest age and died before it looked.",
                    _ => "not recorded. Nobody saw what it did or whether it sent light."
                });
                continue;
            }
            int sawA = turn.Around.Count(cell => cell.Place == ViewPlace.Neighbour && (cell.Lights & 1) != 0), sawB = turn.Around.Count(cell => cell.Place == ViewPlace.Neighbour && (cell.Lights & 2) != 0);
            bool aging = turn.Kind == ViewTurnKind.Aging; if (turn.Gp16 is { } part) Signals(turn, part, x, column);
            Text(x, y, column, line, aging ? "~" : turn.Slot < 0 ? "×" : (turn.Slot + 1).ToString(), 11, turn.Slot < 0 ? Main.Muted : Gold, HorizontalAlignment.Center);
            for (int light = 0; light < 2; light++) Badge(new Vector2(x + column / 2, y + line * (lit + .5f + light)), Math.Min(6.5f, column / 2 - .5f), light == 1, (turn.Lights >> light & 1) != 0, !turn.Survived);
            Text(x, y + (lit + 2) * line, column, line, sawA.ToString(), 11, sawA > 0 ? LightA : Faint, HorizontalAlignment.Center); Text(x, y + (lit + 3) * line, column, line, sawB.ToString(), 11, sawB > 0 ? LightB : Faint, HorizontalAlignment.Center);
            Tip(area, $"Season {turn.Season:N0}: " + (aging ? "aging turn. It looked, thought and sent its channels, but could choose nothing" : turn.Slot < 0 ? "nothing was possible" : $"{scene.SlotWord(turn.Slot)}, {turn.Genes[turn.Slot].Name} {Main.Target(turn.Genes[turn.Slot].Target)}{(turn.Outcome == null ? "" : turn.Outcome.WentThrough ? ", went through" : turn.Outcome.Status == "committed" ? ", carried out but brought nothing" : ", did not go through")}") +
                (turn.Gp16 is { } sent ? "\n" + Gp16Explanation.ComparisonText(turn, slot => $"A{slot + 1}, {turn.Genes[slot].Name} {Main.Target(turn.Genes[slot].Target)}") + $"\nSent: {string.Join(", ", sent.Sent.Select((value, c) => $"C{c + 1} {Exact(value)}"))}" : "") +
                $"\n{(gp16 ? "Lights" : "Sent")}: {Names(turn.Lights)}{(turn.Survived ? "" : ", but it died, so nobody could see it")}\nNeighbours{same} showing light A: {sawA}, light B: {sawB}");
        }
        y += line * names.Length + 2;
        if (turns.Count > 0)
        {
            string first = turns[0].Season.ToString("N0"), last = turns[^1].Season.ToString("N0"); float x = label + (columns - turns.Count) * column, wideLast = TextWidth(last, 10) + 2, end = label + columns * column, wideFirst = TextWidth(first, 10) + 2;
            Text(end - wideLast, y, wideLast, 14, last, 10, Main.Muted, HorizontalAlignment.Right); if (turns.Count > 1 && x + wideFirst + 4 < end - wideLast) Text(x, y, wideFirst, 14, first, 10, Main.Muted);
            Text(0, y, label - 4, 14, "Season", 10, Main.Muted);
        }
        y = Wrapped(0, y + 16, width, (gp16 ? "~ aging: thought and sent, chose nothing" : "~ aging: did not look, sent nothing") +
            $"   × nothing possible   † died of age   ? not recorded   · not watched. \"Saw\" counts neighbours{same}.", 10, Main.Muted);
        if (gp16) y = Wrapped(0, y, width, "Effect: ≠ the received signals changed the choice, = they did not, – no action to compare. C1–C4: what it sent, + orange above zero, − blue below, 0 exactly zero; faded when it died and nobody could read it.", 10, Main.Muted);
        return y + 4;

        void Signals(ViewBrainTurn turn, ViewGp16Turn part, float x, float column)
        {
            SignalEffect effect = Gp16Explanation.Compare(turn); var mark = new Rect2(x + 1, y + line + 1, column - 2, line - 2);
            if (effect == SignalEffect.Changed) Shape(() => DrawRect(mark, Gold));
            Text(x, y + line, column, line, effect switch { SignalEffect.Changed => "≠", SignalEffect.Same => "=", _ => "–" }, 12, effect == SignalEffect.Changed ? Main.Background : Faint, HorizontalAlignment.Center);
            for (int c = 0; c < part.Sent.Count; c++)
            {
                float value = part.Sent[c]; var tile = new Rect2(x + 1, y + line * (2 + c) + 1, column - 2, line - 2);
                Shape(() => { if (part.Published != null) DrawRect(tile, ChannelColor.Tile(value)); else DrawRect(tile.Grow(-.5f), new Color(ChannelColor.Of(value), .6f), false, 1); });
                Text(x, tile.Position.Y - 1, column, line, value > 0 ? "+" : value < 0 ? "−" : "0", 11, part.Published == null ? Main.Muted : ChannelColor.OnTile(value), HorizontalAlignment.Center);
            }
        }
        static string Names(int lights) => BrainLights.Names(lights);
    }
}

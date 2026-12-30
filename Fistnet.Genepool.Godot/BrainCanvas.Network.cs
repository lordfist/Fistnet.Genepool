using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna.Elements.Brain;
using Godot;
using static Fistnet.Genepool.GodotViewer.BrainScene;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The eight neurons, one per DNA slot: activation, possible or not, chosen, next in line; and what the focused one remembers from the others.</summary>
public sealed partial class BrainSlots : BrainCanvas
{
    /// <summary>Only the strongest connections, or 0 for all.</summary>
    public int Strongest { get; init; }

    protected override float Build(BrainScene scene, float width)
    {
        const float row = 32, nodeX = 40;
        // In a narrow place the bar stands under its number instead of beside it.
        bool tight = width < 290; float textX = tight ? 56 : 58, barWidth = tight ? 42 : 46, barX = width - (tight ? 44 : 100), nameWidth = barX - textX - (tight ? 1 : 4);
        ViewBrainTurn? turn = scene.Turn; bool now = turn == null, decided = turn?.Kind == ViewTurnKind.Decision;
        bool gp16 = scene.IsGp16, aging = scene.Aging; string title = gp16 ? "ACTIONS A1–A8" : "EIGHT NEURONS";
        float y = Heading(0, width, now ? title + " · NUMBERS OF NOW" : $"{title} · SEASON {turn!.Season:N0}",
            (gp16 ? "One action neuron for each DNA slot, A1 to A8." : "One neuron for each DNA slot.") + " The highest activation among the possible actions acts.");
        Text(textX, y, 120, 14, gp16 ? "action and target" : "slot · action and target", 10, Main.Muted);
        Text(width - 100, y, 100, 14, now ? "activation now" : decided ? "activation" : "kept activation", 10, Main.Muted, HorizontalAlignment.Right); y += 16;
        float top = y; Vector2 Node(int slot) => new(nodeX, top + row * slot + row / 2);

        for (int i = 0; i < 8; i++)
        {
            int slot = i; float rowY = top + row * i; var area = new Rect2(0, rowY, width, row); Vector2 node = Node(i);
            float activation = now ? scene.Brain!.Activations[i] : turn!.After[i]; bool possible = now || turn!.Genes[i].Eligible, chosen = turn?.Slot == i, focused = scene.Focus == i;
            Shape(() =>
            {
                if (focused) { DrawRect(new Rect2(24, area.Position.Y + 1, width - 24, row - 2), new Color("1d2f49")); DrawRect(new Rect2(24.5f, area.Position.Y + 1.5f, width - 25, row - 3), Focused, false, 1); }
                Color sign = SignColor(activation);
                Round(node, 11, 0, Cell); Round(node, 11, 0, new Color(sign, Dim(sign, !possible).A * (.08f + .92f * MathF.Abs(activation))));
                Round(node, chosen ? 14 : 12, chosen ? 2.5f : 1, chosen ? Gold : possible ? Main.Muted : Line);
                float middle = barX + barWidth / 2, y0 = tight ? rowY + 21 : node.Y - 4, high = tight ? 6 : 8;
                DrawRect(new Rect2(barX, y0, barWidth, high), Cell); DrawLine(new Vector2(middle, y0 - 2), new Vector2(middle, y0 + high + 2), Main.Muted, 1);
                DrawRect(new Rect2(Math.Min(middle, middle + activation * barWidth / 2), y0, MathF.Abs(activation) * barWidth / 2, high), Dim(sign, !possible));
            });
            Text(node.X - 11, node.Y - 11, 22, 22, gp16 ? scene.SlotName(i) : (i + 1).ToString(), gp16 ? 11 : 12, MathF.Abs(activation) > .55f && possible ? Main.Background : DimText(Main.Ink, !possible), HorizontalAlignment.Center);
            string mark = now ? "" : aging ? "aging turn: no choice" : chosen ? "★ chosen" : !possible ? scene.Ranking.Count > 0 && scene.Ranking[0] == i ? "highest, but not possible" : "not possible" : scene.NextInLine == i ? "next in line" : "possible";
            Text(textX, rowY + (now ? 7 : 2), nameWidth, 16, scene.GeneText(i), 12, chosen ? Gold : DimText(Main.Ink, !possible));
            if (mark.Length > 0) Text(textX, rowY + 17, nameWidth, 13, mark, 10, chosen ? Gold : DimText(Main.Muted, !possible));
            Number(width - 44, rowY + (tight ? 2 : 0), 42, tight ? 16 : row, Signed(activation), DimText(SignColor(activation), !possible));
            Tip(area, $"{scene.SlotName(i)}: {scene.GeneText(i)}\nActivation {(now ? $"now, after season {scene.Brain!.Season:N0}" : decided ? $"made in season {turn!.Season:N0}" : aging ? "kept, because nothing can be chosen in an aging turn" : "kept, because nothing was possible")}: {Exact(activation)}" +
                (now || aging ? "" : possible ? "\nThis action was possible." : decided ? "\nThis action was not possible, so it could not be chosen. Its neuron still counts for the lights and is remembered." : "\nNothing was possible in this season, so it kept its earlier activation.") +
                (chosen ? "\nHighest activation among the possible actions: it was chosen." : scene.NextInLine == i ? "\nSecond among the possible actions of this decision. This says nothing about the next season." : "") +
                (scene.Change(i) switch { GeneChange.Replaced => $"\nSince then this slot has a new gene with new weights: {scene.GeneNow(i)}", GeneChange.Turned => $"\nSince then this gene has turned to {Main.Target(scene.Organism!.Genes[i].Target)}. It keeps its weights, but forgot its activation and learned bias.", _ => "" }) + "\nClick to look at its inputs.");
            ClickSlot(area, slot);
        }

        // What the focused neuron added from the eight activations of the decision before.
        if (decided && scene.Neuron is { } neuron)
        {
            float largest = neuron.Memory.Max(term => MathF.Abs(term.Product)); Vector2 end = Node(scene.Focus) - new Vector2(14, 0);
            foreach (int from in Enumerable.Range(0, 8).Where(j => neuron.Memory[j].Product != 0).OrderByDescending(j => MathF.Abs(neuron.Memory[j].Product)).Take(Strongest > 0 ? Strongest : 8))
            {
                float value = neuron.Memory[from].Product, bulge = 8 + 2.2f * Math.Abs(from - scene.Focus); Vector2 start = Node(from) - new Vector2(13, 0);
                if (from == scene.Focus) start += new Vector2(2, -9);
                var points = new Vector2[17]; for (int i = 0; i < 17; i++) points[i] = start.BezierInterpolate(start - new Vector2(bulge * 1.3f, 0), end - new Vector2(bulge * 1.3f, 0), end, i / 16f);
                Color color = new(SignColor(value), .85f); float thickness = 1 + 3 * MathF.Abs(value) / largest;
                Shape(() => DrawPolyline(points, color, thickness, true));
            }
            Shape(() => DrawColoredPolygon(new[] { end + new Vector2(2, 0), end + new Vector2(-5, -4), end + new Vector2(-5, 4) }, Focused));
            y = Wrapped(0, top + row * 8 + 4, width, $"Curves on the left: what {scene.SlotWord(scene.Focus)} added from {(Strongest > 0 ? "the strongest" : "its")} remembered activations. Green adds (+), red takes away (−).", 10, Main.Muted);
        }
        else y = top + row * 8 + 4;
        return y;
    }
}

/// <summary>The focused neuron: what came in, what each input contributed, and what came out.</summary>
public sealed partial class BrainInputs : BrainCanvas
{
    /// <summary>Only the strongest inputs, or 0 for all: twenty-four, and in a GP16 world also the eight inference values.</summary>
    public int Strongest { get; init; }
    /// <summary>From this width on the neuron stands in the middle, with sensors on one side and memory on the other.</summary>
    public const float WideFrom = 600;

    private sealed record Row(string Name, float? Value, float? Weight, float? Product, string Tip, int Slot = -1, int Inference = -1);

    protected override float Build(BrainScene scene, float width)
    {
        ViewBrainTurn? turn = scene.Turn; BrainNeuron? neuron = scene.Neuron; ViewBrain brain = scene.Brain!; int focus = scene.Focus;
        bool decided = turn?.Kind == ViewTurnKind.Decision, wide = width >= WideFrom && Strongest == 0;
        bool gp16 = scene.IsGp16; string idle = scene.Aging ? "Nothing can be chosen in an aging turn" : "Nothing was possible", idleHere = scene.Aging ? idle : idle + " in this season", slots = gp16 ? "actions" : "slots", thisSlot = gp16 ? scene.SlotName(focus) : "this slot";
        float y = Heading(0, width, $"{(gp16 ? scene.SlotName(focus) : $"SLOT {focus + 1}")} · {scene.GeneText(focus)}", scene.Pinned ? $"You chose {thisSlot}. Click it again to follow the chosen action." : $"Follows the chosen action. Click {(gp16 ? "an action" : "a slot")} to look at another one.");
        string hint = (scene.Pinned ? $"{(gp16 ? scene.SlotName(focus) : "Slot")} picked by you; click it again to follow the choice. " : $"Follows the choice; click {(gp16 ? "an action" : "a slot")} to change. ") +
            (decided ? "Contribution = value × inherited weight." : turn != null ? gp16 ? "The action neurons added nothing up in this season." : "Nothing was added up in this season." : "Inherited weights of now; values come with the next season.");
        float beside = TextWidth(Items[0].Text, Items[0].Size) + 14;
        if (beside + TextWidth(hint, 10) <= width) Text(beside, 1, width - beside, 20, hint, 10, Main.Muted); else y = Wrapped(0, y - 2, width, hint, 10, Main.Muted) + 2;

        // Sixteen sensors, eight old activations and the new inference values of a GP16 brain, then the two biases, which count as they are.
        Row Term(int k)
        {
            if (k >= 24) return Inferred(k - 24);
            string name = k < 16 ? BrainExplanation.SensorName(k, brain.CheckSpecies) : $"{scene.SlotName(k - 16)} before", meaning = k < 16 ? $"{name}: {BrainExplanation.SensorScale(k, brain.CheckSpecies)}{Species(k)}" : $"Remembered activation of {scene.SlotWord(k - 16)} from the decision before; 0 if its gene was replaced or turned since";
            if (neuron == null) { float weight = brain.Weights[focus * 28 + k]; return new Row(name, null, weight, null, $"{meaning}\nInherited weight now: {Exact(weight)}\nNo value was watched yet.", k < 16 ? -1 : k - 16); }
            BrainTerm term = k < 16 ? neuron.Sensors[k] : neuron.Memory[k - 16];
            return new Row(name, term.Value, term.Weight, decided ? term.Product : null, $"{meaning}\nValue in season {turn!.Season:N0}: {Exact(term.Value)}\nInherited weight: {Exact(term.Weight)}\n" +
                (decided ? $"Contribution, value × weight: {Exact(term.Product)}" : $"{idle}, so the brain did not add this up."), k < 16 ? -1 : k - 16);
        }
        // What the two species options change about a sensor. Nothing without them.
        string Species(int k)
        {
            if (k == CheckSpeciesGene.Sensor && brain.CheckSpecies) return $"\nThe check of {scene.SlotWord(focus)} looks {Main.Target(scene.Gene(focus).Target)}. Another species, an empty cell, the edge and the organism itself give 0.";
            if (k is < 12 or > 15 || !brain.SameSpeciesOnly) return "";
            bool blocked = k < 14 && turn?.Genes[focus].TargetId is { } id && turn.Around.Any(cell => cell.SpeciesBlocked && cell.OrganismId == id);
            return blocked ? "\nThe organism there is of another species: its lights were blocked." : "\nOnly lights of the same species count.";
        }
        Row Inferred(int i)
        {
            string name = Gp16Explanation.NeuronNames[i], meaning = $"{name}: new value of inference neuron {name}";
            if (neuron == null) { float weight = scene.SignalsNow!.Weights[i * Gp16Explanation.Row + Gp16Explanation.Actions + focus]; return new Row(name, null, weight, null, $"{meaning}\nInherited weight now: {Exact(weight)}\nNo value was watched yet.", -1, i); }
            BrainTerm term = neuron.Inference[i];
            return new Row(name, term.Value, term.Weight, decided ? term.Product : null, $"{meaning}\nValue made in season {turn!.Season:N0}: {Exact(term.Value)}\nInherited weight: {Exact(term.Weight)}\n" +
                (decided ? $"Contribution, value × weight: {Exact(term.Product)}" : $"{idle}, so this action neuron did not add it up."), -1, i);
        }
        Row[] terms = Enumerable.Range(0, scene.HasSignals ? 24 + Gp16Explanation.Rows : 24).Select(Term).ToArray();
        float inherited = neuron?.Bias ?? brain.Weights[focus * 28 + 26], learned = neuron?.Learned ?? brain.Learned[focus], rate = neuron?.Rate ?? brain.Weights[focus * 28 + 27];
        var biases = new[]
        {
            new Row("Inherited bias", null, null, inherited, $"Inherited bias, added in every decision: {Exact(inherited)}"),
            new Row("Learned bias", null, null, learned, $"Bias learned in this life, {(turn == null ? "now" : $"as used in season {turn.Season:N0}")}: {Exact(learned)}\nLearning rate: {Exact(rate)}")
        };
        // What goes out: the new activation times the weight for each light. The light itself follows from all eight slots.
        Row Out(int light)
        {
            string name = light == 0 ? "A" : "B"; float weight = neuron == null ? brain.Weights[focus * 28 + 24 + light] : light == 0 ? neuron.WeightA : neuron.WeightB;
            if (!decided) return new Row("→ light " + name, null, weight, null, $"Inherited weight from {thisSlot} to light {name}{(turn == null ? " now" : "")}: {Exact(weight)}" + (turn == null ? "" : $"\n{idleHere}, so nothing went out."));
            float activation = neuron!.Activation!.Value, part = (light == 0 ? neuron.LightA : neuron.LightB)!.Value, sum = light == 0 ? scene.LightSums!.Value.A : scene.LightSums!.Value.B;
            return new Row("→ light " + name, activation, weight, part, $"Light {name}: activation × inherited weight = contribution of {thisSlot}\n{Exact(activation)} × {Exact(weight)} = {Exact(part)}\nAll eight {slots} together: {Exact(sum)}. " +
                $"Above zero the light goes on; it went {OnOff(light)}.\nContribution and sum are worked out again from the recorded values, with unrounded numbers.");
        }
        string OnOff(int light) => (turn!.Lights >> light & 1) != 0 ? "on" : "off";
        Row[] lights = { Out(0), Out(1) };
        float largest = decided ? terms.Concat(biases).Max(term => MathF.Abs(term.Product!.Value)) : 0;
        var strong = terms.Where(term => term.Product is { } p && p != 0).OrderByDescending(term => MathF.Abs(term.Product!.Value)).Take(5).ToHashSet();

        if (wide)
        {
            const float line = 17; float side = (width - 110) / 2, right = width - side; Columns(0, y, side, false); Columns(right, y, side, true); y += 16; int deep = terms.Length - 24; float under = deep > 0 ? y + line * 16 + 16 : y, low = deep > 0 ? under + line * deep : y + line * 16; var middle = new Vector2(width / 2, (y + low) / 2);
            for (int k = 0; k < 16; k++) Table(terms[k], 0, y + line * k, side, line, false, middle);
            if (deep > 0) Text(0, under - 15, side - 152, 14, "inference, new values", 10, Main.Muted);
            for (int k = 0; k < deep; k++) Table(terms[24 + k], 0, under + line * k, side, line, false, middle);
            for (int k = 0; k < 8; k++) Table(terms[16 + k], right, y + line * k, side, line, true, middle);
            for (int k = 0; k < 2; k++) Table(biases[k], right, y + line * (8 + k), side, line, true, middle);
            float at = Outputs(right, y + line * 10 + 2, side, line, true, middle);
            NodeAt(middle, 24, 15); return Math.Max(Results(right, at, side), low + 4);
        }
        if (Strongest == 0)
        {
            const float line = 18; float side = Math.Min(width - 56, 300); Columns(0, y, side, false); y += 16; var middle = new Vector2(width - 15, y + line * terms.Length / 2);
            foreach (Row term in terms) { if (term.Inference == 0) { Text(0, y + 1, side - 152, 14, "inference, new values", 10, Main.Muted); y += 16; } Table(term, 0, y, side, line, false, middle); y += line; }
            y += 4; foreach (Row term in biases) { Table(term, 0, y, side, line, false, middle); y += line; }
            y = Outputs(0, y + 4, side, line, false, middle); NodeAt(middle, 12, 12);
        }
        else
        {
            const float line = 30; float side = width - 82;
            Row[] shown = (decided ? strong.OrderByDescending(term => MathF.Abs(term.Product!.Value)) : turn == null ? terms.OrderByDescending(term => MathF.Abs(term.Weight!.Value)) : terms.Take(5)).Take(Strongest).ToArray();
            Text(0, y, side - 70, 14, decided ? "largest contributions" : turn == null ? "largest inherited weights" : "what it saw", 10, Main.Muted); if (decided) Text(side - 70, y, 70, 14, "contribution", 10, Main.Muted, HorizontalAlignment.Right); y += 16;
            float bottom = y + shown.Length * line + 44; var middle = new Vector2(width - 18, (y + bottom) / 2);
            foreach (Row term in shown)
            {
                Text(0, y, side - 60, 16, term.Name, 12, Main.Ink); Text(0, y + 15, side - 60, 13, (term.Value is { } value ? Plain(value) + " × " : "") + "weight " + Signed(term.Weight!.Value), 10, Main.Muted);
                Product(term, side - 58, y, 58, line, middle, side + 6, largest); Mark(term, new Rect2(0, y, side, line)); y += line;
            }
            foreach (Row term in biases) { y += 2; Text(0, y, side - 60, 18, term.Name, 12, Main.Muted); Product(term, side - 58, y, 58, 18, middle, side + 6, largest); Mark(term, new Rect2(0, y, side, 18)); y += 20; }
            NodeAt(middle, 16, 13);
            int zero = decided ? terms.Count(term => term.Product == 0) : 0;
            Text(0, y + 2, width, 15, $"+ {terms.Length - shown.Length} more inputs in the larger view" + (zero > 0 ? $" ({zero} added nothing)" : ""), 11, Focused); y = Sums(0, y + 20, width) + 2;
            for (int light = 0; light < 2; light++)
            {
                Row way = lights[light]; float start = y; string name = light == 0 ? "A" : "B";
                y = Wrapped(0, y, width, way.Product is { } part ? $"Light {name}: activation {Signed(way.Value!.Value)} × weight {Signed(way.Weight!.Value)} = {Signed(part)}" : $"Light {name}: inherited weight {Signed(way.Weight!.Value)}", 11, Main.Ink);
                if (scene.LightSums is { } sums && decided) y = Wrapped(0, y - 2, width, $"all eight {slots}: {Signed(light == 0 ? sums.A : sums.B)}, so light {name} went {OnOff(light)}", 10, Main.Muted) + 1;
                Tip(new Rect2(0, start, width, y - start), way.Tip);
            }
            y += 3;
        }
        return Results(0, y, width);

        // The sum, the activation, and what this slot sends to the two lights.
        float Outputs(float x, float at, float side, float line, bool mirrored, Vector2 middle)
        {
            at = Sums(x, at, side);
            foreach (Row way in lights)
            {
                Table(way, x, at, side, line, mirrored, middle, true);
                if (way.Product is { } part && part != 0)
                {
                    float tip = mirrored ? x - 4 : side + 4, back = mirrored ? tip - 8 : tip + 8, row = at + line / 2; Color color = SignColor(part);
                    Shape(() => DrawColoredPolygon(new[] { new Vector2(tip, row), new Vector2(back, row - 4), new Vector2(back, row + 4) }, color));
                }
                at += line;
            }
            if (decided && scene.LightSums is { } sums)
            {
                float start = at; at = Wrapped(x, at, side, $"All eight {slots}: A {Signed(sums.A)}, {OnOff(0)} · B {Signed(sums.B)}, {OnOff(1)}", 11, Main.Ink);
                Tip(new Rect2(x, start, side, at - start), $"A light goes on when the contributions of all eight {slots} add up to more than zero.\nWorked out again from the recorded values, with unrounded numbers:\nlight A {Exact(sums.A)}\nlight B {Exact(sums.B)}");
            }
            return at + 1;
        }

        void Columns(float x, float at, float side, bool mirrored)
        {
            string last = decided ? "contribution" : "";
            if (mirrored) { Text(x, at, 66, 14, last, 10, Main.Muted); Text(x + 62, at, 40, 14, "value", 10, Main.Muted, HorizontalAlignment.Right); Text(x + 104, at, 46, 14, "weight", 10, Main.Muted, HorizontalAlignment.Right); Text(x + 158, at, side - 158, 14, "memory", 10, Main.Muted); return; }
            Text(0, at, side - 152, 14, wide ? "sensor" : "input", 10, Main.Muted); Text(side - 152, at, 40, 14, "value", 10, Main.Muted, HorizontalAlignment.Right);
            Text(side - 110, at, 46, 14, "weight", 10, Main.Muted, HorizontalAlignment.Right); Text(side - 62, at, 62, 14, last, 10, Main.Muted, HorizontalAlignment.Right);
        }
        void Table(Row term, float x, float at, float side, float line, bool mirrored, Vector2 middle, bool plain = false)
        {
            bool dim = decided && term.Product == 0, bias = term.Weight == null; Color ink = dim ? Faint : decided && !bias && !plain && !strong.Contains(term) ? Main.Muted : Main.Ink;
            float name = mirrored ? x + 158 : x, value = mirrored ? x + 62 : side - 152, weight = mirrored ? x + 104 : side - 110;
            Text(name, at, mirrored ? side - 158 : side - 152, line, term.Name, 12, ink);
            if (!bias) { Number(value, at, 40, line, term.Value is { } v ? Plain(v) : "–", ink); Number(weight, at, 46, line, Signed(term.Weight!.Value), ink); }
            Product(term, mirrored ? x : side - 60, at, 60, line, middle, mirrored ? x - 4 : side + 4, largest, mirrored); Mark(term, new Rect2(x, at, side, line));
        }
        void Product(Row term, float x, float at, float wideness, float line, Vector2 middle, float wireX, float most, bool mirrored = false)
        {
            if (term.Product is not { } product) return;
            Number(x, at, wideness, line, Signed(product), SignColor(product), mirrored ? HorizontalAlignment.Left : HorizontalAlignment.Right);
            if (decided) Wire(new Vector2(wireX, at + line / 2), middle, product, most);
        }
        void Mark(Row term, Rect2 area) { Tip(area, term.Tip); if (term.Slot >= 0) ClickSlot(area, term.Slot); if (term.Inference >= 0 && Strongest == 0) ClickInference(area, term.Inference); }
        void NodeAt(Vector2 at, float radius, int size)
        {
            float? activation = decided ? neuron!.Activation : null; bool chosen = turn?.Slot == focus;
            Shape(() =>
            {
                DrawCircle(at, radius, Cell); if (activation is { } a) DrawCircle(at, radius, new Color(SignColor(a), .08f + .92f * MathF.Abs(a)));
                DrawArc(at, radius, 0, Mathf.Tau, 32, Focused, 1.5f, true); if (chosen) DrawArc(at, radius + 3, 0, Mathf.Tau, 32, Gold, 2.5f, true);
            });
            Text(at.X - radius, at.Y - radius, radius * 2, radius * 2, gp16 ? scene.SlotName(focus) : (focus + 1).ToString(), size, activation is { } b && MathF.Abs(b) > .55f ? Main.Background : Main.Ink, HorizontalAlignment.Center);
        }
        float Sums(float x, float at, float room)
        {
            if (!decided) return at;
            float z = neuron!.Sum!.Value, a = neuron.Activation!.Value;
            Text(x, at, room, 18, $"Sum z  {Signed(z)}   →   activation  {Signed(a)}", 12, Main.Ink);
            Tip(new Rect2(x, at, room, 18), $"Sum z of all {terms.Length} contributions and both biases: {Exact(z)}\nz is not recorded. It is worked out again from the recorded values, with unrounded numbers.\nActivation as recorded: {Exact(a)}\nactivation = z / (1 + |z|), always between −1 and +1");
            return at + 19;
        }
    }

    private float Results(float x, float y, float width)
    {
        BrainScene scene = Scene!; ViewBrainTurn? turn = scene.Turn; ViewBrain brain = scene.Brain!; int focus = scene.Focus;
        if (scene.Neuron is { Activation: not null } neuron)
        {
            if (neuron.Chosen && turn!.Outcome is { } outcome)
            {
                y = Wrapped(x, y + 2, width, $"★ Chosen: highest activation among the possible actions. {(outcome.WentThrough ? $"It went through: {Readable(outcome.Status)}." : outcome.Status == "committed" ? "It was carried out, but brought nothing, so the learning rule counts it as not gone through." : $"It did not go through: {Readable(outcome.Status)}.")}", 11, Gold);
                float before = y;
                y = Wrapped(x, y, width, outcome.StaleCredit ? "This gene was changed during the season, so its result taught nothing and its learned bias starts again at zero." :
                    outcome.Learned ? $"Learned bias {Signed(outcome.LearnedBefore)} → {Signed(outcome.LearnedAfter)}, learning rate {Plain(neuron.Rate)}." : "It did not survive the season, so it learned nothing.", 11, Main.Ink);
                Tip(new Rect2(x, before, width, y - before), $"\"Went through\" is the judgement of the learning rule. It does not mean that the action was wise.\nLearned bias before: {Exact(outcome.LearnedBefore)}\nLearned bias after: {Exact(outcome.LearnedAfter)}\nLearning rate: {Exact(neuron.Rate)}");
            }
            else
            {
                int place = scene.Ranking.Where(slot => turn!.Genes[slot].Eligible).ToList().IndexOf(focus);
                y = Wrapped(x, y + 2, width, neuron.Eligible ? $"Not chosen. Place {place + 1} among the {turn!.Genes.Count(gene => gene.Eligible)} possible actions of this decision." : "Not possible in this season, so it could not be chosen, however high its activation.", 11, Main.Muted);
            }
        }
        GeneChange change = scene.Change(focus);
        if (change != GeneChange.None) y = Wrapped(x, y + 2, width, change == GeneChange.Replaced
            ? $"Since then {(scene.IsGp16 ? scene.SlotName(focus) : "this slot")} has a new gene: {turn!.Genes[focus].Name} {Main.Target(turn.Genes[focus].Target)} → {scene.GeneNow(focus)}. Its weights are new, not the ones above."
            : $"Since then this gene has turned to {Main.Target(scene.Organism!.Genes[focus].Target)}. It keeps the weights above, but forgot its activation and learned bias.", 11, Gold);
        float start = y + 2; y = Wrapped(x, start, width, $"Now, after season {brain.Season:N0}: activation {Signed(brain.Activations[focus])}, learned bias {Signed(brain.Learned[focus])}.", 11, Main.Muted);
        Tip(new Rect2(x, start, width, y - start), $"{(scene.Organism!.IsAlive ? "Numbers of now, for the next decision." : "Its last numbers. It is dead and decides nothing more.")}\nActivation: {Exact(brain.Activations[focus])}\nLearned bias: {Exact(brain.Learned[focus])}");
        return y + 2;
        static string Readable(string status) => status.Replace('_', ' ').Replace('.', ' ');
    }
}

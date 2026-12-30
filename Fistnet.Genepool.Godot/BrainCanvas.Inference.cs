using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;
using static Fistnet.Genepool.GodotViewer.BrainScene;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The eight inference neurons of a GP16 brain, and the focused one with all its inputs and everything it adds to.</summary>
public sealed partial class BrainInference : BrainCanvas
{
    private sealed record Entry(string Name, float? Value, float Weight, float? Product, string Tip, int Slot = -1);

    protected override bool Applies(BrainScene scene) => scene.HasSignals;

    protected override float Build(BrainScene scene, float width)
    {
        const float row = 26, list = 142;
        ViewBrainTurn? turn = scene.Turn; int focus = scene.InferenceFocus; string focused = Gp16Explanation.NeuronNames[focus], action = scene.SlotName(scene.Focus);
        float y = Heading(0, width, turn == null ? "INFERENCE N1–N8 · NUMBERS OF NOW" : $"INFERENCE N1–N8 · SEASON {turn.Season:N0}",
            "Eight neurons that read the received signals, some of the organism's own state and their own old values. Each of them adds to all eight action neurons and to all four channels.");
        Text(30, y, 52, 14, turn == null ? "value now" : "new value", 10, Main.Muted, HorizontalAlignment.Right); if (turn != null) Text(84, y, 50, 14, "before", 10, Main.Muted, HorizontalAlignment.Right);
        Text(list, y, width - list, 14, turn == null ? "largest inherited weights" : "largest contributions", 10, Main.Muted); y += 16;
        for (int i = 0; i < Gp16Explanation.Rows; i++)
        {
            Entry[] inputs = Inputs(scene, i); InferenceNeuron? neuron = turn == null ? null : scene.Inference[i]; string name = Gp16Explanation.NeuronNames[i];
            float value = neuron?.After ?? scene.SignalsNow!.Activations[i], top = y; var area = new Rect2(0, y, width, row); var middle = new Vector2(14, y + row / 2); bool here = i == focus;
            Shape(() =>
            {
                if (here) { DrawRect(new Rect2(0, top + 1, width, row - 2), new Color("1d2f49")); DrawRect(new Rect2(.5f, top + 1.5f, width - 1, row - 3), Focused, false, 1); }
                Round(middle, 11, 0, Cell); Round(middle, 11, 0, new Color(SignColor(value), .08f + .92f * MathF.Abs(value))); Round(middle, 12, 1, Main.Muted);
            });
            Text(3, y, 22, row, name, 11, MathF.Abs(value) > .55f ? Main.Background : Main.Ink, HorizontalAlignment.Center);
            Number(34, y, 48, row, Signed(value), SignColor(value)); if (neuron != null) Number(86, y, 48, row, Signed(neuron.Before), DimText(SignColor(neuron.Before), true));
            // As many of the strongest as fit into the line.
            float x = list;
            foreach (Entry input in inputs.Where(input => (input.Product ?? input.Weight) != 0).OrderByDescending(input => MathF.Abs(input.Product ?? input.Weight)).Take(4))
            {
                float number = input.Product ?? input.Weight; string text = $"{input.Name} {Signed(number)}"; float wide = TextWidth(text, 11) + 1;
                if (x + wide > width - 4) { if (x == list) Number(x, y, width - 4 - x, row, text, SignColor(number), HorizontalAlignment.Left, 11); break; }
                Text(x, y, wide, row, text, 11, SignColor(number)); x += wide + 12;
            }
            Tip(area, (neuron == null ? $"{name} now, after season {scene.Brain!.Season:N0}: {Exact(value)}"
                : $"{name}, new value made in season {turn!.Season:N0}: {Exact(value)}\nValue before: {Exact(neuron.Before)}\nSum z of its 21 inputs: {Exact(neuron.Sum)}, worked out again from the recorded values\nnew value = z / (1 + |z|)") +
                "\nClick to see all its inputs and what it adds to.");
            ClickInference(area, i); y += row;
        }

        y = Heading(y + 8, width, $"{focused} · ALL 21 INPUTS");
        y = Wrapped(0, y - 2, width, (scene.InferencePinned ? $"{focused} picked by you; click it again to let it go. " : turn == null ? "Click a row above to see another one. " : $"Follows the one that counts most for {action}; click a row above to change. ") +
            (turn == null ? "Inherited weights of now; values come with the next season." : "Contribution = value × inherited weight."), 10, Main.Muted) + 3;
        // Own state and signals on one side, memory and bias on the other, as far as both fit.
        bool two = width >= BrainInputs.WideFrom; float side = two ? (width - 24) / 2 : Math.Min(width, 340), right = two ? side + 24 : 0;
        Entry[] all = Inputs(scene, focus); float start = y; y = Table(all.Take(two ? Gp16Explanation.Before : all.Length), "input", 0, y, side); float other = two ? Table(all.Skip(Gp16Explanation.Before), "memory and bias", right, start, side) : y;
        if (turn != null)
        {
            InferenceNeuron neuron = scene.Inference[focus]; other += 3;
            Text(right, other, side, 18, $"Sum z  {Signed(neuron.Sum)}   →   new value  {Signed(neuron.After)}", 12, Main.Ink);
            Tip(new Rect2(right, other, side, 18), $"Sum z of all 21 contributions: {Exact(neuron.Sum)}\nz is not recorded. It is worked out again from the recorded values, with unrounded numbers.\nNew value as recorded: {Exact(neuron.After)}\nnew value = z / (1 + |z|), always between −1 and +1"); other += 20;
        }
        y = Heading(Math.Max(y, other) + 8, width, $"{focused} · WHAT IT ADDS TO");
        if (turn != null && turn.Kind != ViewTurnKind.Decision) y = Wrapped(0, y - 2, width, scene.Aging ? "Nothing can be chosen in an aging turn, so the action neurons did not use it. The channels did." : "Nothing was possible, so the action neurons did not use it. The channels did.", 10, Gold) + 3;
        float channels = Table(Outputs(scene, focus, Gp16Explanation.Channels, Gp16Explanation.ChannelCount), "channel", 0, y, side);
        return Math.Max(channels, Table(Outputs(scene, focus, Gp16Explanation.Actions, 8), "action", right, two ? y : channels + 4, side)) + 4;
    }

    private static Entry[] Inputs(BrainScene scene, int index) => Enumerable.Range(0, Gp16Explanation.Inputs).Select(column =>
    {
        string name = Gp16Explanation.InputNames[column], meaning = $"{name}: {Gp16Explanation.InputScales[column]}";
        if (scene.Turn == null) { float weight = scene.SignalsNow!.Weights[index * Gp16Explanation.Row + column]; return new Entry(name, null, weight, null, $"{meaning}\nInherited weight now: {Exact(weight)}\nNo value was watched yet."); }
        BrainTerm term = scene.Inference[index].Inputs[column];
        return new Entry(name, term.Value, term.Weight, term.Product, $"{meaning}\nValue in season {scene.Turn.Season:N0}: {Exact(term.Value)}\nInherited weight: {Exact(term.Weight)}\nContribution, value × weight: {Exact(term.Product)}");
    }).ToArray();

    private static Entry[] Outputs(BrainScene scene, int index, int first, int count) => Enumerable.Range(0, count).Select(k =>
    {
        bool channel = first == Gp16Explanation.Channels; string name = "→ " + (channel ? Gp16Explanation.ChannelNames[k] : scene.ActionText(k)), from = Gp16Explanation.NeuronNames[index], more = channel ? "" : "\nClick to look at this action neuron."; int slot = channel ? -1 : k;
        if (scene.Turn == null) { float weight = scene.SignalsNow!.Weights[index * Gp16Explanation.Row + first + k]; return new Entry(name, null, weight, null, $"Inherited weight now: {Exact(weight)}{more}", slot); }
        BrainTerm term = (channel ? scene.Inference[index].Channels : scene.Inference[index].Actions)[k];
        return new Entry(name, term.Value, term.Weight, channel || scene.Turn.Kind == ViewTurnKind.Decision ? term.Product : null, $"New value of {from} × inherited weight = contribution\n{Exact(term.Value)} × {Exact(term.Weight)} = {Exact(term.Product)}" +
            (channel || scene.Turn.Kind == ViewTurnKind.Decision ? "" : "\nNot used in this season, because no action could be chosen.") + more, slot);
    }).ToArray();

    /// <summary>Name, value, weight and contribution in columns; returns where it ends.</summary>
    private float Table(IEnumerable<Entry> entries, string title, float x, float y, float side)
    {
        const float line = 17; bool values = Scene!.Turn != null; float name = side - 152;
        Text(x, y, name, 14, title, 10, Main.Muted); Text(x + name, y, 40, 14, "value", 10, Main.Muted, HorizontalAlignment.Right); Text(x + side - 110, y, 46, 14, "weight", 10, Main.Muted, HorizontalAlignment.Right);
        if (values) Text(x + side - 62, y, 62, 14, "contribution", 10, Main.Muted, HorizontalAlignment.Right); y += 16;
        foreach (Entry entry in entries)
        {
            Color ink = entry.Product == 0 ? Faint : Main.Ink; var area = new Rect2(x, y, side, line);
            Number(x, y, name, line, entry.Name, ink, HorizontalAlignment.Left); Number(x + name, y, 40, line, entry.Value is { } value ? Plain(value) : "–", ink); Number(x + side - 110, y, 46, line, Signed(entry.Weight), ink);
            if (entry.Product is { } product) Number(x + side - 60, y, 60, line, Signed(product), SignColor(product)); else if (values) Text(x + side - 60, y, 60, line, "–", 12, Faint, HorizontalAlignment.Right);
            Tip(area, entry.Tip); if (entry.Slot >= 0) ClickSlot(area, entry.Slot); y += line;
        }
        return y;
    }
}

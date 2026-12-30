using System.Globalization;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>What became of a gene between the shown turn and now.</summary>
public enum GeneChange { None, Turned, Replaced }

/// <summary>Why the brain view shows what it shows.</summary>
public enum BrainState { NoWorld, NoBrainRule, NothingSelected, EmptyCell, Waiting, Gone, BeforeFirstTurn, Turn }

/// <summary>
/// Everything the tab and the larger view say about one frame, one selection and one focused slot. Numbers come from the
/// recorded turn or from <see cref="BrainExplanation"/>; nothing of the brain is calculated here.
/// </summary>
public sealed class BrainScene
{
    public BrainState State { get; private init; }
    public string Title { get; private init; } = "";
    /// <summary>Which season is shown, in one line.</summary>
    public string Status { get; private init; } = "";
    /// <summary>What a reader must know before reading the numbers, or empty.</summary>
    public string Note { get; private init; } = "";
    public ViewOrganism? Organism { get; private init; }
    public ViewBrain? Brain => Organism?.Brain;
    /// <summary>The last turn with inputs: the one whose numbers are shown.</summary>
    public ViewBrainTurn? Turn { get; private init; }
    public int Focus { get; private init; }
    public bool Pinned { get; private init; }
    public BrainNeuron? Neuron { get; private init; }
    public IReadOnlyList<int> Ranking { get; private init; } = System.Array.Empty<int>();
    /// <summary>The possible slot that would have acted if the chosen one had not been there, or -1.</summary>
    public int NextInLine { get; private init; } = -1;
    public (float A, float B)? LightSums { get; private init; }
    public bool HasBrain => State is BrainState.BeforeFirstTurn or BrainState.Turn;

    // ---- Only in a GP16 world ----

    /// <summary>The world has GP16 brains, also when nothing is selected.</summary>
    public bool IsGp16 { get; private set; }
    public (int Width, int Height) Board { get; private set; }
    /// <summary>The inference part of the shown turn, and the present numbers.</summary>
    public ViewGp16Turn? Signals => Turn?.Gp16;
    public ViewGp16State? SignalsNow => Brain?.Gp16;
    /// <summary>There is something to show in the canvases for signals.</summary>
    public bool HasSignals => IsGp16 && HasBrain && (Turn == null ? SignalsNow != null : Signals != null);
    /// <summary>The shown turn is an aging turn: it looked, thought and sent, but could choose nothing.</summary>
    public bool Aging => Turn?.Kind == ViewTurnKind.Aging;
    public IReadOnlyList<InferenceNeuron> Inference { get; private set; } = System.Array.Empty<InferenceNeuron>();
    public IReadOnlyList<ChannelSum> Channels { get; private set; } = System.Array.Empty<ChannelSum>();
    /// <summary>The inference neuron with all its inputs: the picked one, or the one that contributes most to the focused action.</summary>
    public int InferenceFocus { get; private set; }
    public bool InferencePinned { get; private set; }

    /// <param name="answered">The frame was made after the selection reached the simulation.</param>
    /// <param name="pinned">The slot the user chose to look at, or null to follow the chosen action.</param>
    /// <param name="inference">The inference neuron the user chose to look at, or null.</param>
    public static BrainScene From(ViewFrame? frame, long? id, (int X, int Y)? cell, bool answered, int? pinned, int? inference = null)
    {
        BrainScene scene = Make(frame, id, cell, answered, pinned);
        if (frame?.Options.Policy.Learning != LearningPolicy.Gp16) return scene;
        scene.IsGp16 = true; scene.Board = (frame.Width, frame.Height); scene.InferencePinned = inference.HasValue; scene.InferenceFocus = inference ?? 0;
        if (scene.Signals == null) return scene;
        scene.Inference = Enumerable.Range(0, Gp16Explanation.Rows).Select(index => Gp16Explanation.Neuron(scene.Turn, index)).ToArray();
        scene.Channels = Enumerable.Range(0, Gp16Explanation.ChannelCount).Select(channel => Gp16Explanation.Channel(scene.Turn, channel)).ToArray();
        if (inference == null) scene.InferenceFocus = scene.Inference.MaxBy(neuron => MathF.Abs(neuron.Actions[scene.Focus].Product))!.Index;
        return scene;
    }

    private static BrainScene Make(ViewFrame? frame, long? id, (int X, int Y)? cell, bool answered, int? pinned)
    {
        if (frame == null) return new BrainScene { State = BrainState.NoWorld, Title = "NO WORLD YET", Status = "The brain of an organism appears here once a world is ready." };
        bool gp16 = frame.Options.Policy.Learning == LearningPolicy.Gp16;
        if (!gp16 && frame.Options.Policy.Learning != LearningPolicy.Gp8)
            return new BrainScene
            {
                State = BrainState.NoBrainRule, Title = "NO NEURAL NETWORK HERE",
                Status = $"This world learns with \"{RuleName(frame.Options.Policy.Learning)}\". " + (frame.Options.Policy.Learning == LearningPolicy.RepairedLegacy
                    ? "Its organisms choose with a table of past rewards, so there are no neurons, activations or lights to show."
                    : "Its organisms try what they have not tried yet and otherwise use a table of past rewards, so there are no neurons, activations or lights to show."),
                Note = "To see brains: New simulation… → Learning → GP8 brains (experimental) or GP16 distributed inference (experimental)."
            };
        if (id == null)
            return cell is { } empty
                ? new BrainScene { State = BrainState.EmptyCell, Title = $"CELL {empty.X}, {empty.Y}", Status = "No organism was selected here, so there is no brain to show.", Note = "Click an organism to see its brain." }
                : new BrainScene { State = BrainState.NothingSelected, Title = "SEE AN ORGANISM THINK", Status = "Nothing is selected.", Note = gp16 ? "Click an organism to see its brain: what it received, what its eight inference neurons made of it, which action won and what it sent."
                    : "Click an organism to see its brain: what it saw, how its eight neurons added it up, and which action won." };
        if (!answered) return Pending(id.Value);
        if (frame.Selected is not { } organism || organism.Id != id)
            return new BrainScene { State = BrainState.Gone, Title = $"ORGANISM #{id}", Status = "It was no longer present when your selection reached a completed season.", Note = "Click another organism to follow it." };
        if (organism.Brain is not { } brain) return Pending(id.Value);

        ViewBrainTurn? turn = brain.LastLook, last = brain.LastTurn;
        int focus = pinned ?? (turn != null && turn.Slot >= 0 ? turn.Slot : 0);
        string title = $"ORGANISM #{organism.Id}  ·  {(organism.IsAlive ? "following" : "died")}";
        if (turn == null)
            return new BrainScene
            {
                State = BrainState.BeforeFirstTurn, Title = title, Organism = organism, Focus = focus, Pinned = pinned.HasValue,
                Status = $"Numbers of now, after season {brain.Season:N0}",
                Note = last == null ? "No decision was watched yet. Press Step season to see one."
                    : Silent(last, gp16) + (organism.IsAlive ? " No decision was watched yet. Press Step season to go on." : "")
            };
        IReadOnlyList<int> ranking = BrainExplanation.Ranking(turn);
        string note = ReferenceEquals(turn, last) ? "" : Silent(last!, gp16) + $" Below is its last look, in season {turn.Season:N0}.";
        if (gp16)
        {
            if (turn.Kind == ViewTurnKind.Aging) note += " This was its aging turn: it looked, thought and sent its channels, but could choose nothing and lit no light.";
            else if (turn.Kind == ViewTurnKind.NoEligibleGene) note += " None of its eight actions was possible, so it chose nothing and lit no light. It still thought and sent its channels.";
            if (!turn.Survived) note += " It died later in this season, so nobody could read what it wanted to send.";
            note = note.Trim();
        }
        else if (turn.Kind == ViewTurnKind.NoEligibleGene) note = (note + " None of its eight actions was possible, so the brain added nothing up, chose nothing and sent no light.").Trim();
        else if (!turn.Survived) note = (note + " It died later in this season.").Trim();
        return new BrainScene
        {
            State = BrainState.Turn, Title = title, Organism = organism, Turn = turn, Focus = focus, Pinned = pinned.HasValue, Note = note,
            Status = turn.Kind == ViewTurnKind.Decision ? $"Decision of season {turn.Season:N0}" : turn.Kind == ViewTurnKind.Aging ? $"Season {turn.Season:N0}, aging turn: it looked, thought and sent, but could choose nothing"
                : gp16 ? $"Season {turn.Season:N0}: it looked and thought, but nothing was possible" : $"Season {turn.Season:N0}: it looked, but nothing was possible",
            Neuron = BrainExplanation.Neuron(turn, focus), Ranking = ranking, LightSums = BrainExplanation.LightSums(turn),
            NextInLine = ranking.Where(slot => slot != turn.Slot && turn.Genes[slot].Eligible).DefaultIfEmpty(-1).First()
        };
    }

    private static BrainScene Pending(long id) => new() { State = BrainState.Waiting, Title = $"ORGANISM #{id}", Status = "Fetching its brain…" };

    private static string Silent(ViewBrainTurn turn, bool gp16) => turn.Kind switch
    {
        // In a GP16 world an aging turn without inputs is a gap in the record, not a turn without a look.
        ViewTurnKind.Aging when gp16 => $"Season {turn.Season:N0} was its aging turn, but what it thought and sent was not recorded." + (turn.Survived ? "" : " It died in that season."),
        ViewTurnKind.AgeLimit => $"Season {turn.Season:N0}: it had reached the highest age and died before it looked.",
        ViewTurnKind.Aging => $"Season {turn.Season:N0} was its aging turn: it did not look, chose nothing and sent no light." + (turn.Survived ? "" : " It died in that season."),
        _ => $"Season {turn.Season:N0} was not recorded: nobody saw what it did or whether it sent light."
    };

    public static string RuleName(LearningPolicy policy) => policy switch
    { LearningPolicy.RepairedLegacy => "Repaired legacy", LearningPolicy.BoundedExploratory => "Bounded exploration", LearningPolicy.Gp16 => "GP16 distributed inference (experimental)", _ => "GP8 brains (experimental)" };

    /// <summary>What a slot is called at the beginning of a text and within one. In a GP16 world the actions are A1 to A8, next to N1 to N8 and C1 to C4.</summary>
    public string SlotName(int slot) => (IsGp16 ? "A" : "Slot ") + (slot + 1);
    public string SlotWord(int slot) => (IsGp16 ? "A" : "slot ") + (slot + 1);
    /// <summary>For example "A3 · Move ↑ N".</summary>
    public string ActionText(int slot) { var (name, target) = Gene(slot); return $"{SlotName(slot)} · {name} {Main.Target(target)}"; }

    /// <summary>Action and target of a slot: of the shown turn, or of now when no turn is shown.</summary>
    public (string Name, string Target) Gene(int slot) => Turn != null ? (Turn.Genes[slot].Name, Turn.Genes[slot].Target) : (Organism!.Genes[slot].Name, Organism.Genes[slot].Target);
    public string GeneText(int slot) { var (name, target) = Gene(slot); return $"{name}  {Main.Target(target)}"; }
    /// <summary>The gene that is in this slot now.</summary>
    public string GeneNow(int slot) => $"{Organism!.Genes[slot].Name} {Main.Target(Organism.Genes[slot].Target)}";
    /// <summary>What happened to the gene since the shown turn. Only a new gene gets new weights, even one with the same action and target; a turned gene keeps its own.</summary>
    public GeneChange Change(int slot)
    {
        if (Turn == null) return GeneChange.None;
        for (int k = slot * 28; k < slot * 28 + 28; k++) if (Turn.Weights[k] != Brain!.Weights[k]) return GeneChange.Replaced;
        return Turn.Genes[slot].Target != Organism!.Genes[slot].Target ? GeneChange.Turned : GeneChange.None;
    }

    // Three digits on the board, all digits of the 32-bit number in the tooltips.
    // Only an exact zero is written as 0.000.
    public static string Signed(float value) => (value > 0 ? "+" : "") + Plain(value);
    public static string Plain(float value)
    {
        // By way of decimal: the format of a float would round 0.1124999970 twice and write 0.113.
        decimal size = (decimal)Math.Abs((double)value); string sign = value < 0 ? "−" : "";
        if (value == 0) return "0.000"; if (size < .00005m) return sign + "<0.0001";
        int digits = size < .0005m ? 4 : 3; return sign + Math.Round(size, digits, MidpointRounding.AwayFromZero).ToString(digits == 4 ? "0.0000" : "0.000", CultureInfo.InvariantCulture);
    }
    public static string Exact(float value) => value.ToString("R", CultureInfo.InvariantCulture);
}

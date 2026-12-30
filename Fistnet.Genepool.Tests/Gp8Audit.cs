using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Tests;

/// <summary>What one organism knew before a season, and what became of its decision.</summary>
internal sealed class Gp8Turn
{
    public Organism Me { get; init; }
    public float[] Sensors { get; init; }
    public float[] Weights { get; init; }
    public float[] Activations { get; init; }
    public float[] Learned { get; init; }
    public int Signals { get; init; }
    public IDnaElement[] Genes { get; init; }
    public TargetTypes[] Targets { get; init; }
    public bool Decides { get; init; }
    public bool Completed { get; set; }
    public bool Survived { get; set; }
    public ActionDecision Decision { get; set; }
    public int Slot => Decision?.Candidate.Slot ?? -1;

    public object Example(string name) => new
    {
        id = name, w = Weights, x = Sensors, h = Activations, p = Learned, signalsBefore = Signals, slot = Slot, bits = Me.Brain.Gp8.Signals,
        action = Decision?.Candidate.Identity.Type.ToString(), direction = Decision?.Candidate.Identity.Target.ToString(),
        status = Decision?.Outcome.Status, effective = Decision == null ? (bool?)null : Gp8Audit.Effective(Decision),
        staleCredit = Decision?.Outcome.StaleCreditDiscarded, hAfter = Gp8Audit.Activations(Me).ToArray(), pAfter = Gp8Audit.Learned(Me).ToArray()
    };
}

/// <summary>
/// Plays a season and holds every organism on the board to contract GP8-v1. What each brain sees, what it
/// remembers, learns, shows and hands to its children is worked out here a second time, from the board itself.
/// Two things are shared with the engine: the kernel, which has its own cases checked in another language, and the
/// rule that says which action is possible, which is older than the brains and has its own tests.
/// </summary>
internal sealed class Gp8Audit
{
    public int Turns, Silent, Lit, SawLight, Went, Failed, Stale, Replaced, Turned, Removed, Births, FreshAtBirth, Copied, Mutated;

    public static float[] Weights(Organism organism) => Check.Field<float[]>(organism.Brain.Gp8, "weights");
    public static float[] Activations(Organism organism) => Check.Field<float[]>(organism.Brain.Gp8, "activations");
    public static float[] Learned(Organism organism) => Check.Field<float[]>(organism.Brain.Gp8, "learned");
    public static IEnumerable<Organism> Everyone() => Board.BoardElement.Cast<BoardSquare>().Where(s => s.IsOccupied).Select(s => s.Occupant);

    public List<Gp8Turn> Season()
    {
        // The refresh and setup phases come before the decisions; they only change the food in reach.
        // It is written here in advance, so that the view can be read now; setup writes the same value again.
        int growth = (Board.Season + 1) % 8 == 0 ? Board.RunOptions.FoodRegrowthPerAge : 0;
        foreach (BoardSquare square in Board.BoardElement) square.Occupant?.SetAvailableFood(square.FoodRemaining + growth);
        List<Gp8Turn> turns = Board.BoardElement.Cast<BoardSquare>().Where(s => s.IsOccupied).Select(Before).ToList();
        var known = turns.ToDictionary(t => t.Me);
        void Completed(Organism organism, ActionDecision decision, bool present, int x, int y)
        { Gp8Turn turn = known[organism]; turn.Completed = true; turn.Decision = decision; turn.Survived = present; }
        Board.SeasonActorCompleted += Completed;
        try { Board.ExecuteSingleSeason(true); }
        finally { Board.SeasonActorCompleted -= Completed; }

        HashSet<Organism> present = Everyone().ToHashSet();
        foreach (Gp8Turn turn in turns) { Check.Equal(present.Contains(turn.Me), turn.Survived, "Presence after the season"); After(turn); }
        var byId = turns.ToDictionary(t => t.Me.Id);
        foreach (Organism child in present.Where(o => !known.ContainsKey(o))) Newborn(child, byId[child.Parent1Id], byId[child.Parent2Id]);
        return turns;
    }

    private static Gp8Turn Before(BoardSquare square)
    {
        Organism me = square.Occupant;
        return new Gp8Turn
        {
            Me = me, Sensors = See(square), Weights = Weights(me).ToArray(), Activations = Activations(me).ToArray(), Learned = Learned(me).ToArray(),
            Signals = me.Brain.Gp8.Signals, Genes = me.DnaSequence.ToArray(), Targets = me.DnaSequence.Select(g => g.Target).ToArray(),
            Decides = !me.IsDead && me.Age < Organism.MAX_AGE && Check.Field<byte>(me, "currentSequenceIndex") < 8
        };
    }

    /// <summary>A species is the eight action types in their order. Read from the genes, without the engine's own species code.</summary>
    public static bool SameSpecies(Organism one, Organism other)
    {
        for (int slot = 0; slot < 8; slot++) if (one.DnaSequence[slot].DnaType != other.DnaSequence[slot].DnaType) return false;
        return true;
    }
    /// <summary>Whether lights and signals of the other one arrive, as the options of the world say.</summary>
    public static bool Hears(Organism me, Organism other) => !Board.RunOptions.Policy.SameSpeciesOnly || SameSpecies(me, other);

    /// <summary>The 8 x 16 sensors at the start of a season.</summary>
    public static float[] See(BoardSquare square)
    {
        Organism me = square.Occupant;
        bool species = Board.RunOptions.Policy.CheckSpecies;
        int x = square.Position.X, y = square.Position.Y;
        BoardSquare At(int dx, int dy) => x + dx is >= 0 and < 100 && y + dy is >= 0 and < 100 ? Board.BoardElement[x + dx, y + dy] : null;
        int lightA = 0, lightB = 0;
        foreach (var (dx, dy) in new[] { (-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1) })
        {
            Organism near = At(dx, dy)?.Occupant;
            int shown = near != null && Hears(me, near) ? near.Brain.Gp8.Signals : 0;
            if (shown is 1 or 3) lightA++;
            if (shown is 2 or 3) lightB++;
        }
        var seen = new List<float>();
        foreach (IDnaElement gene in me.DnaSequence)
        {
            BoardSquare cell = At((int)gene.Target % 3 - 1, (int)gene.Target / 3 - 1);
            Organism other = cell?.Occupant;
            bool self = other == me;
            int shown = other == null || self || !Hears(me, other) ? 0 : other.Brain.Gp8.Signals;
            seen.AddRange(new[]
            {
                Share(me.Health, 50), Share(me.FoodBalance, 10), Share(me.AvailableFood, 10), Share(me.Age, 255),
                Bit(me.IsActionEligible(gene, other)), Bit(cell != null), Bit(other != null), Bit(self), Bit(other != null && !self && (species ? SameSpecies(me, other) : other.DnaCode == me.DnaCode)),
                Share(other?.Health ?? 0, 50), Share(other?.FoodBalance ?? 0, 10), Share(other?.AvailableFood ?? 0, 10),
                Bit(shown is 1 or 3), Bit(shown is 2 or 3), lightA / 8f, lightB / 8f
            });
        }
        return seen.ToArray();
    }

    private static float Bit(bool value) => value ? 1 : 0;
    private static float Share(int value, int whole) => value <= 0 ? 0 : value >= whole ? 1 : (float)value / whole;

    public static bool Effective(ActionDecision decision)
    {
        ActionOutcome o = decision.Outcome;
        if (!o.Committed) return false;
        DnaTypes type = decision.Candidate.Identity.Type;
        if (type == DnaTypes.Move) return o.Moved;
        if (type == DnaTypes.CombineDna) return o.BirthPlaced;
        if (type == DnaTypes.GenerateFood) return o.FoodGathered > 0;
        if (type == DnaTypes.Kill) return o.Damage > 0;
        if (type == DnaTypes.Infect) return o.Mutations > 0;
        return true;
    }

    private void After(Gp8Turn turn)
    {
        Check.True(turn.Completed, "An organism of the season was not completed");
        Organism me = turn.Me;
        float[] next = turn.Activations.ToArray();
        int slot = -1, bits = 0;
        if (turn.Decides) slot = Gp8Kernel.Decide(turn.Weights, turn.Sensors, turn.Activations, turn.Learned, next, out bits);
        Check.Equal(slot, turn.Slot, "Chosen slot");
        if (slot >= 0) { Turns++; Check.Equal("GP8", turn.Decision.ChoiceLabel); } else Silent++;
        if (turn.Sensors[14] + turn.Sensors[15] > 0) SawLight++;

        float[] rows = Weights(me), remembered = Activations(me), learned = Learned(me);
        for (int i = 0; i < 8; i++)
        {
            bool replaced = !ReferenceEquals(me.DnaSequence[i], turn.Genes[i]), turned = !replaced && me.DnaSequence[i].Target != turn.Targets[i];
            if (replaced) { Replaced++; Check.True(IsFresh(rows, i) && !Row(rows, i).SequenceEqual(Row(turn.Weights, i)), "A replaced gene kept its row"); }
            else Check.True(Row(rows, i).SequenceEqual(Row(turn.Weights, i)), "A row changed without another gene");
            if (turned) Turned++;
            float expected = turn.Learned[i];
            if (i == slot)
            {
                Check.Equal(replaced || turned, turn.Decision.Outcome.StaleCreditDiscarded, "Stale credit");
                if (replaced || turned) Stale++;
                else if (turn.Survived)
                {
                    bool went = Effective(turn.Decision);
                    if (went) Went++; else Failed++;
                    float distance = (went ? .25f : -.25f) - expected, step = turn.Weights[i * 28 + 27] * distance;
                    expected = Math.Max(-.25f, Math.Min(.25f, expected + step));
                }
            }
            Check.Equal(replaced || turned ? 0f : expected, learned[i], "Learned bias");
            Check.Equal(replaced || turned ? 0f : next[i], remembered[i], "Activation");
        }
        if (!turn.Survived) Removed++;
        int shown = turn.Survived && slot >= 0 ? bits : 0;
        if (shown > 0) Lit++;
        Check.Equal(shown, me.Brain.Gp8.Signals, "Light after the season");
    }

    private void Newborn(Organism child, Gp8Turn first, Gp8Turn second)
    {
        Births++;
        Check.True(Activations(child).All(v => v == 0) && Learned(child).All(v => v == 0) && child.Brain.Gp8.Signals == 0, "A newborn remembers, learned or shines");
        float[] rows = Weights(child);
        for (int i = 0; i < 8; i++)
        {
            // Gene codes are random 31-bit numbers: an equal code in the same slot means the same line.
            // A parent may have got another gene before or after the birth, so both of its states count.
            // When both parents have the line, the row of either is accepted; the inheritance test holds the exact donor.
            var sources = new[] { first, second }.SelectMany(p => new[] { (p.Genes[i].DnaCode, Row(p.Weights, i)), (p.Me.DnaSequence[i].DnaCode, Row(Weights(p.Me), i)) })
                .Where(p => p.DnaCode == child.DnaSequence[i].DnaCode).Select(p => p.Item2).ToList();
            if (sources.Count == 0) { FreshAtBirth++; Check.True(IsFresh(rows, i), "A birth defect needs a new row"); continue; }
            int changed = sources.Min(source => Changes(source, Row(rows, i)));
            Check.True(changed <= 1, "An inherited row differs from every source in more than one allowed step");
            Copied++; Mutated += changed;
        }
    }

    private static float[] Row(float[] rows, int slot) => rows[(slot * 28)..(slot * 28 + 28)];

    private static bool IsFresh(float[] rows, int slot) => rows[slot * 28 + 27] == 1f / 16
        && Row(rows, slot).Take(27).All(w => Math.Abs(w) <= .25f && w * 64 == MathF.Round(w * 64));

    // Steps between a source row and its copy; many when one of them is not an allowed step.
    private static int Changes(float[] source, float[] copy)
    {
        int count = 0;
        for (int column = 0; column < 28; column++)
        {
            if (source[column] == copy[column]) continue;
            float size = column == 27 ? 1f / 64 : 1f / 16, low = column == 27 ? 0 : -1, high = column == 27 ? 1f / 8 : 1;
            bool allowed = copy[column] == Math.Min(high, source[column] + size) || copy[column] == Math.Max(low, source[column] - size);
            count += allowed ? 1 : 100;
        }
        return count;
    }
}

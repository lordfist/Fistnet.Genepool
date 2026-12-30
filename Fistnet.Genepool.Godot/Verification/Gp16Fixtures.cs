using Fistnet.Genepool.Control;
using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>What the followed organism of a made-up GP16 frame is doing.</summary>
internal enum Gp16Case { Changed, Same, Aging, NoAction, Died, Unwatched, NoInfluence }

/// <summary>Where its distant source lies.</summary>
internal enum Gp16Reach { Three, Two, Four, Five, Twelve, Empty, Outside }

/// <summary>Made-up frames of a GP16 world, for checks of the pictures only. They say nothing about the simulation.</summary>
internal static class Gp16Fixtures
{
    internal const int Season = 65;
    internal const long FollowedId = 90_001;
    // It decided at the western edge and then stepped east, onto a cell that was empty when it looked.
    internal const int OriginX = 0, OriginY = 50, PresentX = 1, PresentY = 50;
    internal const int Chosen = 3, Unsignalled = 1;

    // All signs and sizes, the exact zero and numbers too small for three digits.
    private static readonly float[] Sizes = { 0f, .0004f, -.0004f, .00001f, -.00001f, .05f, -.05f, .25f, -.25f, .5f, -.5f, .75f, -.75f, .999f, -.999f };
    private static readonly int[] Colors = { unchecked((int)0xFF63C7CA), unchecked((int)0xFFDFBA66), unchecked((int)0xFFD97B9A) };
    // Cells around the followed decision whose occupancy the checks rely on.
    private static readonly (int X, int Y)[] Occupied = { (0, 49), (0, 51), (1, 51), (2, 50), (3, 51), (4, 47), (5, 55), (12, 43) };
    private static readonly (int X, int Y)[] Vacant = { (0, 50), (1, 49), (3, 46) };

    internal static (int X, int Y) Offset(Gp16Reach reach) => reach switch
    {
        Gp16Reach.Two => (2, 0), Gp16Reach.Four => (4, -3), Gp16Reach.Five => (5, 5), Gp16Reach.Twelve => (12, -7),
        Gp16Reach.Empty => (3, -4), Gp16Reach.Outside => (-3, 1), _ => (3, 1)
    };

    /// <summary>Published channels of a made-up organism; every 97th sends nothing at all.</summary>
    private static float Sample(int k, int channel) => k % 97 == 0 ? 0f : Sizes[(k * 7 + channel * 4 + k / 15) % Sizes.Length];

    internal static ViewFrame Create(Gp16Case what = Gp16Case.Changed, Gp16Reach reach = Gp16Reach.Three, long run = 601, int population = 2000)
    {
        ViewFrame frame = ViewerFixtures.Create(0, Season, run);
        var cells = frame.Cells.ToArray();
        var published = new float[10_000 * 4];
        var influence = new byte[10_000];
        int living = 0;
        for (int index = 0; index < 10_000; index++)
        {
            int x = index % 100, y = index / 100;
            bool there = Occupied.Contains((x, y)) || !Vacant.Contains((x, y)) && (x, y) != (PresentX, PresentY) && index * 7919 % 10_000 < population;
            if (!there) continue;
            cells[index] = cells[index] with { OrganismId = index + 1, ColorArgb = Colors[index % 3], PatternKey = $"pattern-{index % 3}" };
            for (int c = 0; c < 4; c++) published[index * 4 + c] = Sample(living, c);
            living++;
        }
        // Every fifth one moved: it decided on the cell to its west, which is empty now. Marks belong there.
        for (int index = 0, seen = 0; index < 10_000; index++)
        {
            if (cells[index].OrganismId == null) continue;
            int origin = index;
            if (seen % 5 == 0 && index % 100 > 14 && cells[index - 1].OrganismId == null && influence[index - 1] == 0) origin = index - 1;
            influence[origin] = (byte)(1 + seen % 3);
            seen++;
        }

        bool alive = what != Gp16Case.Died;
        ViewBrainTurn turn = Turn(what, reach, Season, frame: cells);
        int present = PresentY * 100 + PresentX, from = OriginY * 100 + OriginX;
        influence[from] = (byte)(turn.Slot < 0 ? ViewInfluence.NoAction : turn.Gp16.MutedSlot == turn.Slot ? ViewInfluence.Same : ViewInfluence.Changed);
        if (alive)
        {
            cells[present] = cells[present] with { OrganismId = FollowedId, ColorArgb = Colors[0], PatternKey = "pattern-0" };
            for (int c = 0; c < 4; c++) published[present * 4 + c] = turn.Gp16.Sent[c];
            living++;
        }

        var genes = turn.Genes.Select(gene => new ViewGene(gene.Slot, gene.Name, gene.Target, gene.Code)).ToArray();
        var offset = Offset(reach);
        ViewBrainTurn[] turns = what == Gp16Case.Unwatched ? Array.Empty<ViewBrainTurn>()
            : new[] { Turn(Gp16Case.Same, reach, Season - 2, cells), Turn(Gp16Case.Same, reach, Season - 1, cells), turn };
        var brain = new ViewBrain(Season, turn.Weights, turn.After, turn.Learned, alive ? turn.Lights : 0, Array.AsReadOnly(turns))
        {
            Gp16 = new ViewGp16State(turn.Gp16.Weights, turn.Gp16.After, Array.AsReadOnly(alive ? turn.Gp16.Sent.ToArray() : new float[4]), offset.X, offset.Y)
        };
        var organism = new ViewOrganism(FollowedId, 17, 24, 3, PresentX, PresentY, alive, alive ? 41 : 0, 5, 3, 8, 7, 41, 2, "pattern-0",
            Array.AsReadOnly(genes), Array.Empty<ViewAction>()) { Brain = brain };

        return frame with
        {
            Cells = Array.AsReadOnly(cells), Population = living, Selected = organism,
            Patterns = Array.AsReadOnly(Enumerable.Range(0, 3).Select(i => new ViewPattern($"pattern-{i}", "Gather → Move → Eat", living / 3)).ToArray()),
            Markers = Array.Empty<ViewMarker>(),
            Options = new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp16 } },
            Gp16 = new ViewGp16Frame(Season, Array.AsReadOnly(published), what == Gp16Case.NoInfluence ? null! : Array.AsReadOnly(influence))
        };
    }

    /// <summary>The same made-up world as a GP8 world would show it: no signals and no inference anywhere.</summary>
    internal static ViewFrame WithoutSignals(long run = 602)
    {
        ViewFrame frame = Create(run: run);
        ViewBrain brain = frame.Selected.Brain;
        return frame with
        {
            Gp16 = null!,
            Options = new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp8 } },
            Selected = frame.Selected with { Brain = brain with { Gp16 = null!, Turns = Array.AsReadOnly(brain.Turns.Select(turn => turn with { Gp16 = null! }).ToArray()) } }
        };
    }

    // ---- One turn, calculated here with the rules of the design and 32-bit rounding after every operation ----

    private static float Squash(float z) => (float)(z / (float)(1f + Math.Abs(z)));

    // Also used for the turns of a real world, so that the engine's numbers meet a second calculation.
    internal static float[] Inference(IReadOnlyList<float> n, IReadOnlyList<float> sensors, IReadOnlyList<float> received, IReadOnlyList<float> before)
    {
        var after = new float[8];
        for (int i = 0; i < 8; i++)
        {
            float sum = n[i * 33 + 20];
            for (int column = 0; column < 20; column++)
            {
                float input = column < 4 ? sensors[column] : column < 12 ? received[column - 4] : before[column - 12];
                sum = (float)(sum + (float)(n[i * 33 + column] * input));
            }
            after[i] = Squash(sum);
        }
        return after;
    }

    internal static float[] Sending(IReadOnlyList<float> n, IReadOnlyList<float> inferred)
    {
        var sent = new float[4];
        for (int c = 0; c < 4; c++)
        {
            float sum = 0f;
            for (int i = 0; i < 8; i++) sum = (float)(sum + (float)(inferred[i] * n[i * 33 + 21 + c]));
            sent[c] = Squash(sum);
        }
        return sent;
    }

    /// <summary>The eight activations of the action neurons and the slot they choose.</summary>
    internal static (float[] After, int Slot) Actions(IReadOnlyList<float> w, IReadOnlyList<float> sensors, IReadOnlyList<float> before, IReadOnlyList<float> learned, IReadOnlyList<float> n, IReadOnlyList<float> inferred)
    {
        var after = new float[8]; int chosen = -1;
        for (int slot = 0; slot < 8; slot++)
        {
            float sum = (float)(w[slot * 28 + 26] + learned[slot]);
            for (int k = 0; k < 16; k++) sum = (float)(sum + (float)(w[slot * 28 + k] * sensors[slot * 16 + k]));
            for (int j = 0; j < 8; j++) sum = (float)(sum + (float)(w[slot * 28 + 16 + j] * before[j]));
            for (int i = 0; i < 8; i++) sum = (float)(sum + (float)(inferred[i] * n[i * 33 + 25 + slot]));
            after[slot] = Squash(sum);
            if (sensors[slot * 16 + 4] == 1f && (chosen < 0 || after[slot] > after[chosen])) chosen = slot;
        }
        return (after, chosen);
    }

    private static ViewSource Source(int x, int y, ViewCell[] frame, int reachMask, float[] values)
    {
        if (x < 0 || y < 0 || x > 99 || y > 99) return new ViewSource(x, y, ViewPlace.Outside, null, 0, Array.AsReadOnly(new float[4]));
        long? id = frame[y * 100 + x].OrganismId;
        return id == null || values == null ? new ViewSource(x, y, ViewPlace.Empty, null, 0, Array.AsReadOnly(new float[4]))
            : new ViewSource(x, y, ViewPlace.Neighbour, id, reachMask, Array.AsReadOnly(values));
    }

    private static ViewBrainTurn Turn(Gp16Case what, Gp16Reach reach, int season, ViewCell[] frame)
    {
        // What the neighbours showed in the season before. Channel 3 is a delivered zero from all of them.
        var shown = new Dictionary<(int, int), float[]>
        {
            [(0, 49)] = new[] { .9f, -.5f, 0f, .25f }, [(0, 51)] = new[] { .9f, .0004f, 0f, -.25f }, [(1, 51)] = new[] { .9f, -.00001f, 0f, -.999f }
        };
        var sources = new ViewSource[9];
        for (int dy = -1, place = 0; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                shown.TryGetValue((OriginX + dx, OriginY + dy), out float[]? values);
                sources[place++] = Source(OriginX + dx, OriginY + dy, frame, 15, values!);
            }
        var offset = Offset(reach);
        int distance = Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y));
        sources[ViewGp16Turn.Distant] = Source(OriginX + offset.X, OriginY + offset.Y, frame, distance <= 4 ? 3 : 1,
            reach == Gp16Reach.Empty ? null! : new[] { .75f, 0f, .5f, -.5f });

        var received = new float[8];
        for (int c = 0; c < 4; c++)
        {
            float sum = 0f;
            for (int place = 0; place < 8; place++) if (sources[place].Delivered(c)) sum = (float)(sum + sources[place].Values[c]);
            received[c] = (float)(sum / 8f);
            if (sources[ViewGp16Turn.Distant].Delivered(c)) received[4 + c] = sources[ViewGp16Turn.Distant].Values[c];
        }

        var n = new float[264];
        for (int i = 1; i < 8; i++)
            for (int column = 0; column < 33; column++)
                // Small action parts in the other rows, so that row 1 alone decides what signals change.
                n[i * 33 + column] = column >= 25 ? ((i * 3 + column) % 5 - 2) / 1024f : ((i * 37 + column * 13) % 33 - 16) / 64f;
        n[4] = 1f; n[21] = .5f; n[22] = -.5f; n[24] = 1f; n[25 + Chosen] = 1f;

        var w = new float[224];
        for (int slot = 0; slot < 8; slot++)
        {
            for (int k = 0; k < 24; k++) w[slot * 28 + k] = ((slot * 7 + k) % 5 - 2) / 1024f;
            w[slot * 28 + 24] = (slot % 3 - 1) / 4f; w[slot * 28 + 25] = (slot % 4 - 2) / 4f;
            w[slot * 28 + 26] = slot == Unsignalled ? .25f : slot == Chosen ? what == Gp16Case.Same ? .75f : .125f : -.25f;
            w[slot * 28 + 27] = .0625f;
        }
        bool possible = what != Gp16Case.NoAction, mayAct = what != Gp16Case.Aging;
        var sensors = new float[128];
        for (int slot = 0; slot < 8; slot++)
        {
            float[] own = { .8f, .5f, .3f, .125f };
            own.CopyTo(sensors, slot * 16);
            sensors[slot * 16 + 4] = possible && slot != 6 ? 1f : 0f;
            sensors[slot * 16 + 5] = 1f;
        }
        var before = Enumerable.Range(0, 8).Select(slot => (slot % 3 - 1) / 8f).ToArray();
        var old = Enumerable.Range(0, 8).Select(i => (i % 5 - 2) / 16f).ToArray();
        var learned = Enumerable.Range(0, 8).Select(slot => (slot - 4) / 256f).ToArray();

        float[] inferred = Inference(n, sensors, received, old);
        float[] sent = Sending(n, inferred);
        bool decided = possible && mayAct;
        (float[] After, int Slot) acted = decided ? Actions(w, sensors, before, learned, n, inferred) : (before.ToArray(), -1);
        int muted = decided ? Actions(w, sensors, before, learned, n, Inference(n, sensors, new float[8], old)).Slot : -1;
        int lights = 0;
        if (decided)
            for (int light = 0; light < 2; light++)
            {
                float sum = 0f;
                for (int slot = 0; slot < 8; slot++) sum = (float)(sum + (float)(acted.After[slot] * w[slot * 28 + 24 + light]));
                if (sum > 0f) lights |= 1 << light;
            }

        string[] names = { "Gather", "Gather", "Eat", "Move", "Reproduce", "Gather", "Heal", "Move" };
        var genes = Enumerable.Range(0, 8).Select(slot =>
        {
            bool east = slot == Chosen || slot == 7;
            return new ViewBrainGene(slot, names[slot], east ? "MiddleRight" : "Self", slot + 1, east ? OriginX + 1 : OriginX, OriginY, true,
                east ? null : FollowedId, possible && slot != 6);
        }).ToArray();
        var around = new ViewLight[9];
        for (int place = 0, neighbour = 0; place < 9; place++)
        {
            if (place == 4) { around[place] = new ViewLight(OriginX, OriginY, ViewPlace.Self, FollowedId, 1); continue; }
            ViewSource source = sources[neighbour++];
            around[place] = new ViewLight(source.X, source.Y, source.Place, source.OrganismId, source.Place == ViewPlace.Neighbour ? neighbour % 4 : 0);
        }
        bool survived = what != Gp16Case.Died;
        ViewBrainOutcome outcome = acted.Slot < 0 ? null! : new ViewBrainOutcome(survived ? "committed" : "actor.removed", survived, false, survived,
            learned[acted.Slot], survived ? learned[acted.Slot] + 1 / 64f : learned[acted.Slot]);
        ViewTurnKind kind = what == Gp16Case.Aging ? ViewTurnKind.Aging : possible ? ViewTurnKind.Decision : ViewTurnKind.NoEligibleGene;
        return new ViewBrainTurn(season, kind, OriginX, OriginY, survived, Array.AsReadOnly(genes), Array.AsReadOnly(w), Array.AsReadOnly(sensors),
            Array.AsReadOnly(before), Array.AsReadOnly(learned), Array.AsReadOnly(acted.After), acted.Slot, lights, Array.AsReadOnly(around), outcome)
        {
            Gp16 = new ViewGp16Turn(mayAct, Array.AsReadOnly(n), Array.AsReadOnly(old), Array.AsReadOnly(received), Array.AsReadOnly(inferred),
                Array.AsReadOnly(sent), muted, Array.AsReadOnly(sources)) { Published = survived ? Array.AsReadOnly(sent.ToArray()) : null! }
        };
    }
}

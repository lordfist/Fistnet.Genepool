using System.Reflection;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using static Fistnet.Genepool.Tests.Gp16Tests;

namespace Fistnet.Genepool.Tests;

// The survival numbers and the Realism preset. What a number does is worked out here from its description and compared with a
// real season. The values of Realism itself are read from Realism.Create, never written here: they may be calibrated again.
// Whether such a world is sustainable is a question for long runs, not for these tests.
internal static class RealismTests
{
    // Smallest, largest and classic value of every number.
    private static readonly (string Name, int Low, int High, int Classic)[] Numbers =
    {
        (nameof(SurvivalRules.UpkeepPerRound), 1, 10, 1), (nameof(SurvivalRules.StarvationDamage), 1, 10, 1), (nameof(SurvivalRules.GatherAmount), 1, 10, 3),
        (nameof(SurvivalRules.BirthCost), 1, 10, 2), (nameof(SurvivalRules.AttackDamage), 1, 20, 11), (nameof(SurvivalRules.HealCost), 1, 10, 1),
        (nameof(SurvivalRules.HealHealth), 1, 20, 10), (nameof(SurvivalRules.HealAgeReduction), 0, 10, 5), (nameof(SurvivalRules.MutateHealth), 0, 10, 2),
        (nameof(SurvivalRules.MutateAgeReduction), 0, 10, 2), (nameof(SurvivalRules.EatAgeReduction), 0, 10, 1), (nameof(SurvivalRules.InfectCost), 1, 10, 1)
    };

    // Every number differs from the classic one. Chosen for the tests, not a proposal for a world.
    private static readonly SurvivalRules Mixed = new()
    {
        UpkeepPerRound = 2, StarvationDamage = 3, GatherAmount = 4, BirthCost = 3, AttackDamage = 7, HealCost = 2,
        HealHealth = 5, HealAgeReduction = 1, MutateHealth = 1, MutateAgeReduction = 0, EatAgeReduction = 0, InfectCost = 3
    };

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("realism: twelve numbers with their limits, classic by default, refused before a world changes", "realism", Contract);
        yield return new("realism: each number changes its own action and no other, and draws no random numbers", "realism", Actions);
        yield return new("realism: hunger kills in the season that upkeep and starvation give", "realism", Hunger);
        yield return new("realism: healing, infecting and birth need their full price and take it once", "realism", Prices);
        yield return new("realism: no strength of healing kills by overweight or passes the health limit", "realism", HealingLimit);
        yield return new("realism: without food and without free gains a world dies out, a classic one lives on by mutation", "realism", NoFreeLife);
        yield return new("realism: worlds with other numbers repeat, one by one or in parallel cell phases", "realism", Repeatable);
        yield return new("realism: GP8 and GP16 keep their contract with other numbers", "realism", Brains);
        yield return new("realism: the recorded state names the numbers only when one is not classic", "realism", Recorded);
        yield return new("realism: the Realism world changes numbers only, and bare options stay classic", "realism", NumbersOnly);
        yield return new("realism: the preset gives the Realism world, the older presets give classic numbers", "realism", Presets);
        yield return new("realism: a draft carries every number, one at a time, and refuses values outside the limits", "realism", Draft);
        yield return new("realism: a dialog opens on Realism only for exactly that world", "realism", Opening);
        yield return new("realism: a restart keeps every number", "realism", Restart);
    }

    private static SurvivalRules With(SurvivalRules rules, string name, int value)
    {
        SurvivalRules changed = rules with { };
        typeof(SurvivalRules).GetProperty(name).SetValue(changed, value);
        return changed;
    }
    private static int Value(SurvivalRules rules, string name) => (int)typeof(SurvivalRules).GetProperty(name).GetValue(rules);

    private static SimulationRunOptions World(SurvivalRules rules, int percent, LearningPolicy learning = LearningPolicy.RepairedLegacy,
        SimulationMode mode = SimulationMode.DeterministicReference, CellExecutionMode cells = CellExecutionMode.Automatic) => new()
    { Mode = mode, Seed = 29, InitialPopulationPercent = percent, CellExecution = cells, Policy = new SimulationPolicy { Learning = learning, Survival = rules } };

    private static bool Refused(Action action)
    {
        try { action(); return false; } catch (ArgumentException) { return true; }
    }

    #region Rules.

    private static void Contract()
    {
        var classic = new SurvivalRules();
        string[] names = typeof(SurvivalRules).GetProperties().Select(p => p.Name).ToArray();
        Check.True(names.ToHashSet().SetEquals(Numbers.Select(n => n.Name)), "Another set of numbers: " + string.Join(" ", names));
        Check.Equal(classic, new SimulationRunOptions().Policy.Survival, "Survival numbers of bare options");
        foreach (var (name, low, high, value) in Numbers)
        {
            Check.Equal(value, Value(classic, name), "Classic " + name);
            foreach (int wanted in new[] { low, value, high }) new SimulationPolicy { Survival = With(classic, name, wanted) }.Validate();
            foreach (int wanted in new[] { int.MinValue, -1, low - 1, high + 1, int.MaxValue })
                Check.True(Refused(new SimulationPolicy { Survival = With(classic, name, wanted) }.Validate), $"{name} = {wanted} was accepted");
        }

        Board.Reset(World(Mixed, 5));
        var before = (Describe(), Board.RunOptions);
        string Describe() => $"{Gp16LegacyTests.PlainState()} {Common.RandomSource.State} {Common.OrganismIdentityCounter}";
        foreach (SurvivalRules bad in new[] { null, With(classic, nameof(SurvivalRules.BirthCost), 0) })
            Check.True(Refused(() => Board.Reset(World(bad, 5))), "The board accepted invalid numbers");
        Check.Equal(before, (Describe(), Board.RunOptions), "A refused start changed the world");
        Check.Equal(Mixed, Common.Policy.Survival, "A refused start changed the rules");
    }

    // One organism acts in a real season beside an idle one. Its eight genes are alike, so the action is certain; every random
    // number is 0. Both are 20 rounds old.
    private static (FixtureOrganism Me, FixtureOrganism Other) Play(SimulationPolicy policy, DnaTypes act, TargetTypes target,
        int food = 10, int health = 20, int otherHealth = 30, int cellFood = 10, bool kin = false, bool aging = false)
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, RandomSource = new ScriptedRandomSource(), InitialCellFood = cellFood, Policy = policy }, (_, _) => null);
        FixtureOrganism me = Stand(10, act, target, health, food, 20), other = Stand(11, DnaTypes.Move, TargetTypes.Self, otherHealth, 5, 20);
        Check.Property(other, "DnaCode", me.DnaCode + (kin ? 0 : 1));
        if (aging) typeof(Organism).GetField("currentSequenceIndex", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(me, (byte)8);
        Board.ExecuteSingleSeason(false);
        return (me, other);
    }

    private static FixtureOrganism Stand(int x, DnaTypes act, TargetTypes target, int health, int food, int age)
    {
        var organism = new FixtureOrganism();
        organism.SetState(health, food, age);
        organism.SetGenes((me, slot) => Gene(me, slot, (act, target)));
        organism.Brain.SynchronizeGenes();
        Board.BoardElement[x, 10].AddOccupant(organism);
        return organism;
    }

    private static string Body(int food, int health, int age) => $"food {food}, health {health}, age {age}";
    private static string Body(Organism one) => Body(one.FoodBalance, one.Health, one.Age);
    private static string Did(int spent = 0, int gathered = 0, int healed = 0, int damage = 0, int taken = 0) => $"; spent {spent}, gathered {gathered}, healed {healed}, damage {damage}, taken {taken}; ";
    private static string Did(Organism one)
    {
        ActionOutcome o = one.LastOutcome ?? throw new InvalidOperationException("The organism did not act");
        return Did(o.FoodSpent, o.FoodGathered, o.Healing, o.Damage, o.FoodTransferred);
    }

    /// <summary>Every place where a number counts: what the description gives, what the season gave, and its random draws.</summary>
    private static IEnumerable<(string What, string Expected, string Seen, long Draws)> Seasons(SurvivalRules r)
    {
        var policy = new SimulationPolicy { Survival = r };
        (string, string, string, long) Row(string what, string expected, string seen) => (what, expected, seen, Common.RandomSource.DrawCount);
        string Cell() => "cell " + Board.BoardElement[10, 10].FoodRemaining;

        var (me, other) = Play(policy, DnaTypes.Move, TargetTypes.Self, aging: true);
        yield return Row("aging with reserves", Body(10 - r.UpkeepPerRound, 20, 21), Body(me));
        (me, other) = Play(policy, DnaTypes.Move, TargetTypes.Self, food: 0, health: 49, aging: true);
        yield return Row("aging without reserves", Body(0, 49 - r.UpkeepPerRound * r.StarvationDamage, 21), Body(me));

        (me, other) = Play(policy, DnaTypes.Eat, TargetTypes.Self);
        yield return Row("eating", Body(9, 21, 20 - r.EatAgeReduction) + Did(spent: 1, healed: 1), Body(me) + Did(me));
        (me, other) = Play(policy, DnaTypes.Evolve, TargetTypes.Self, health: 10);
        yield return Row("mutating at the initial health", Body(10, 10 + r.MutateHealth, 20 - r.MutateAgeReduction) + Did(healed: r.MutateHealth), Body(me) + Did(me));
        (me, other) = Play(policy, DnaTypes.Evolve, TargetTypes.Self, health: 11);
        yield return Row("mutating above the initial health", Body(10, 11, 20 - r.MutateAgeReduction) + Did(), Body(me) + Did(me));

        foreach (var (carried, inCell) in new[] { (0, 10), (0, 2), (9, 10) }) // free, little food in the cell, nearly full
        {
            int taken = Math.Min(r.GatherAmount, Math.Min(inCell, 10 - carried));
            (me, other) = Play(policy, DnaTypes.GenerateFood, TargetTypes.Self, food: carried, cellFood: inCell);
            yield return Row($"gathering with {carried} carried and {inCell} in the cell", Body(carried + taken, 20, 20) + Did(gathered: taken) + $"cell {inCell - taken}", Body(me) + Did(me) + Cell());
        }

        (me, other) = Play(policy, DnaTypes.Heal, TargetTypes.MiddleRight, otherHealth: 20, kin: true);
        yield return Row("healing", Body(10 - r.HealCost, 20, 20) + Did(spent: r.HealCost, healed: r.HealHealth) + Body(5, 20 + r.HealHealth, 20 - r.HealAgeReduction), Body(me) + Did(me) + Body(other));
        (me, other) = Play(policy, DnaTypes.Kill, TargetTypes.MiddleRight);
        yield return Row("attacking", Body(10, 20, 20) + Did(damage: r.AttackDamage) + Body(5, 30 - r.AttackDamage, 20), Body(me) + Did(me) + Body(other));
        // The price and the prey of an attack for reserves are older settings and stay as they were: 1 paid, 5 taken.
        (me, other) = Play(new SimulationPolicy { Survival = r, Attack = AttackPolicy.ReserveTransfer }, DnaTypes.Kill, TargetTypes.MiddleRight, food: 5, otherHealth: 1);
        yield return Row("killing for reserves", Body(9, 20, 20) + Did(spent: 1, damage: 1, taken: 5), Body(me) + Did(me));
        (me, other) = Play(policy, DnaTypes.Infect, TargetTypes.MiddleRight);
        yield return Row("infecting", Body(10 - r.InfectCost, 20, 20) + Did(spent: r.InfectCost) + 1, Body(me) + Did(me) + me.LastOutcome.Mutations);

        (me, other) = Play(policy, DnaTypes.CombineDna, TargetTypes.Self);
        FixtureOrganism parent = me, idle = other;
        yield return Row("giving birth", Body(10 - r.BirthCost, 20, 20) + Did(spent: r.BirthCost) + Body(r.BirthCost, 10, 0),
            Body(me) + Did(me) + string.Join(" and ", Gp16Audit.Everyone().Where(o => o != parent && o != idle).Select(Body)));
    }

    private static void Actions()
    {
        var classic = new SurvivalRules();
        long[] draws = Seasons(classic).Select(row => row.Draws).ToArray();
        var sets = new List<(string Name, SurvivalRules Rules)> { ("Classic", classic), ("Mixed", Mixed), ("Realism", Realism.Create(1).Policy.Survival) };
        foreach (var (name, low, high, _) in Numbers) foreach (int value in new[] { low, high }) sets.Add(($"{name} = {value}", With(classic, name, value)));
        foreach (var (name, rules) in sets)
        {
            int row = 0;
            foreach (var (what, expected, seen, drawn) in Seasons(rules))
            {
                Check.True(expected == seen, $"{name}, {what}: expected {expected}, seen {seen}");
                Check.Equal(draws[row++], drawn, $"{name}, {what}: random draws");
            }
        }
    }

    // An idle organism, followed through every season of its life. Initially 5 reserves and 10 health; every ninth turn it ages.
    private static void Hunger()
    {
        foreach (var (upkeep, damage, last) in new[] { (1, 1, 135), (2, 2, 45), (2, 5, 36), (3, 1, 45), (1, 10, 54), (10, 1, 18) })
        {
            string where = $"Upkeep {upkeep}, starvation {damage}";
            Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, RandomSource = new ScriptedRandomSource(),
                Policy = new SimulationPolicy { Survival = new SurvivalRules { UpkeepPerRound = upkeep, StarvationDamage = damage } } }, (_, _) => null);
            FixtureOrganism one = Stand(10, DnaTypes.Move, TargetTypes.Self, 10, 5, 0);
            int food = 5, health = 10;
            for (int season = 1; season <= last; season++)
            {
                Board.ExecuteSingleSeason(false);
                if (season % 9 == 0 && (food -= upkeep) < 0) { health += food * damage; food = 0; }
                Check.Equal(Body(food, health, season / 9), Body(one), $"{where}, season {season}");
                Check.Equal(season < last ? 1 : 0, Board.BoardOrganismCount, $"{where}, alive after season {season}");
            }
        }
    }

    private static void Prices()
    {
        foreach (var (name, act, target) in new[] { (nameof(SurvivalRules.HealCost), DnaTypes.Heal, TargetTypes.MiddleRight),
            (nameof(SurvivalRules.InfectCost), DnaTypes.Infect, TargetTypes.MiddleRight), (nameof(SurvivalRules.BirthCost), DnaTypes.CombineDna, TargetTypes.Self) })
            foreach (int price in new[] { 1, 4, 10 })
                foreach (int food in new[] { price - 1, price })
                {
                    string where = $"{name} {price} with {food} reserves";
                    var (me, _) = Play(new SimulationPolicy { Survival = With(new SurvivalRules(), name, price) }, act, target, food: food, otherHealth: 20, kin: act == DnaTypes.Heal);
                    bool enough = food == price;
                    Check.Equal((enough, enough ? price : 0), (me.LastOutcome?.Committed == true, me.LastOutcome?.FoodSpent ?? 0), where + ": acted and spent");
                    Check.Equal(enough ? 0 : food, me.FoodBalance, where + ": what is left");
                    Check.Equal(act == DnaTypes.CombineDna && enough ? 3 : 2, Board.BoardOrganismCount, where + ": organisms");
                }
    }

    private static void HealingLimit()
    {
        foreach (int strength in new[] { 1, 10, 20 })
        {
            var rules = new SurvivalRules { HealHealth = strength };
            // Without a health limit 50 is death by overweight, so 49 is the most that healing may reach.
            foreach (var (policy, health, healed) in new[]
            {
                (new SimulationPolicy { Survival = rules }, 49 - strength, 49), (new SimulationPolicy { Survival = rules }, 50 - strength, 50 - strength),
                (new SimulationPolicy { Survival = rules, Health = HealthPolicy.Capped, MaximumHealth = 30 }, 29, 30), (new SimulationPolicy { Survival = rules, Health = HealthPolicy.Capped, MaximumHealth = 30 }, 30, 30)
            })
            {
                var (me, other) = Play(policy, DnaTypes.Heal, TargetTypes.MiddleRight, otherHealth: health, kin: true);
                string where = $"Healing by {strength} at {health}, {policy.Health}";
                Check.Equal((healed, healed == health ? 10 : 9), (other.Health, me.FoodBalance), where);
                Check.True(!other.IsDead, where + " killed");
            }
        }
    }

    #endregion Rules.

    #region Worlds.

    // The numbers here belong to this test: healing is worth no more than the food it costs, and nobody gets younger.
    private static void NoFreeLife()
    {
        int Alive(SurvivalRules rules, int seasons)
        {
            Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 30, InitialCellFood = 0, FoodRegrowthPerAge = 0,
                Policy = new SimulationPolicy { Survival = rules } });
            Check.True(Board.BoardOrganismCount > 2500, "Too few founders");
            while (Board.Season < seasons && Board.BoardOrganismCount > 0) Board.ExecuteSingleSeason(false);
            return Board.BoardOrganismCount;
        }
        var strict = new SurvivalRules { UpkeepPerRound = 2, StarvationDamage = 2, HealHealth = 2, HealAgeReduction = 0, MutateHealth = 0, MutateAgeReduction = 0, EatAgeReduction = 0 };
        Check.Equal(0, Alive(strict, 512), "Organisms living without any food");
        Check.True(Alive(new SurvivalRules(), 200) > 0, "The classic world died out: mutation no longer replaces food there");
    }

    private static void Repeatable()
    {
        foreach (LearningPolicy learning in new[] { LearningPolicy.RepairedLegacy, LearningPolicy.Gp16 })
        {
            string Run(SurvivalRules rules, SimulationMode mode, CellExecutionMode cells)
            {
                Board.Reset(World(rules, 40, learning, mode, cells));
                for (int season = 0; season < 24; season++) Board.ExecuteSingleSeason(false);
                return learning == LearningPolicy.Gp16 ? Describe() : $"{Gp16LegacyTests.PlainState()} {Common.RandomSource.DrawCount}";
            }
            string reference = Run(Mixed, SimulationMode.DeterministicReference, CellExecutionMode.Automatic);
            Check.Equal(reference, Run(Mixed, SimulationMode.DeterministicReference, CellExecutionMode.Automatic), $"{learning}: the same world again");
            Check.True(reference != Run(new SurvivalRules(), SimulationMode.DeterministicReference, CellExecutionMode.Automatic), $"{learning}: other numbers changed nothing");
            Check.Equal(Run(Mixed, SimulationMode.Production, CellExecutionMode.Serial), Run(Mixed, SimulationMode.Production, CellExecutionMode.BoundedParallel), $"{learning}: parallel cell phases");
        }
    }

    private static void Brains()
    {
        Board.Reset(World(Mixed, 30, LearningPolicy.Gp8));
        var plain = new Gp8Audit();
        for (int season = 0; season < 16; season++) plain.Season();
        Board.Reset(World(Mixed, 30, LearningPolicy.Gp16));
        var inference = new Gp16Audit();
        for (int season = 0; season < 16; season++) inference.Season();
        Check.True(plain.Births > 0 && plain.Removed > 0 && inference.Births > 0 && inference.Removed > 0, "The audited worlds showed no births or no deaths");
    }

    private static void Recorded()
    {
        SimulationSnapshot Record(SimulationPolicy policy)
        {
            Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, Policy = policy }, (_, _) => null);
            return SimulationSnapshot.Capture();
        }
        SimulationSnapshot bare = Record(new SimulationPolicy());
        SurvivalRules same = Mixed;
        foreach (var (name, _, _, value) in Numbers) same = With(same, name, value);
        Check.Equal(bare.Sha256, Record(new SimulationPolicy { Survival = same }).Sha256, "Classic numbers, each set by hand");
        Check.True(!bare.Json.Contains("Survival") && !Numbers.Any(n => bare.Json.Contains(n.Name)), "The classic state names the new numbers");
        var states = new HashSet<string> { bare.Sha256 };
        foreach (var (name, _, high, _) in Numbers)
        {
            SimulationSnapshot changed = Record(new SimulationPolicy { Survival = With(same, name, high) });
            Check.True(changed.Json.Contains(name) && states.Add(changed.Sha256), $"The recorded state does not tell {name} = {high} apart");
        }
    }

    #endregion Worlds.

    #region Preset and settings.

    /// <summary>Compares everything that makes a world, also settings that are added later. The way of execution is not part of it.</summary>
    private static void Same(SimulationRunOptions expected, SimulationRunOptions actual, string what)
    {
        foreach (PropertyInfo p in typeof(SimulationRunOptions).GetProperties().Where(p => p.Name is not ("Policy" or "RandomSource" or "Mode" or "CellExecution")))
            Check.Equal(p.GetValue(expected), p.GetValue(actual), $"{what}, {p.Name}:");
        foreach (PropertyInfo p in typeof(SimulationPolicy).GetProperties())
            Check.Equal(p.GetValue(expected.Policy), p.GetValue(actual.Policy), $"{what}, {p.Name}:");
    }

    private static SimulationRunOptions Custom() => new()
    {
        Mode = SimulationMode.DeterministicReference, CellExecution = CellExecutionMode.Serial, Seed = -31, InitialPopulationPercent = 7, InitialCellFood = 6,
        FoodRegrowthPerAge = 2, InitialOrganismFood = 4, FounderRepertoire = FounderRepertoire.GatherAndReproduce,
        Policy = new SimulationPolicy { Learning = LearningPolicy.Gp16, Health = HealthPolicy.Capped, Attack = AttackPolicy.ReserveTransfer, SameSpeciesOnly = true, CheckSpecies = true,
            MaximumHealth = 33, AttackCost = 2, AttackFoodLimit = 7, ExternalContextLimit = 17, ExplorationPercent = 23, Survival = Mixed }
    };

    private static void NumbersOnly()
    {
        SimulationRunOptions bare = new() { Seed = 5 }, realism = Realism.Create(5);
        realism.Validate();
        Check.Equal(5, realism.Seed, "Seed"); Check.Equal(-6, Realism.Create(-6).Seed, "Seed");
        Same(realism, Realism.Create(5), "Asked twice");
        Check.True(realism.Policy.Survival != new SurvivalRules(), "Realism has the classic survival numbers");
        string Rules(SimulationRunOptions o) => $"{o.Mode} {o.CellExecution} {o.FounderRepertoire} {o.Policy.Learning} {o.Policy.Health} {o.Policy.Attack} {o.Policy.SameSpeciesOnly} {o.Policy.CheckSpecies}";
        Check.Equal(Rules(bare), Rules(realism), "Realism changes a rule and not only numbers:");
        Check.Equal((10, 3, 1, 5), (bare.InitialPopulationPercent, bare.InitialCellFood, bare.FoodRegrowthPerAge, bare.InitialOrganismFood), "Bare options");
        Check.Equal((50, 1, 5), (bare.Policy.MaximumHealth, bare.Policy.AttackCost, bare.Policy.AttackFoodLimit), "Bare policy");
    }

    private static void Presets()
    {
        Check.Equal(7, SimulationSettings.RealismPreset, "Number of the preset");
        var draft = new SimulationSettings(Custom());
        for (int preset = 1; preset < SimulationSettings.PresetNames.Count; preset++)
        {
            // Nothing of the current world or of earlier edits may stay.
            draft.Survival = Mixed; draft.MaximumHealth = 77; draft.AttackCost = 9; draft.AttackFoodLimit = 9; draft.RandomSeed = false;
            draft.ApplyPreset(preset);
            SimulationRunOptions made = draft.CreateOptions(234);
            Check.Equal((234, SimulationMode.DeterministicReference, CellExecutionMode.Serial), (made.Seed, made.Mode, made.CellExecution), $"Preset {preset}: seed and execution");
            if (preset == SimulationSettings.RealismPreset) { Same(Realism.Create(234), made, "The Realism preset"); continue; }
            Check.Equal(new SurvivalRules(), made.Policy.Survival, $"Preset {preset}");
            Check.Equal((50, 1, 5), (made.Policy.MaximumHealth, made.Policy.AttackCost, made.Policy.AttackFoodLimit), $"Preset {preset}: older numbers");
        }
        draft.ApplyPreset(0); draft.RandomSeed = false;
        Same(Custom(), draft.CreateOptions(234), "Back to the current settings");
    }

    private static void Draft()
    {
        SimulationRunOptions current = Custom();
        var draft = new SimulationSettings(current) { RandomSeed = false };
        Same(current, draft.CreateOptions(1), "An untouched draft");
        foreach (var (name, low, high, _) in Numbers)
        {
            foreach (int value in new[] { low, high })
            {
                draft.Survival = With(Mixed, name, value);
                Check.Equal(With(Mixed, name, value), draft.CreateOptions(1).Policy.Survival, $"{name} = {value}");
            }
            foreach (int value in new[] { low - 1, high + 1 })
            {
                draft.Survival = With(Mixed, name, value);
                Check.True(Refused(() => draft.CreateOptions(1)), $"The draft accepted {name} = {value}");
            }
        }
        draft.Survival = null; Check.True(Refused(() => draft.CreateOptions(1)), "The draft accepted no survival numbers");
        draft.Survival = Mixed; draft.MaximumHealth = 21; draft.AttackCost = 3; draft.AttackFoodLimit = 8;
        SimulationPolicy made = draft.CreateOptions(1).Policy;
        Check.Equal((21, 3, 8, Mixed), (made.MaximumHealth, made.AttackCost, made.AttackFoodLimit, made.Survival), "The three older numbers");
        draft.MaximumHealth = 0; Check.True(Refused(() => draft.CreateOptions(1)), "The draft accepted a maximum health of 0");
        Same(Custom(), current, "Editing a draft changed the current settings");
    }

    private static void Opening()
    {
        var draft = new SimulationSettings(Realism.Create(5));
        Check.Equal((SimulationSettings.RealismPreset, false), (draft.Preset, draft.IsChanged), "Opened in a Realism world");
        SurvivalRules own = draft.Survival;
        SimulationRunOptions world = Realism.Create(5);
        // The same world written out by hand, with other survival numbers.
        SimulationRunOptions Near(SurvivalRules rules) => new()
        {
            Seed = 6, Mode = SimulationMode.DeterministicReference, InitialPopulationPercent = world.InitialPopulationPercent, InitialCellFood = world.InitialCellFood,
            FoodRegrowthPerAge = world.FoodRegrowthPerAge, InitialOrganismFood = world.InitialOrganismFood,
            Policy = new SimulationPolicy { MaximumHealth = world.Policy.MaximumHealth, AttackCost = world.Policy.AttackCost, AttackFoodLimit = world.Policy.AttackFoodLimit, Survival = rules }
        };
        Check.Equal(SimulationSettings.RealismPreset, new SimulationSettings(Near(own with { })).Preset, "The same world with another seed and mode, preset");
        foreach (var (name, low, high, _) in Numbers)
        {
            SurvivalRules other = With(own, name, Value(own, name) == low ? high : low);
            draft.Survival = other; Check.True(draft.IsChanged, $"A changed {name} still counts as the preset");
            draft.Survival = own; Check.True(!draft.IsChanged, $"{name} set back still counts as changed");
            Check.Equal(0, new SimulationSettings(Near(other)).Preset, $"A world with another {name} opens under its own settings, preset");
        }
        foreach (SimulationRunOptions other in new[] { null, new SimulationRunOptions(), Custom() })
            Check.Equal(0, new SimulationSettings(other).Preset, "Another world opens under its own settings, preset");
    }

    private static void Restart()
    {
        foreach (SimulationRunOptions world in new[] { Custom(), Realism.Create(-31) })
        {
            using var runner = new SimulationRunner(world);
            runner.Ready.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            ViewFrame Wait(long command)
            {
                Check.True(SpinWait.SpinUntil(() => runner.LatestFrame.AcknowledgedCommand >= command && runner.LatestFrame.Status == "Paused", 20000), "The worker did not finish");
                return runner.LatestFrame;
            }
            ViewFrame first = Wait(runner.Step());
            Same(world, first.Options, "The options of a running world");
            ViewFrame again = Wait(runner.Reset(first.Options));
            Check.Equal((first.RunId + 1, 0), (again.RunId, again.Season), "The restart");
            Same(world, again.Options, "The options after a restart");
            Check.Equal(world.Policy.Survival, Common.Policy.Survival, "The rules after a restart");
            runner.StopAsync().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
    }

    #endregion Preset and settings.
}

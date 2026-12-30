using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>A number in the rules of a world that the settings window offers: its range, its meaning and where it is kept.</summary>
public sealed record SurvivalNumber(string Name, string Label, int Minimum, int Maximum, string Unit, string Meaning,
    Func<SimulationPolicy, int> Read, Action<SimulationSettings, int> Write)
{
    /// <summary>The choice in the settings window without which this number does nothing. Null: every world uses it.</summary>
    public string? Needs { get; init; }
    public Func<HealthPolicy, AttackPolicy, bool> Applies { get; init; } = (_, _) => true;

    public static IReadOnlyList<SurvivalNumber> All { get; } = new SurvivalNumber[]
    {
        Rule("UpkeepPerRound", "Upkeep per 9 seasons", 1, 10, "food", "Reserves every organism uses up in each ninth season, when it ages instead of acting.",
            rules => rules.UpkeepPerRound, (rules, value) => rules with { UpkeepPerRound = value }),
        Rule("StarvationDamage", "Hunger damage", 1, 10, "health", "Health lost for each reserve that is missing when upkeep is due.",
            rules => rules.StarvationDamage, (rules, value) => rules with { StarvationDamage = value }),
        Rule("GatherAmount", "Gathered food", 1, 10, "food", "The most one Gather action takes from the target's cell.",
            rules => rules.GatherAmount, (rules, value) => rules with { GatherAmount = value }),
        Rule("BirthCost", "Birth cost", 1, 10, "food", "Reserves a parent hands to its child. The child starts with them.",
            rules => rules.BirthCost, (rules, value) => rules with { BirthCost = value }),
        Rule("AttackDamage", "Attack damage", 1, 20, "health", $"Health one attack takes. Founders and children start with {Organism.INITAL_HEALTH}.",
            rules => rules.AttackDamage, (rules, value) => rules with { AttackDamage = value }),
        new("AttackCost", "Attack cost", 0, 10, "food", "Reserves the attacker pays for one attack.", policy => policy.AttackCost, (draft, value) => draft.AttackCost = value)
            { Needs = "Actual reserve transfer", Applies = (_, attack) => attack == AttackPolicy.ReserveTransfer },
        new("AttackFoodLimit", "Food from a kill", 0, 10, "food", "The most an attacker takes over from the reserves of an organism it kills.", policy => policy.AttackFoodLimit, (draft, value) => draft.AttackFoodLimit = value)
            { Needs = "Actual reserve transfer", Applies = (_, attack) => attack == AttackPolicy.ReserveTransfer },
        Rule("HealCost", "Heal cost", 1, 10, "food", "Reserves the healer pays for one Heal action.",
            rules => rules.HealCost, (rules, value) => rules with { HealCost = value }),
        Rule("HealHealth", "Heal: health gained", 1, 20, "health", "Health one Heal action gives.",
            rules => rules.HealHealth, (rules, value) => rules with { HealHealth = value }),
        Rule("HealAgeReduction", "Heal: age removed", 0, 10, "", "How much younger one Heal action makes." + Aging,
            rules => rules.HealAgeReduction, (rules, value) => rules with { HealAgeReduction = value }),
        Rule("MutateHealth", "Mutate: health gained", 0, 10, "health", $"Health one Mutate action gives to an organism with {Organism.INITAL_HEALTH} health or less.",
            rules => rules.MutateHealth, (rules, value) => rules with { MutateHealth = value }),
        Rule("MutateAgeReduction", "Mutate: age removed", 0, 10, "", "How much younger one Mutate action makes." + Aging,
            rules => rules.MutateAgeReduction, (rules, value) => rules with { MutateAgeReduction = value }),
        Rule("EatAgeReduction", "Eat: age removed", 0, 10, "", "How much younger one Eat action makes." + Aging,
            rules => rules.EatAgeReduction, (rules, value) => rules with { EatAgeReduction = value }),
        Rule("InfectCost", "Infect cost", 1, 10, "food", "Reserves an organism pays when its Infect action takes hold.",
            rules => rules.InfectCost, (rules, value) => rules with { InfectCost = value }),
        new("MaximumHealth", "Maximum health", 1, 10000, "health", "Health does not rise above this.", policy => policy.MaximumHealth, (draft, value) => draft.MaximumHealth = value)
            { Needs = "Capped health", Applies = (health, _) => health == HealthPolicy.Capped }
    };
    private const string Aging = " Biological age rises by 1 every nine seasons.";

    /// <summary>"Realism", "classic" or "custom". Numbers that do nothing in this world do not count.</summary>
    public static string SetOf(SimulationPolicy policy) => Same(policy, Realism.Create(0).Policy) ? "Realism" : Same(policy, new SimulationPolicy()) ? "classic" : "custom";

    /// <summary>One line for each number of this world that is not classic.</summary>
    public static string Differences(SimulationPolicy policy)
    {
        var classic = new SimulationPolicy();
        string[] lines = Used(policy).Where(number => number.Read(policy) != number.Read(classic)).Select(number => $"{number.Label}: {number.Read(policy)} (classic {number.Read(classic)})").ToArray();
        return lines.Length == 0 ? "All survival numbers are classic." : "Survival numbers that are not classic:\n" + string.Join("\n", lines);
    }

    private static IEnumerable<SurvivalNumber> Used(SimulationPolicy policy) => All.Where(number => number.Applies(policy.Health, policy.Attack));
    private static bool Same(SimulationPolicy policy, SimulationPolicy other) => Used(policy).All(number => number.Read(policy) == number.Read(other));

    private static SurvivalNumber Rule(string name, string label, int minimum, int maximum, string unit, string meaning,
        Func<SurvivalRules, int> read, Func<SurvivalRules, int, SurvivalRules> write) =>
        new(name, label, minimum, maximum, unit, meaning, policy => read(policy.Survival), (draft, value) => draft.Survival = write(draft.Survival, value));
}

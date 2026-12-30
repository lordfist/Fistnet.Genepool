using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>
/// The world a viewer starts with, and the survival numbers in the settings window. What is expected comes from Realism.Create and
/// from the classic defaults, so new numbers there need no change here.
/// </summary>
public partial class VerificationRunner
{
    private async Task RealismChecks()
    {
        await RealismPresets();
        await RealismFields();
        await RealismUse();
        await RealismLayout();
        viewer!.QueueFree(); await Frames(2);
        await RealismWorld();
    }

    // ---- Tools. The numbers are read by their names, not through the list that the settings window uses. ----

    private static object RealismOwner(SimulationPolicy policy, string name) => typeof(SurvivalRules).GetProperty(name) == null ? policy : policy.Survival;
    private static int RealismValue(SimulationPolicy policy, string name) { object owner = RealismOwner(policy, name); return (int)owner.GetType().GetProperty(name)!.GetValue(owner)!; }
    private static void RealismSet(SimulationPolicy policy, string name, int value) { object owner = RealismOwner(policy, name); owner.GetType().GetProperty(name)!.SetValue(owner, value); }

    private static bool RealismAccepts(string name, int value)
    {
        var policy = new SimulationPolicy(); RealismSet(policy, name, value);
        try { policy.Validate(); return true; } catch (ArgumentException) { return false; }
    }

    private static readonly string[] RealismNames = typeof(SurvivalRules).GetProperties().Select(property => property.Name).Concat(new[] { "MaximumHealth", "AttackCost", "AttackFoodLimit" }).Order(StringComparer.Ordinal).ToArray();

    /// <summary>Everything that makes a world except its seed.</summary>
    private static string RealismText(SimulationRunOptions options)
    {
        SimulationPolicy policy = options.Policy;
        return $"density {options.InitialPopulationPercent}, food {options.InitialCellFood}, regrowth {options.FoodRegrowthPerAge}, reserves {options.InitialOrganismFood}, {options.FounderRepertoire}, {policy.Learning}, {policy.Health}, {policy.Attack}, " +
            $"species {policy.SameSpeciesOnly} {policy.CheckSpecies}, contexts {policy.ExternalContextLimit}, exploration {policy.ExplorationPercent}, " + string.Join(", ", RealismNames.Select(name => $"{name} {RealismValue(policy, name)}"));
    }

    /// <summary>A valid world that uses every survival number, each with a value that is neither the classic one nor the one of Realism.</summary>
    private static SimulationRunOptions RealismCustom()
    {
        var policy = new SimulationPolicy { Health = HealthPolicy.Capped, Attack = AttackPolicy.ReserveTransfer }; SimulationPolicy classic = new(), realism = Realism.Create(0).Policy;
        foreach (string name in RealismNames) RealismSet(policy, name, Enumerable.Range(0, 20).First(value => RealismAccepts(name, value) && value != RealismValue(classic, name) && value != RealismValue(realism, name)));
        return new SimulationRunOptions { Seed = 29, InitialPopulationPercent = 20, Policy = policy };
    }

    private static void RealismChoose(OptionButton box, int index) { box.Select(index); box.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index); }
    /// <summary>What a field shows for this value: the number, and its unit if it has one.</summary>
    private static string RealismShown(SpinBox box, double value) => box.Format.Length == 0 ? $"{value:0}" : box.Format.Replace("%d", $"{value:0}");
    private static bool RealismEdited(SettingsDialog settings) => settings.TemplateNote.Text.StartsWith("Edited");

    // ---- The settings window ----

    private async Task RealismPresets()
    {
        SettingsDialog settings = viewer!.Settings; var faults = new List<string>(); SimulationRunOptions custom = RealismCustom(), realism = Realism.Create(0);
        SimulationRunOptions[] worlds =
        {
            custom, new(), new() { Policy = new SimulationPolicy { Learning = LearningPolicy.BoundedExploratory } }, new() { Policy = new SimulationPolicy { Health = HealthPolicy.Capped } },
            new() { Policy = new SimulationPolicy { Attack = AttackPolicy.ReserveTransfer } }, new() { FounderRepertoire = FounderRepertoire.GatherAndReproduce }, new() { FoodRegrowthPerAge = 2 }, realism
        };
        Check("realism: the window offers the old templates and Realism, named as the default", settings.Preset.ItemCount == worlds.Length && settings.Preset.GetItemText(SimulationSettings.RealismPreset) is { } last && last.Contains("Realism") && last.Contains("default"),
            $"expected {worlds.Length} templates, found {string.Join(" · ", Enumerable.Range(0, settings.Preset.ItemCount).Select(settings.Preset.GetItemText))}");

        settings.Open(custom); await Frames(3);
        Gp16Equal(faults, "template of another world", 0, settings.Preset.Selected); Gp16Equal(faults, "numbers are folded at first", false, settings.Numbers.Values.Any(box => box.IsVisibleInTree()));
        foreach (int preset in new[] { 1, 2, 3, 4, 5, 6, SimulationSettings.RealismPreset, 0 })
        {
            RealismChoose(settings.Preset, preset); await Frames(2);
            Gp16Equal(faults, $"world of template {preset}", RealismText(worlds[preset]), RealismText(settings.ReadOptions(29))); Gp16Equal(faults, $"template {preset} is edited", false, RealismEdited(settings));
        }
        Check("realism: every template gives its own world, the old ones with classic numbers, and Current settings brings the open world back", faults.Count == 0, string.Join("; ", faults.Take(4)), false);

        faults.Clear(); settings.Hide(); await Frames(2); settings.Open(Realism.Create(-7)); await Frames(3);
        Gp16Equal(faults, "template of the Realism world", SimulationSettings.RealismPreset, settings.Preset.Selected); Gp16Equal(faults, "edited", false, RealismEdited(settings)); Gp16Equal(faults, "seed", -7, (int)settings.SeedValue.Value);
        settings.Density.Value = settings.Density.Value == 60 ? 61 : 60; await Frames(2); Gp16Equal(faults, "edited after another density", true, RealismEdited(settings));
        Gp16Equal(faults, "name after another density", SimulationSettings.RealismPreset, settings.Preset.Selected);
        RealismChoose(settings.Preset, 1); settings.ShowNumbers(true); await Frames(2); settings.Numbers["GatherAmount"].Value = RealismValue(custom.Policy, "GatherAmount"); await Frames(2);
        Gp16Says(faults, "text of the section", settings.NumbersToggle.Text, "1 not classic");
        settings.FindChild("DefaultsButton", true, false).EmitSignal(Button.SignalName.Pressed); await Frames(2);
        Gp16Equal(faults, "template after Restore defaults", SimulationSettings.RealismPreset, settings.Preset.Selected); Gp16Equal(faults, "world after Restore defaults", RealismText(realism), RealismText(settings.ReadOptions(29))); Gp16Equal(faults, "edited after Restore defaults", false, RealismEdited(settings));
        settings.ShowNumbers(false); settings.Hide(); await Frames(2);
        Check("realism: the window opens on Realism in a Realism world, says when the template was edited, and Restore defaults brings Realism back", faults.Count == 0, string.Join("; ", faults.Take(4)), false);

        faults.Clear(); var unused = new SimulationRunOptions(); RealismSet(unused.Policy, "MaximumHealth", 7);
        foreach (var (options, word) in new[] { (new SimulationRunOptions(), "classic"), (realism, "Realism"), (custom, "custom"), (unused, "classic") }) Gp16Says(faults, "line of settings", Main.Configuration(options), $" / {word} numbers");
        Check("realism: the line of settings names the set of numbers, without those that the world does not use", faults.Count == 0, string.Join("; ", faults), false);
    }

    private async Task RealismFields()
    {
        SettingsDialog settings = viewer!.Settings; var faults = new List<string>();
        Check("realism: a field for each survival number and for the three older numbers", RealismNames.SequenceEqual(settings.Numbers.Keys.Order(StringComparer.Ordinal)), $"expected {string.Join(" ", RealismNames)}, found {string.Join(" ", settings.Numbers.Keys)}");
        SimulationPolicy classic = new(), realism = Realism.Create(0).Policy;
        foreach (var (name, box) in settings.Numbers)
        {
            int low = (int)box.MinValue, high = (int)box.MaxValue, before = RealismValue(classic, name), now = RealismValue(realism, name);
            if (!RealismAccepts(name, low) || !RealismAccepts(name, high) || RealismAccepts(name, low - 1) || RealismAccepts(name, high + 1)) faults.Add($"{name}: the field allows {low} to {high}, the simulation does not allow exactly that");
            Gp16Says(faults, name + " label", box.GetParent().GetChild<Label>(box.GetIndex() - 1).Text, $"({low}–{high})");
            Gp16Says(faults, name + " tooltip", box.TooltipText, before == now ? $"Classic and Realism: {before}." : $"Classic {before}, Realism {now}.");
        }
        Check("realism: each field has the range that the simulation accepts and names the classic and the Realism value", faults.Count == 0, string.Join("; ", faults.Take(6)), false);

        faults.Clear(); SimulationRunOptions world = new() { Seed = 29, Policy = new SimulationPolicy { Health = HealthPolicy.Capped, Attack = AttackPolicy.ReserveTransfer } };
        settings.Open(world); settings.ShowNumbers(true); await Frames(3);
        foreach (var (name, box) in settings.Numbers)
            foreach (bool typed in new[] { false, true })
            {
                int wanted = (int)(typed ? box.MaxValue : box.MinValue);
                if (typed) box.GetLineEdit().Text = wanted.ToString(); else { box.Value = wanted; await Frames(2); Gp16Equal(faults, $"text of {name}", RealismShown(box, wanted), box.GetLineEdit().Text); }
                SimulationPolicy found = settings.ReadOptions(29).Policy;
                foreach (string other in RealismNames) Gp16Equal(faults, $"{other} after {name} {wanted}", other == name ? wanted : RealismValue(world.Policy, other), RealismValue(found, other));
                Gp16Equal(faults, $"edited after {name} {wanted}", wanted != RealismValue(world.Policy, name), RealismEdited(settings));
                settings.ApplyPreset(0); await Frames(2); Gp16Equal(faults, $"edited after {name} and Current settings", false, RealismEdited(settings));
            }
        Check("realism: each number, set or typed, reaches the new world alone", faults.Count == 0, $"{faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);

        // A folded field is not drawn, so its text is still the old one. The value must count.
        faults.Clear(); SimulationRunOptions custom = RealismCustom(); string expected = string.Join(" ", RealismNames.Select(name => RealismValue(custom.Policy, name)));
        string Asked() { SimulationPolicy policy = settings.ReadOptions(29).Policy; return string.Join(" ", RealismNames.Select(name => RealismValue(policy, name))); }
        void Fill() { foreach (var (name, box) in settings.Numbers) box.Value = RealismValue(custom.Policy, name); }
        Fill(); settings.ShowNumbers(false); Gp16Equal(faults, "changed, then folded", expected, Asked()); await Frames(2); Gp16Equal(faults, "folded", expected, Asked());
        settings.ApplyPreset(0); await Frames(2); Fill(); Gp16Equal(faults, "changed while folded", expected, Asked());
        settings.NumbersToggle.EmitSignal(Button.SignalName.Pressed); await Frames(2); Gp16Equal(faults, "unfolded by the button", true, settings.Numbers.Values.All(box => box.IsVisibleInTree())); Gp16Equal(faults, "unfolded again", expected, Asked());
        settings.NumbersToggle.EmitSignal(Button.SignalName.Pressed); settings.Hide(); await Frames(2);
        Check("realism: folded numbers keep their values and count", faults.Count == 0, string.Join("; ", faults), false);
    }

    private async Task RealismUse()
    {
        SettingsDialog settings = viewer!.Settings; var faults = new List<string>(); settings.Open(new SimulationRunOptions()); await Frames(3);
        foreach (HealthPolicy health in Enum.GetValues<HealthPolicy>())
            foreach (AttackPolicy attack in Enum.GetValues<AttackPolicy>())
            {
                RealismChoose(settings.Vitality, (int)health); RealismChoose(settings.Predation, (int)attack);
                foreach (var (name, box) in settings.Numbers)
                {
                    bool used = name == "MaximumHealth" ? health == HealthPolicy.Capped : name is not ("AttackCost" or "AttackFoodLimit") || attack == AttackPolicy.ReserveTransfer;
                    string needs = name == "MaximumHealth" ? settings.Vitality.GetItemText((int)HealthPolicy.Capped) : settings.Predation.GetItemText((int)AttackPolicy.ReserveTransfer);
                    Gp16Equal(faults, $"{name} enabled with {health} and {attack}", used, box.Editable);
                    Gp16Equal(faults, $"{name} says what it needs with {health} and {attack}", !used, box.TooltipText.StartsWith($"Not used now. Choose \"{needs}\" first."));
                }
            }
        settings.Hide(); await Frames(2);
        Check("realism: a number that the chosen rules do not use is disabled and says which choice it needs", faults.Count == 0, string.Join("; ", faults.Take(6)), false);
    }

    private async Task RealismLayout()
    {
        SettingsDialog settings = viewer!.Settings; ScrollContainer scroll = Control<ScrollContainer>("SettingsScroll");
        // The normal window, the one on a screen 640 high, and the smallest. Set here, because without a screen the window opens at its smallest size.
        foreach (Vector2I size in new[] { SettingsDialog.NormalSize, new Vector2I(SettingsDialog.NormalSize.X, 588), settings.MinSize })
        {
            var faults = new List<string>(); string name = $"{size.X}x{size.Y}";
            settings.Open(RealismCustom()); settings.Size = size; await Frames(4); Gp16Equal(faults, "window", size, settings.Size); RealismCut(settings, scroll, faults);
            settings.ShowNumbers(true); await Frames(5); RealismCut(settings, scroll, faults);
            Rect2 area = scroll.GetGlobalRect(), toggle = settings.NumbersToggle.GetGlobalRect(), first = settings.Numbers.Values.First().GetGlobalRect();
            if (toggle.Position.Y < area.Position.Y - 1 || first.End.Y > area.End.Y + 1) faults.Add($"the unfolded numbers are not in view: button at {toggle.Position.Y}, first field to {first.End.Y}, view {area.Position.Y} to {area.End.Y}");
            Check($"realism: nothing of the settings window is cut off, folded and unfolded, {name}", faults.Count == 0, $"window {settings.Size}; {faults.Count} faults; {string.Join("; ", faults.Distinct().Take(6))}", false);
            await RealismCapture($"numbers_{name}"); scroll.ScrollVertical = 0; await RealismCapture($"top_{name}");
            settings.ShowNumbers(false); settings.Hide(); await Frames(2);
        }
    }

    /// <summary>What does not fit, every choice of a list included.</summary>
    private static void RealismCut(SettingsDialog settings, ScrollContainer scroll, List<string> faults)
    {
        // The scroll bar takes its room from the fields beside it. It may itself reach the edge.
        Vector2 window = settings.Size; VScrollBar bar = scroll.GetVScrollBar(); float edge = scroll.GetGlobalRect().End.X, beside = edge - (bar.Visible ? bar.Size.X : 0);
        static float Width(Godot.Control control, string text) => control.GetThemeFont("font").GetStringSize(text, HorizontalAlignment.Left, -1, control.GetThemeFontSize("font_size")).X + control.GetThemeStylebox("normal").GetMinimumSize().X;
        foreach (Godot.Control control in settings.FindChildren("*", "Control", true, false).OfType<Godot.Control>().Where(control => control.IsVisibleInTree()))
        {
            Rect2 area = control.GetGlobalRect(); bool inside = scroll.IsAncestorOf(control); float right = !inside ? window.X : control == bar ? edge : beside; string what = $"{control.GetClass()} {control.Name} '{(control as Label)?.Text ?? (control as Button)?.Text}'";
            if (area.Position.X < -1 || area.End.X > right + 1 || !inside && area.End.Y > window.Y + 1) faults.Add($"{what} reaches {area.End}, there is room to {right}, {window.Y}");
            if (control is Label { Text.Length: > 0 } label && label.GetVisibleLineCount() < label.GetLineCount()) faults.Add($"{what} shows {label.GetVisibleLineCount()} of {label.GetLineCount()} lines");
            if (control is OptionButton option)
            {
                float arrow = option.GetThemeIcon("arrow").GetWidth() + option.GetThemeConstant("arrow_margin") + option.GetThemeConstant("h_separation");
                for (int i = 0; i < option.ItemCount; i++) if (Width(option, option.GetItemText(i)) + arrow > option.Size.X + 1) faults.Add($"{option.Name} has {option.Size.X} for '{option.GetItemText(i)}', which needs {Width(option, option.GetItemText(i)) + arrow}");
            }
            else if (control is Button button && button.GetMinimumSize().X > button.Size.X + 1) faults.Add($"{what} has {button.Size.X} and needs {button.GetMinimumSize().X}");
            if (control is SpinBox box)
                foreach (string shown in new[] { RealismShown(box, box.MinValue), RealismShown(box, box.MaxValue) })
                    if (Width(box.GetLineEdit(), shown) > box.GetLineEdit().Size.X + 1) faults.Add($"{box.Name} has {box.GetLineEdit().Size.X} for '{shown}', which needs {Width(box.GetLineEdit(), shown)}");
        }
    }

    private async Task RealismCapture(string name)
    {
        if (!gpu) return;
        await Delay(.3); using Image image = viewer!.Settings.GetTexture().GetImage();
        Check("realism capture " + name, image.SavePng(Path.Combine(Path.GetDirectoryName(output)!, $"realism_{name}.png")) == Error.Ok, "expected a saved PNG", false);
    }

    // ---- Real worlds ----

    private async Task RealismOpen(Main main) { main.SettingsButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); }

    /// <summary>Presses the button and waits for the world that comes of it.</summary>
    private async Task<SimulationRunOptions> RealismNew(Main main, Button button)
    {
        long run = main.DisplayedFrame!.RunId; button.EmitSignal(Button.SignalName.Pressed);
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" } frame && frame.RunId != run && main.PendingCommand == 0, "new world of the realism checks", 30); await Frames(2);
        return main.DisplayedFrame!.Options;
    }

    private async Task RealismWorld()
    {
        // As a person starts it: without options.
        GetTree().Root.Size = BrainWindow; Main main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>(); viewer = main; AddChild(main);
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" }, "first world of a viewer", 20); await Frames(2);
        SettingsDialog settings = main.Settings; Label line = Control<Label>("ConfigurationLabel"); var faults = new List<string>(); SimulationRunOptions realism = Realism.Create(0), first = main.DisplayedFrame!.Options; SimulationPolicy classic = new();
        Gp16Equal(faults, "world", RealismText(realism), RealismText(first)); Gp16Says(faults, "line of settings", line.Text, " / Realism numbers"); Gp16Equal(faults, "the line shows its tooltip", true, line.MouseFilter != Godot.Control.MouseFilterEnum.Ignore);
        foreach (SurvivalNumber number in SurvivalNumber.All)
        {
            int before = RealismValue(classic, number.Name), now = RealismValue(realism.Policy, number.Name); string said = $"{number.Label}: {now} (classic {before})"; bool used = number.Applies(realism.Policy.Health, realism.Policy.Attack);
            if (line.TooltipText.Contains(said) != (used && before != now)) faults.Add($"tooltip of the line: '{said}' expected {used && before != now}");
        }
        await RealismOpen(main); Gp16Equal(faults, "window visible", true, settings.Visible); Gp16Equal(faults, "template", SimulationSettings.RealismPreset, settings.Preset.Selected); Gp16Equal(faults, "edited", false, RealismEdited(settings)); Gp16Equal(faults, "seed", first.Seed, (int)settings.SeedValue.Value);
        Check("realism: a viewer without options starts with Realism, says so, and the settings window opens on it", faults.Count == 0, string.Join("; ", faults.Take(4)), false);

        // The numbers are changed while they are folded, which is also what a template does.
        faults.Clear(); SimulationRunOptions custom = RealismCustom(); RealismChoose(settings.Preset, 1); RealismChoose(settings.Vitality, (int)HealthPolicy.Capped); RealismChoose(settings.Predation, (int)AttackPolicy.ReserveTransfer);
        foreach (var (name, box) in settings.Numbers) box.Value = RealismValue(custom.Policy, name);
        settings.Density.Value = custom.InitialPopulationPercent; settings.RandomSeed.ButtonPressed = false; await Frames(2); settings.SeedValue.GetLineEdit().Text = "29";
        SimulationRunOptions made = await RealismNew(main, settings.CreateButton);
        Gp16Equal(faults, "created", RealismText(custom), RealismText(made)); Gp16Equal(faults, "seed of the created world", 29, made.Seed); Gp16Says(faults, "line of the created world", line.Text, " / custom numbers");
        await RealismOpen(main); Gp16Equal(faults, "template of the created world", 0, settings.Preset.Selected); Gp16Equal(faults, "settings of the created world", RealismText(custom), RealismText(settings.ReadOptions(29)));
        settings.FindChild("CancelButton", true, false).EmitSignal(Button.SignalName.Pressed); await Frames(2);
        await BrainStep(main, 8); await BrainStep(main, 8); measurements.Add(new { kind = "realism_custom_world", seed = 29, seasons = main.DisplayedFrame!.Season, population = main.DisplayedFrame.Population, ecologicalEvaluation = false });
        SimulationRunOptions again = await RealismNew(main, main.RestartButton); Gp16Equal(faults, "restarted", RealismText(custom), RealismText(again)); Gp16Equal(faults, "seed of the restarted world", 29, again.Seed);
        Check("realism: a world with its own numbers is created, runs, shows them again as Current settings, and Restart keeps them", faults.Count == 0, string.Join("; ", faults.Take(4)), false);

        faults.Clear(); await RealismOpen(main); settings.FindChild("DefaultsButton", true, false).EmitSignal(Button.SignalName.Pressed); await Frames(2);
        SimulationRunOptions back = await RealismNew(main, settings.CreateButton); Gp16Equal(faults, "world", RealismText(realism), RealismText(back)); Gp16Says(faults, "line of settings", line.Text, " / Realism numbers");
        await BrainStep(main, 8); await BrainStep(main, 8); measurements.Add(new { kind = "realism_default_world", seed = back.Seed, seasons = main.DisplayedFrame!.Season, population = main.DisplayedFrame.Population, ecologicalEvaluation = false });
        await RealismOpen(main); Gp16Equal(faults, "template", SimulationSettings.RealismPreset, settings.Preset.Selected); settings.Hide(); await Frames(2);
        Check("realism: Restore defaults and Create world lead back to Realism, which runs", faults.Count == 0, string.Join("; ", faults.Take(4)), false);
        await Gp16End(main);
    }
}

using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>The two species options: the settings window, what the views say about them, and real worlds with both on.</summary>
public partial class VerificationRunner
{
    private async Task SpeciesChecks()
    {
        await SpeciesSettings();
        await SpeciesViews();
        viewer!.QueueFree(); await Frames(2);
        foreach (LearningPolicy learning in new[] { LearningPolicy.Gp8, LearningPolicy.Gp16 }) await SpeciesWorld(learning);
    }

    // ---- The settings ----

    private static void ChooseLearning(SettingsDialog settings, LearningPolicy rule)
    {
        settings.Learning.Select((int)rule); settings.Learning.EmitSignal(OptionButton.SignalName.ItemSelected, (long)rule);
    }

    private async Task SpeciesSettings()
    {
        SettingsDialog settings = viewer!.Settings; var faults = new List<string>(); (bool, bool) none = (false, false), both = (true, true);
        (bool, bool) Ticked() => (settings.SameSpeciesOnly.ButtonPressed, settings.CheckSpecies.ButtonPressed);
        (bool, bool) Enabled() => (!settings.SameSpeciesOnly.Disabled, !settings.CheckSpecies.Disabled);
        (bool, bool) Asked() { SimulationPolicy policy = settings.ReadOptions(29).Policy; return (policy.SameSpeciesOnly, policy.CheckSpecies); }
        void Tick((bool Only, bool Check) wanted) { settings.SameSpeciesOnly.ButtonPressed = wanted.Only; settings.CheckSpecies.ButtonPressed = wanted.Check; }

        settings.Open(new SimulationRunOptions()); await Frames(3);
        Gp16Equal(faults, "default ticks", none, Ticked()); Gp16Equal(faults, "default enabled", none, Enabled()); Gp16Equal(faults, "default world", none, Asked());
        foreach (LearningPolicy rule in Enum.GetValues<LearningPolicy>())
        {
            bool brains = rule is LearningPolicy.Gp8 or LearningPolicy.Gp16; ChooseLearning(settings, rule);
            Gp16Equal(faults, $"{rule} enabled", brains ? both : none, Enabled());
            Gp16Equal(faults, $"{rule} says that the options are not used", !brains, settings.SameSpeciesOnly.TooltipText.StartsWith("Not used") && settings.CheckSpecies.TooltipText.StartsWith("Not used"));
            foreach (var wanted in new[] { none, (true, false), (false, true), both }) { Tick(wanted); Gp16Equal(faults, $"{rule} world with {wanted}", brains ? wanted : none, Asked()); }
        }
        Check("species: two independent boxes, enabled and used with GP8 and GP16 only, off by default", faults.Count == 0, string.Join("; ", faults.Take(6)), false);

        faults.Clear(); settings.Hide(); await Frames(2); settings.Open(new SimulationRunOptions { Policy = new SimulationPolicy { Learning = LearningPolicy.Gp16, SameSpeciesOnly = true, CheckSpecies = true } }); await Frames(2);
        Gp16Equal(faults, "ticks of the current world", both, Ticked()); Gp16Equal(faults, "enabled for the current world", both, Enabled());
        ChooseLearning(settings, LearningPolicy.RepairedLegacy); Gp16Equal(faults, "another rule", none, Asked());
        ChooseLearning(settings, LearningPolicy.Gp16); Gp16Equal(faults, "and back", both, Asked());
        for (int preset = 1; preset < SimulationSettings.PresetNames.Count; preset++)
        {
            settings.ApplyPreset(preset); Gp16Equal(faults, $"preset {preset} ticks", none, Ticked()); Gp16Equal(faults, $"preset {preset} enabled", none, Enabled());
            ChooseLearning(settings, LearningPolicy.Gp8); Gp16Equal(faults, $"preset {preset}, then GP8", none, Asked());
        }
        settings.ApplyPreset(0); Gp16Equal(faults, "Current settings again", both, Asked()); settings.Hide(); await Frames(2);
        Check("species: Current settings brings the options back, every other preset turns them off", faults.Count == 0, string.Join("; ", faults.Take(6)), false);

        // Compare only the species switches, not a different tick-count seed in each header.
        static string Line(LearningPolicy rule, bool only, bool check) => Main.Configuration(new SimulationRunOptions { Seed = 29, Policy = new SimulationPolicy { Learning = rule, SameSpeciesOnly = only, CheckSpecies = check } });
        string plain = Line(LearningPolicy.Gp16, false, false);
        Check("species: the line of settings names what is on, and nothing by default", !plain.Contains("species") && Line(LearningPolicy.Gp16, true, false) == plain + " / same species only" &&
            Line(LearningPolicy.Gp16, false, true) == plain + " / check species" && Line(LearningPolicy.Gp16, true, true) == plain + " / same species only / check species" &&
            Line(LearningPolicy.RepairedLegacy, true, true) == Line(LearningPolicy.RepairedLegacy, false, false), Line(LearningPolicy.Gp16, true, true), false);
    }

    // ---- The views, with made-up turns ----

    /// <summary>The made-up GP16 frame with these places blocked: the organism and its values stay, but nothing arrives.</summary>
    private ViewFrame SpeciesFrame(int[] blocked, bool check)
    {
        ViewFrame frame = Gp16Fixtures.Create(run: gp16Run++); ViewBrain brain = frame.Selected.Brain;
        ViewBrainTurn Filtered(ViewBrainTurn turn)
        {
            ViewSource[] sources = turn.Gp16.Sources.Select((source, place) => blocked.Contains(place) ? source with { Mask = 0, SpeciesBlocked = true } : source).ToArray();
            return turn with
            {
                SameSpeciesOnly = true, CheckSpecies = check, Gp16 = turn.Gp16 with { Sources = sources, Received = SpeciesReceived(sources) },
                Around = turn.Around.Select(cell => sources.Any(source => source.SpeciesBlocked && (source.X, source.Y) == (cell.X, cell.Y)) ? cell with { Lights = 0, SpeciesBlocked = true } : cell).ToArray()
            };
        }
        return frame with
        {
            Options = new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp16, SameSpeciesOnly = true, CheckSpecies = check } },
            Selected = frame.Selected with { Brain = brain with { SameSpeciesOnly = true, CheckSpecies = check, Turns = brain.Turns.Select(Filtered).ToArray() } }
        };
    }

    /// <summary>What the delivered channels add up to, with the rounding of the brain.</summary>
    private static float[] SpeciesReceived(IReadOnlyList<ViewSource> sources)
    {
        var received = new float[8]; ViewSource far = sources[ViewGp16Turn.Distant];
        for (int c = 0; c < 4; c++)
        {
            float sum = 0f; foreach (ViewSource source in sources.Take(ViewGp16Turn.Distant)) if (source.Delivered(c)) sum = (float)(sum + source.Values[c]);
            received[c] = (float)(sum / 8f); received[4 + c] = far.Delivered(c) ? far.Values[c] : 0f;
        }
        return received;
    }

    private async Task SpeciesViews()
    {
        Main main = viewer!; GetTree().Root.Size = BrainWindow; main.SetViewMode(ViewMode.Original2D); BrainTabs.CurrentTab = 1; main.LinksToggle.ButtonPressed = true;
        await Gp16Show(); await Gp16Large(true);
        string[] said = main.BrainTab.Canvases.Concat(main.BrainLarge.Canvases).SelectMany(canvas => canvas.Items.Select(item => item.Text).Concat(canvas.Tips.Select(tip => tip.Text))).Append(main.LinksToggle.TooltipText)
            .Where(text => text.Contains("species") || text.Contains("blocked")).ToArray();
        Check("species: without the options the brain views and links are as before", said.Length == 0 && main.BoardView.Links.Count == 4, $"{main.BoardView.Links.Count} links, expected 4; {string.Join("; ", said.Take(3))}", false);

        // The made-up organism has neighbours at places 1, 6 and 7; 8 is its distant place.
        foreach (var (name, blocked, check) in new[] { ("one neighbour and the distant place", new[] { 1, 8 }, true), ("every neighbour", new[] { 1, 6, 7 }, false), ("everybody", new[] { 1, 6, 7, 8 }, true) })
        {
            var faults = new List<string>();
            foreach (var (size, window) in Gp16Windows)
            {
                GetTree().Root.Size = window; await Frames(3); ViewFrame frame = SpeciesFrame(blocked, check); main.DisplayFrame(frame, true); await Frames(3); await Gp16Large(true);
                SpeciesView(main, frame.Selected.Brain.LastLook, faults); string clipped = BrainClipped(main); if (clipped.Length > 0) faults.Add($"cut off at {size}: {clipped}");
            }
            Check($"species: {name} blocked: named in signals and lights, told apart from empty, edge and range, and without a link", faults.Count == 0, $"{faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);
        }
        await Gp16Large(false); GetTree().Root.Size = BrainWindow; await Frames(3);
    }

    private static void SpeciesView(Main main, ViewBrainTurn turn, List<string> faults)
    {
        ViewSource[] near = turn.Gp16.Sources.Take(ViewGp16Turn.Distant).ToArray(); ViewSource far = turn.Gp16.Sources[ViewGp16Turn.Distant]; int unheard = near.Count(source => source.SpeciesBlocked);
        static string Places(IEnumerable<ViewSource> sources) => string.Join(" ", sources.Select(source => $"{source.X},{source.Y}"));
        Gp16Equal(faults, "links", Places(turn.Gp16.Sources.Where(source => source.Place == ViewPlace.Neighbour && !source.SpeciesBlocked)), Places(main.BoardView.Links.Select(link => link.Source)));
        Gp16Says(faults, "tooltip of the links", main.LinksToggle.TooltipText, "a place with another species has no link");
        foreach (BrainCanvas[] view in new[] { main.BrainTab.Canvases, main.BrainLarge.Canvases })
        {
            BrainSources sources = Gp16Canvas<BrainSources>(view); BrainLights lights = Gp16Canvas<BrainLights>(view);
            void Because(string start, bool delivered, string reason)
            {
                string? tip = sources.Tips.Select(one => one.Text).FirstOrDefault(text => text.StartsWith(start));
                if (tip == null || (delivered ? tip.Contains("Zero because") : !tip.EndsWith("Zero because " + reason))) faults.Add($"{start}: expected '{(delivered ? "no reason for a zero" : reason)}', found '{tip}'");
            }
            Gp16Equal(faults, "places called blocked", unheard + (far.SpeciesBlocked ? 1 : 0), sources.Items.Count(item => item.Text == "blocked"));
            Gp16Equal(faults, "places called empty", turn.Gp16.Sources.Count(source => source.Place == ViewPlace.Empty), sources.Items.Count(item => item.Text == "empty"));
            Gp16Equal(faults, "places called edge", turn.Gp16.Sources.Count(source => source.Place == ViewPlace.Outside), sources.Items.Count(item => item.Text == "edge"));
            foreach (ViewSource source in turn.Gp16.Sources.Where(source => source.SpeciesBlocked))
                Gp16Tip(faults, sources, $"{(ReferenceEquals(source, far) ? "Distant place" : "Cell")} {source.X}, {source.Y}:", $"organism #{source.OrganismId} is of another species, so nothing arrives", $"C1: {AllDigits(source.Values[0])}, blocked", $"C4: {AllDigits(source.Values[3])}, blocked");
            for (int c = 0; c < 4; c++)
            {
                Because($"C{c + 1} of the neighbours", near.Any(source => source.Delivered(c)), "every neighbour was of another species and blocked.");
                Because($"C{c + 1} of the distant place", far.Delivered(c), far.SpeciesBlocked ? "the organism there was of another species and blocked." : $"C{c + 1} does not reach this far.");
            }
            Gp16Equal(faults, "lights called blocked", unheard, lights.Items.Count(item => item.Text == "blocked"));
            Gp16Equal(faults, "cells with letters, and the lights it sent", turn.Around.Count(cell => cell.Place is ViewPlace.Self or ViewPlace.Neighbour && !cell.SpeciesBlocked) + 1, lights.Items.Count(item => item.Text == "A"));
            foreach (ViewLight cell in turn.Around.Where(cell => cell.SpeciesBlocked)) Gp16Tip(faults, lights, $"Organism #{cell.OrganismId} at", "is of another species: its lights were blocked");
        }
        BrainInputs inputs = Gp16Canvas<BrainInputs>(main.BrainLarge.Canvases); string sensor = turn.CheckSpecies ? "Same species" : "Same gene sum", other = turn.CheckSpecies ? "Same gene sum" : "Same species";
        if (inputs.Items.Count(item => item.Text == sensor) != 1 || inputs.Items.Any(item => item.Text == other)) faults.Add($"sensor 9: expected '{sensor}' once and no '{other}'");
        if (turn.CheckSpecies) Gp16Tip(faults, inputs, "Same species:", "another organism of the same species in the target cell", $"looks {Main.Target(turn.Genes[inputs.Scene!.Focus].Target)}.");
        Gp16Tip(faults, inputs, "Light A around:", "Only lights of the same species count.");
    }

    // ---- Real worlds ----

    private static int SpeciesKin(ViewFrame frame, ViewCell cell) => Enumerable.Range(-1, 3).Sum(dy => Enumerable.Range(-1, 3).Count(dx => (dx != 0 || dy != 0) && cell.X + dx is >= 0 and < 100 && cell.Y + dy is >= 0 and < 100 &&
        frame.Cells[(cell.Y + dy) * 100 + cell.X + dx] is { OrganismId: not null } other && other.PatternKey == cell.PatternKey));

    /// <summary>One followed turn against the frame it was made from. Who is of another species is decided here by the pattern, not by the engine's filter.</summary>
    private static (int Heard, int Blocked) SpeciesTurn(ViewFrame before, ViewBrainTurn turn, List<string> faults)
    {
        ViewCell own = before.Cells[turn.Y * 100 + turn.X]; string at = $"#{own.OrganismId} season {turn.Season}"; int heard = 0, blocked = 0;
        bool Foreign(int x, int y) => x is >= 0 and < 100 && y is >= 0 and < 100 && before.Cells[y * 100 + x] is { OrganismId: not null } there && there.PatternKey != own.PatternKey;
        Gp16Equal(faults, at + " options", (true, true), (turn.SameSpeciesOnly, turn.CheckSpecies));
        foreach (ViewLight cell in turn.Around)
        {
            Gp16Equal(faults, $"{at} light cell {cell.X},{cell.Y} blocked", Foreign(cell.X, cell.Y), cell.SpeciesBlocked);
            if (cell.SpeciesBlocked && cell.Lights != 0) faults.Add($"{at}: lights {cell.Lights} arrived from the blocked cell {cell.X},{cell.Y}");
            if (cell.Place == ViewPlace.Neighbour) { if (cell.SpeciesBlocked) blocked++; else heard++; }
        }
        float Around(int bit) => turn.Around.Count(cell => cell.Place == ViewPlace.Neighbour && (cell.Lights & bit) != 0) / 8f;
        for (int slot = 0; slot < 8; slot++)
        {
            ViewBrainGene gene = turn.Genes[slot]; bool another = gene.TargetId.HasValue && gene.TargetId != own.OrganismId;
            int lights = another ? turn.Around.Single(cell => cell.OrganismId == gene.TargetId).Lights : 0;
            Gp16Same(faults, $"{at} slot {slot + 1}: same species, lights of the target and around", new[] { another && !Foreign(gene.TargetX, gene.TargetY) ? 1f : 0f, lights & 1, lights >> 1 & 1, Around(1), Around(2) },
                new[] { 8, 12, 13, 14, 15 }.Select(sensor => turn.Sensors[slot * 16 + sensor]));
        }
        if (turn.Gp16 is not { } signals) return (heard, blocked);
        foreach (ViewSource source in signals.Sources)
        {
            bool foreign = Foreign(source.X, source.Y); Gp16Equal(faults, $"{at} source {source.X},{source.Y} blocked", foreign, source.SpeciesBlocked);
            if (!foreign) continue;
            Gp16Equal(faults, $"{at} channels from the blocked source {source.X},{source.Y}", 0, source.Mask);
            Gp16Same(faults, $"{at} what the blocked source {source.X},{source.Y} was showing", Enumerable.Range(0, 4).Select(c => before.Gp16.Published[(source.Y * 100 + source.X) * 4 + c]), source.Values);
        }
        Gp16Same(faults, at + " received", SpeciesReceived(signals.Sources), signals.Received);
        return (heard, blocked);
    }

    private async Task SpeciesWorld(LearningPolicy learning)
    {
        GetTree().Root.Size = BrainWindow; Main main = await BrainWorld(new SimulationPolicy { Learning = learning, SameSpeciesOnly = true, CheckSpecies = true }, 40);
        // Founders are random, so neighbours of one species come with the births.
        while (main.DisplayedFrame!.Season < 400 && main.DisplayedFrame.Population > 0 && !main.DisplayedFrame.Cells.Any(cell => cell.OrganismId.HasValue && SpeciesKin(main.DisplayedFrame, cell) > 0)) await BrainStep(main, 8);
        int first = main.DisplayedFrame.Season, turns = 0, heard = 0, blocked = 0; var faults = new List<string>();
        for (int tries = 0; tries < 60 && (turns < 24 || heard == 0 || blocked == 0); tries++)
        {
            ViewCell[] living = main.DisplayedFrame.Cells.Where(cell => cell.OrganismId.HasValue).ToArray(), kin = living.Where(cell => SpeciesKin(main.DisplayedFrame, cell) > 0).ToArray(); if (living.Length == 0) break;
            // Every second one has a neighbour of its own species.
            ViewCell[] choice = tries % 2 == 0 && kin.Length > 0 ? kin : living; ViewCell next = choice[tries * 7919 % choice.Length]; if (next.OrganismId != main.SelectedId) await BrainPick(main, next);
            ViewFrame before = main.DisplayedFrame; await BrainStep(main); ViewBrainTurn turn = main.DisplayedFrame.Selected.Brain.LastTurn; if (!turn.Looked) continue;
            Gp16Equal(faults, "season of the followed turn", main.DisplayedFrame.Season, turn.Season); var seen = SpeciesTurn(before, turn, faults); turns++; heard += seen.Heard; blocked += seen.Blocked;
        }
        Check($"species: {learning} live turns block every other species and no other neighbour, and sensor 9 compares patterns", turns >= 24 && heard > 0 && blocked > 0 && faults.Count == 0,
            $"{turns} turns from season {first}, {heard} neighbours heard, {blocked} blocked, expected at least 24, 1 and 1; {faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);
        measurements.Add(new { kind = "species_live", learning = learning.ToString(), seed = 29, firstSeason = first, turns, neighboursHeard = heard, neighboursBlocked = blocked });
        BrainTabs.CurrentTab = 1; await Gp16Large(true); string clipped = BrainClipped(main); Check($"species: {learning} live brain views are not cut off", clipped.Length == 0, clipped, false); await Gp16Large(false);

        // The settings window shows the options of this world, changes one of them, and Restart keeps the result.
        SettingsDialog settings = main.Settings; (bool, bool) Options() => (main.DisplayedFrame!.Options.Policy.SameSpeciesOnly, main.DisplayedFrame.Options.Policy.CheckSpecies);
        main.SettingsButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); bool loaded = settings.SameSpeciesOnly.ButtonPressed && settings.CheckSpecies.ButtonPressed;
        settings.SameSpeciesOnly.ButtonPressed = false; settings.RandomSeed.ButtonPressed = false; long run = main.DisplayedFrame.RunId;
        settings.CreateButton.EmitSignal(Button.SignalName.Pressed);
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" } frame && frame.RunId != run && main.PendingCommand == 0, "world with one species option", 30); await Frames(2); (bool, bool) created = Options(); run = main.DisplayedFrame.RunId;
        main.RestartButton.EmitSignal(Button.SignalName.Pressed);
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" } frame && frame.RunId != run && main.PendingCommand == 0, "species restart", 30); await Frames(2);
        Check($"species: {learning} the settings window loads both options, creates a world with one, and Restart keeps it", loaded && created == (false, true) && Options() == (false, true) && main.DisplayedFrame.Options.Policy.Learning == learning,
            $"loaded={loaded}; created {created}, restarted {Options()}, expected (False, True)", false);
        await Gp16End(main);
    }
}

using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

public partial class VerificationRunner
{
    private static readonly Vector2I BrainWindow = new(1440, 900), SmallWindow = new(1024, 640), WideWindow = new(1920, 1080);
    private TabContainer BrainTabs => Control<TabContainer>("DetailTabs");
    private readonly List<string> brainFaults = new();
    private int brainTurnsCompared, brainLowerWinners;

    private async Task BrainChecks()
    {
        viewer!.QueueFree(); await Frames(2);
        ViewFrame real = await BrainLiveChecks();
        await BrainMadeUpTurns(real);
        foreach (var (rule, name) in new[] { (LearningPolicy.RepairedLegacy, "Repaired legacy"), (LearningPolicy.BoundedExploratory, "Bounded exploration") }) await BrainNoNetwork(rule, name);
    }

    // ---- Tools ----

    private Task<Main> BrainWorld(LearningPolicy learning, int seasons) => BrainWorld(new SimulationPolicy { Learning = learning }, seasons);

    private async Task<Main> BrainWorld(SimulationPolicy policy, int seasons)
    {
        Main main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>();
        main.InitialOptions = new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, Policy = policy };
        viewer = main; AddChild(main); BrainTabs.CurrentTab = 1;
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" }, "brain world", 20);
        main.SpeedBox.Select(5); main.SpeedBox.EmitSignal(OptionButton.SignalName.ItemSelected, 5L);
        while (main.DisplayedFrame!.Season < seasons) await BrainStep(main, 8);
        return main;
    }

    private async Task BrainStep(Main main, int seasons = 1)
    {
        int season = main.DisplayedFrame!.Season + seasons;
        (seasons == 8 ? main.CycleButton : main.StepButton).EmitSignal(Button.SignalName.Pressed);
        await WaitFor(() => main.DisplayedFrame is { Status: "Paused" } frame && frame.Season == season && main.PendingCommand == 0, "brain step", 60); await Frames(1);
    }

    private async Task BrainPick(Main main, ViewCell cell)
    {
        main.SelectCell(cell.X, cell.Y);
        await WaitFor(() => main.DisplayedFrame!.Selected?.Id == cell.OrganismId && main.DisplayedFrame.AcknowledgedCommand >= main.SelectionCommand, "brain selection"); await Frames(3);
    }

    /// <summary>No canvas of this view shows anything.</summary>
    private static bool BrainSilent(Main main) => main.BrainTab.Canvases.Concat(main.BrainLarge.Canvases).All(canvas => !canvas.IsVisibleInTree());

    private static IEnumerable<string> BrainTexts(Main main) =>
        new[] { main.BrainTab.Title, main.BrainTab.Status, main.BrainTab.Note, main.BrainLarge.Title, main.BrainLarge.Status, main.BrainLarge.Note }.Where(label => label.IsVisibleInTree()).Select(label => label.Text)
            .Concat(main.BrainTab.Canvases.Concat(main.BrainLarge.Canvases).Where(canvas => canvas.IsVisibleInTree()).SelectMany(canvas => canvas.Items.Select(item => item.Text)));

    private static string BrainClipped(Main main) => string.Join(" | ", main.BrainTab.Canvases.Concat(main.BrainLarge.Canvases).Where(canvas => canvas.IsVisibleInTree()).SelectMany(canvas => canvas.Clipped.Select(text => canvas.Name + ": " + text)));

    private async Task BrainCapture(Main main, string name)
    {
        // Frames for wrapped texts and scroll ranges.
        await Frames(4); string clipped = BrainClipped(main);
        Check("no text of the brain view is cut off: " + name, clipped.Length == 0, clipped, false);
        if (!gpu) return;
        // The season above the board is written at most twice a second.
        await Delay(.6); Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(4, 4), GlobalPosition = new Vector2(4, 4) }); await Frames(2);
        using Image image = GetViewport().GetTexture().GetImage();
        Check("brain capture " + name, image.SavePng(Path.Combine(Path.GetDirectoryName(output)!, $"brain_{name}.png")) == Error.Ok, null, false);
    }

    /// <summary>A left click or a turn of the wheel through the window's own input.</summary>
    private async Task BrainMouse(Vector2 at, MouseButton button = MouseButton.Left)
    {
        foreach (bool pressed in new[] { true, false })
        {
            var input = new InputEventMouseButton { ButtonIndex = button, Pressed = pressed, Factor = 1, Position = at, GlobalPosition = at };
            if (gpu) Input.ParseInputEvent(input); else GetViewport().PushInput(input, true);
        }
        if (gpu) Input.FlushBufferedEvents(); await Frames(2);
    }

    private static void Reveal(ScrollContainer scroll, Godot.Control canvas, float y) => scroll.ScrollVertical = (int)Math.Max(0, canvas.GlobalPosition.Y - scroll.GlobalPosition.Y + scroll.ScrollVertical + y - scroll.Size.Y / 2);

    private static BrainCanvas.Item Named(BrainCanvas canvas, Func<string, bool> text) => canvas.Items.First(item => text(item.Text));
    private static float SlotRow(BrainCanvas slots, int slot) => slots.Items.First(item => item.Text == (slot + 1).ToString() && item.Align == HorizontalAlignment.Center).Area.GetCenter().Y;

    private async Task ClickBrainSlot(Main main, BrainCanvas slots, ScrollContainer scroll, int slot, bool node)
    {
        float y = SlotRow(slots, slot); Reveal(scroll, slots, y); await Frames(3);
        await BrainMouse(slots.GlobalPosition + new Vector2(node ? 40 : slots.Size.X - 20, y));
    }

    // ---- The displayed numbers against the recorded turn ----

    // Written again here on purpose, so that a mistake in the view's own formatting cannot hide.
    private static string Digits(double value, bool plus)
    {
        double size = Math.Abs(value); string sign = value < 0 ? "−" : value > 0 && plus ? "+" : "";
        return sign + (size == 0 ? "0.000" : size < .00005 ? "<0.0001" : Math.Round((decimal)size, size < .0005 ? 4 : 3, MidpointRounding.AwayFromZero).ToString(size < .0005 ? "0.0000" : "0.000", System.Globalization.CultureInfo.InvariantCulture));
    }
    private static string AllDigits(float value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>All texts in the line of this name; in the wide table only those on its side of the neuron.</summary>
    private static List<string> TableRow(BrainCanvas canvas, string name)
    {
        BrainCanvas.Item head = canvas.Items.Single(item => item.Text == name); float half = canvas.Size.X / 2; bool wide = canvas.Size.X >= BrainInputs.WideFrom;
        return canvas.Items.Where(item => item != head && Math.Abs(item.Area.GetCenter().Y - head.Area.GetCenter().Y) < 1 && (!wide || item.Area.Position.X > half == head.Area.Position.X > half) && item.Align != HorizontalAlignment.Center).OrderBy(item => item.Area.Position.X).Select(item => item.Text).ToList();
    }

    /// <summary>The three numbers in the order that the headings above them have on this side of the neuron.</summary>
    private static string InColumns(BrainCanvas canvas, string name, float value, float weight, float product)
    {
        float half = canvas.Size.X / 2; bool wide = canvas.Size.X >= BrainInputs.WideFrom, right = canvas.Items.Single(item => item.Text == name).Area.Position.X > half;
        return string.Join(" ", canvas.Items.Where(item => item.Text is "value" or "weight" or "contribution" && (!wide || item.Area.Position.X > half == right)).OrderBy(item => item.Area.Position.X)
            .Select(item => item.Text switch { "value" => Digits(value, false), "weight" => Digits(weight, true), _ => Digits(product, true) }));
    }

    /// <summary>The columns of the history from left to right, each from top to bottom; a light that is on has a plus.</summary>
    private static string HistoryColumns(BrainCanvas history)
    {
        float top = history.Items.Single(item => item.Text == "Slot").Area.Position.Y; BrainCanvas.Item[] marks = history.Items.Where(item => item.Align == HorizontalAlignment.Center).ToArray();
        return string.Join(" | ", marks.Where(item => item.Area.Position.Y == top).OrderBy(item => item.Area.Position.X).Select(head => string.Join(" ", marks.Where(item => Math.Abs(item.Area.GetCenter().X - head.Area.GetCenter().X) < 2)
            .OrderBy(item => item.Area.GetCenter().Y).Select(item => item.Text is "A" or "B" ? item.Text + (item.Color == Main.Background ? "+" : "-") : item.Text))));
    }

    private static string HistoryColumn(ViewBrainTurn turn)
    {
        int Saw(int bit) => turn.Around.Count(cell => cell.Place == ViewPlace.Neighbour && (cell.Lights & bit) != 0);
        return turn.Kind switch
        {
            ViewTurnKind.Aging => "~", ViewTurnKind.AgeLimit => "†", ViewTurnKind.Unknown => "?",
            _ => $"{(turn.Slot < 0 ? "×" : (turn.Slot + 1).ToString())} A{((turn.Lights & 1) != 0 ? "+" : "-")} B{((turn.Lights & 2) != 0 ? "+" : "-")} {Saw(1)} {Saw(2)}"
        };
    }

    /// <summary>Compares everything that is written with the turn itself. Products and sums are calculated here, not taken from the program.</summary>
    private void CompareBrain(Main main)
    {
        ViewBrain brain = main.DisplayedFrame!.Selected.Brain; ViewBrainTurn? turn = brain.LastLook; if (turn == null) return;
        BrainScene scene = main.BrainTab.Canvases[0].Scene!; int focus = scene.Focus; string where = $"#{main.DisplayedFrame.Selected.Id} season {turn.Season} slot {focus + 1}";
        void Same(string what, object expected, object shown) { if (!Equals(expected, shown)) brainFaults.Add($"{where}: {what}: expected {expected}, shown {shown}"); }
        brainTurnsCompared++; bool decided = turn.Kind == ViewTurnKind.Decision; float Weight(int slot, int column) => turn.Weights[slot * 28 + column];
        int[] possible = Enumerable.Range(0, 8).Where(slot => turn.Genes[slot].Eligible).OrderByDescending(slot => turn.After[slot]).ToArray(); int highest = Enumerable.Range(0, 8).MaxBy(slot => turn.After[slot]);
        if (decided) { Same("winner is the highest possible one", turn.After[possible[0]], turn.After[turn.Slot]); if (highest != turn.Slot) brainLowerWinners++; }
        double[] all = { 0, 0 }; for (int light = 0; light < 2; light++) for (int slot = 0; slot < 8; slot++) all[light] += (double)turn.After[slot] * Weight(slot, 24 + light);

        foreach (BrainCanvas[] view in new[] { main.BrainTab.Canvases, main.BrainLarge.Canvases }.Where(view => view[0].IsVisibleInTree()))
        {
            BrainCanvas slots = view[0], inputs = view[1], lights = view[2], history = view[3]; bool compact = view == main.BrainTab.Canvases;
            for (int slot = 0; slot < 8; slot++)
            {
                float y = SlotRow(slots, slot); string[] row = slots.Items.Where(item => Math.Abs(item.Area.GetCenter().Y - y) < 15).Select(item => item.Text).ToArray();
                string mark = slot == turn.Slot ? "★ chosen" : !turn.Genes[slot].Eligible ? slot == highest && decided ? "highest, but not possible" : "not possible" : decided && possible.Length > 1 && slot == possible.First(other => other != turn.Slot) ? "next in line" : "possible";
                Same($"{slots.Name} slot {slot + 1}", true, row.Contains(Digits(turn.After[slot], true)) && row.Contains(mark) && row.Any(text => text.StartsWith(turn.Genes[slot].Name + "  ")));
                Same($"{slots.Name} slot {slot + 1} unrounded", true, slots.Tips.Any(tip => tip.Text.StartsWith($"Slot {slot + 1}:") && tip.Text.Contains(AllDigits(turn.After[slot]))));
            }
            if (decided)
            {
                var terms = Enumerable.Range(0, 24).Select(k => (Name: k < 16 ? BrainExplanation.SensorNames[k] : $"Slot {k - 15} before", Value: k < 16 ? turn.Sensors[focus * 16 + k] : turn.Before[k - 16], Weight: Weight(focus, k))).Select(term => (term.Name, term.Value, term.Weight, Product: term.Value * term.Weight)).ToArray();
                if (!compact)
                {
                    foreach (var term in terms)
                    {
                        Same(term.Name, InColumns(inputs, term.Name, term.Value, term.Weight, term.Product), string.Join(" ", TableRow(inputs, term.Name)));
                        Same(term.Name + " unrounded", true, inputs.Tips.Any(tip => tip.Text.Contains(term.Name.StartsWith("Slot") ? $"Remembered activation of slot {term.Name[5]} " : term.Name + ":") && new[] { term.Value, term.Weight, term.Product }.All(number => tip.Text.Contains(AllDigits(number)))));
                    }
                    Same("inherited bias", Digits(Weight(focus, 26), true), string.Join(" ", TableRow(inputs, "Inherited bias"))); Same("learned bias", Digits(turn.Learned[focus], true), string.Join(" ", TableRow(inputs, "Learned bias")));
                    for (int light = 0; light < 2; light++) Same("light " + "AB"[light], InColumns(inputs, "→ light " + "AB"[light], turn.After[focus], Weight(focus, 24 + light), turn.After[focus] * Weight(focus, 24 + light)), string.Join(" ", TableRow(inputs, "→ light " + "AB"[light])));
                }
                else
                {
                    var strongest = terms.Where(term => term.Product != 0).OrderByDescending(term => Math.Abs(term.Product)).Take(5).ToArray();
                    foreach (var term in strongest)
                    {
                        // Its name, value and weight below it, and its contribution at the same height.
                        BrainCanvas.Item? head = inputs.Items.FirstOrDefault(item => item.Text == term.Name); float at = head?.Area.Position.Y ?? 0;
                        Same("compact " + term.Name, $"{Digits(term.Value, false)} × weight {Digits(term.Weight, true)} = {Digits(term.Product, true)}", head == null ? "missing" : string.Join(" = ", inputs.Items.Where(item => item != head && (item.Area.Position.Y == at || item.Area.Position.Y == at + 15) && item.Align != HorizontalAlignment.Center).OrderBy(item => item.Area.Position.X).Select(item => item.Text)));
                    }
                    Same("hint at the rest", true, inputs.Items.Any(item => item.Text.StartsWith($"+ {24 - strongest.Length} more inputs in the larger view")));
                }
                // The brain adds 32-bit numbers one by one; the last digit on the screen may differ from this exact sum.
                double z = terms.Sum(term => (double)term.Value * term.Weight) + Weight(focus, 26) + turn.Learned[focus]; string sum = Named(inputs, text => text.StartsWith("Sum z")).Text;
                Same("sum z", true, new[] { z - 1e-5, z, z + 1e-5 }.Any(near => sum.Contains("Sum z  " + Digits(near, true) + "  "))); Same("activation", true, sum.EndsWith("activation  " + Digits(turn.After[focus], true)) && Math.Abs(z / (1 + Math.Abs(z)) - turn.After[focus]) < 1e-5);
                string written = string.Join(" ", inputs.Items.Select(item => item.Text));
                for (int light = 0; light < 2; light++)
                {
                    bool on = (turn.Lights >> light & 1) != 0; string word = on ? "on" : "off"; char name = "AB"[light]; double total = all[light]; Same("light follows the sum of all eight", on, total > 0);
                    Same("sum of all eight " + name, true, new[] { -1e-5, 0, 1e-5 }.Any(off => written.Contains(compact ? $"all eight slots: {Digits(total + off, true)}, so light {name} went {word}" : $"{name} {Digits(total + off, true)}, {word}")));
                }
                if (focus == turn.Slot) Same("result of the chosen action", true, written.Contains(turn.Outcome.WentThrough ? "It went through: " : turn.Outcome.Status == "committed" ? "It was carried out, but brought nothing" : "It did not go through: ") && (!turn.Outcome.Learned || turn.Outcome.StaleCredit || written.Contains($"Learned bias {Digits(turn.Outcome.LearnedBefore, true)} → {Digits(turn.Outcome.LearnedAfter, true)}")));
            }
            // The nine cells, line by line, and which letters are filled.
            IEnumerable<string> places = lights.Items.Where(item => item.Text is "edge" or "empty" or "itself" || item.Text.StartsWith('#')).Select(item => item.Text);
            Same($"{lights.Name} cells", string.Join(" ", turn.Around.Select(cell => cell.Place switch { ViewPlace.Outside => "edge", ViewPlace.Empty => "empty", ViewPlace.Self => "itself", _ => "#" + cell.OrganismId })), string.Join(" ", places));
            string lit = string.Concat(lights.Items.Where(item => item.Text is "A" or "B").Select(item => item.Color == Main.Background ? item.Text : "-"));
            Same($"{lights.Name} letters", string.Concat(turn.Around.Where(cell => cell.Place is ViewPlace.Neighbour or ViewPlace.Self).Select(cell => cell.Lights).Append(turn.Lights).Select(bits => ((bits & 1) != 0 ? "A" : "-") + ((bits & 2) != 0 ? "B" : "-"))), lit);
            // Sixteen columns: not watched, or slot, sent A and B, seen A and B of that season.
            Same($"{history.Name} columns", string.Join(" | ", Enumerable.Repeat("· · · · ·", 16 - brain.Turns.Count).Concat(brain.Turns.Select(HistoryColumn))), HistoryColumns(history));
            string said = string.Join(" ", lights.Items.Select(item => item.Text)); int season = turn.Season;
            Same($"{lights.Name} seasons", true, said.Contains($"Seen in season {season:N0} ") && said.Contains($"Sent in season {season:N0} ") && (season == 1 || said.Contains($"switched on in season {season - 1:N0};")) &&
                said.Contains(!decided ? "nothing was possible: no light" : turn.Survived ? $"neighbours could see it in season {season + 1:N0}" : "it died: nobody could see it") && said.Contains(turn.Genes[focus].InBounds ? $"blue frame: target of slot {focus + 1}" : $"slot {focus + 1} aims off the board"));
        }
    }

    /// <summary>The recorded turn next to everything that is written about it, for a check by someone else.</summary>
    private void SampleBrain(Main main, string what)
    {
        ViewOrganism organism = main.DisplayedFrame!.Selected; ViewBrainTurn turn = organism.Brain.LastLook; int focus = main.BrainTab.Canvases[0].Scene!.Focus;
        object Written(BrainCanvas canvas) => new { canvas = canvas.Name.ToString(), lines = canvas.Items.GroupBy(item => MathF.Round(item.Area.GetCenter().Y)).OrderBy(line => line.Key).Select(line => string.Join(" | ", line.OrderBy(item => item.Area.Position.X).Select(item => item.Text))).ToArray(), tooltips = canvas.Tips.Select(tip => tip.Text).ToArray() };
        measurements.Add(new
        {
            kind = "brain_sample", what, seed = 29, organism = organism.Id, frameSeason = main.DisplayedFrame.Season, focusSlot = focus + 1, lastTurn = new { organism.Brain.LastTurn.Season, Kind = organism.Brain.LastTurn.Kind.ToString() },
            shownTurn = new
            {
                turn.Season, Kind = turn.Kind.ToString(), turn.X, turn.Y, turn.Survived, turn.Genes, chosenSlot = turn.Slot + 1, turn.Lights, weightsOfFocus = turn.Weights.Skip(focus * 28).Take(28).ToArray(),
                lightWeights = Enumerable.Range(0, 8).Select(slot => new[] { turn.Weights[slot * 28 + 24], turn.Weights[slot * 28 + 25] }).ToArray(), sensorsOfFocus = turn.Sensors.Skip(focus * 16).Take(16).ToArray(), turn.Before, turn.Learned, turn.After, turn.Around, turn.Outcome
            },
            displayed = new { title = main.BrainTab.Title.Text, status = main.BrainTab.Status.Text, note = main.BrainTab.Note.Text, canvases = main.BrainTab.Canvases.Concat(main.BrainLarge.Canvases).Where(canvas => canvas.IsVisibleInTree()).Select(Written).ToArray() }
        });
    }

    // ---- A real world ----

    private async Task<ViewFrame> BrainLiveChecks()
    {
        GetTree().Root.Size = BrainWindow; Main main = await BrainWorld(LearningPolicy.Gp8, gpu ? 504 : 40); TabContainer tabs = BrainTabs; ScrollContainer scroll = main.BrainTab.Scroll;
        main.SetViewMode(ViewMode.Full3D); await Frames(2);
        Check("nothing selected: the tab invites to click and shows no numbers", main.BrainTab.Title.Text == "SEE AN ORGANISM THINK" && BrainSilent(main) && !main.BrainTab.LargerButton.Visible, main.BrainTab.Title.Text, false); await BrainCapture(main, "nothing");
        foreach (var (name, window) in new[] { ("1440x900", BrainWindow), ("1024x640", SmallWindow) }) { GetTree().Root.Size = window; await Frames(4); BrainTitles(tabs, name); }
        GetTree().Root.Size = BrainWindow; await Frames(3);

        ViewFrame frame = main.DisplayedFrame!; int Near(ViewCell cell) => Enumerable.Range(-1, 3).Sum(y => Enumerable.Range(-1, 3).Count(x => frame.Cells[(cell.Y + y) * 100 + cell.X + x].OrganismId.HasValue));
        ViewCell[] choice = frame.Cells.Where(cell => cell.OrganismId.HasValue && cell.X is > 10 and < 90 && cell.Y is > 10 and < 90).OrderByDescending(cell => Math.Min(Near(cell), 7)).Take(12).ToArray();
        await BrainPick(main, choice[0]); string first = $"#{choice[0].OrganismId}";
        Check("before the first turn the numbers of now are shown under that name, and Step season is asked for", main.BrainTab.Status.Text == $"Numbers of now, after season {frame.Season:N0}" && main.BrainTab.Note.Text.Contains("Press Step season") && BrainTexts(main).Contains("EIGHT NEURONS · NUMBERS OF NOW") &&
            main.DisplayedFrame!.Selected.Brain.Activations.All(value => main.BrainTab.Canvases[0].Items.Any(item => item.Text == Digits(value, true))) && !BrainTexts(main).Any(text => text.Contains("chosen") || text.StartsWith("Sum z")), string.Join(" | ", BrainTexts(main).Take(6)), false);
        await BrainCapture(main, "before_first_turn");
        await BrainSelectionChecks(main, tabs, choice, first);

        ViewFrame? decision = null; bool aged = false;
        foreach (ViewCell cell in choice)
        {
            ViewCell now = main.DisplayedFrame!.Cells[cell.Y * 100 + cell.X]; if (!now.OrganismId.HasValue) continue;
            await BrainPick(main, now);
            for (int i = 0; i < 12 && main.DisplayedFrame!.Selected!.IsAlive; i++)
            {
                await BrainStep(main); ViewBrain brain = main.DisplayedFrame.Selected.Brain; CompareBrain(main);
                if (brain.LastTurn.Kind == ViewTurnKind.Decision && brain.LastTurn.Survived) decision = main.DisplayedFrame;
                if (brain.LastTurn.Kind != ViewTurnKind.Aging || brain.LastLook == null || aged) continue;
                aged = true; await BrainCapture(main, "aging"); SampleBrain(main, "aging turn");
                Check("an aging turn is named and the last look keeps its own season", main.BrainTab.Note.Text.StartsWith($"Season {brain.LastTurn.Season:N0} was its aging turn: it did not look, chose nothing and sent no light.") && main.BrainTab.Status.Text == $"Decision of season {brain.LastLook.Season:N0}" && main.BrainTab.Canvases[3].Tips.Any(tip => tip.Text.Contains("This is known, not missing")), main.BrainTab.Note.Text, false);
            }
            if (aged && main.DisplayedFrame!.Selected!.IsAlive && main.DisplayedFrame.Selected.Brain.LastTurn.Kind == ViewTurnKind.Decision) break;
        }
        Check("a decision and an aging turn were really seen", decision != null && aged);
        main.FullView.SetPreset(Full3DPreset.Oblique);
        foreach (var (size, window) in new[] { ("1440x900", BrainWindow), ("1024x640", SmallWindow), ("1920x1080", WideWindow) })
        {
            GetTree().Root.Size = window; await Frames(4); scroll.ScrollVertical = 0; await BrainCapture(main, "tab_" + size);
            for (int page = 2; page < 8 && scroll.ScrollVertical + scroll.Size.Y < scroll.GetVScrollBar().MaxValue - 1; page++) { scroll.ScrollVertical += (int)scroll.Size.Y - 20; await BrainCapture(main, $"tab_{size}_scrolled{page}"); }
            await BrainLargerChecks(main, size);
        }
        GetTree().Root.Size = BrainWindow; await Frames(4);
        await BrainFocusChecks(main); await BrainCostChecks(main, tabs);

        // Everything written, against the turns: other organisms, other slots, both views, both sizes.
        Press(main.BrainTab.LargerButton); await Frames(3); int sampled = 0; bool lightSeen = false;
        ViewCell[] living = main.DisplayedFrame!.Cells.Where(cell => cell.OrganismId.HasValue).ToArray();
        foreach (ViewCell other in new[] { living.MinBy(cell => cell.X + cell.Y), living.MaxBy(cell => cell.X), living[living.Length / 2] })
        {
            ViewCell now = main.DisplayedFrame.Cells[other.Y * 100 + other.X]; if (!now.OrganismId.HasValue) continue; await BrainPick(main, now);
            for (int i = 0; i < 8 && main.DisplayedFrame.Selected.IsAlive; i++)
            {
                GetTree().Root.Size = i % 2 == 0 ? BrainWindow : SmallWindow; await BrainStep(main); await Frames(3); if (main.DisplayedFrame.Selected.Brain.LastLook == null) continue;
                BrainCanvas slots = main.BrainLarge.Canvases[0]; int slot = (i * 3 + 1) % 8; await ClickBrainSlot(main, slots, main.BrainLarge.Scroll, slot, false); CompareBrain(main);
                if (slots.Scene!.Focus != slot) brainFaults.Add($"click on slot {slot + 1} shows {slots.Scene.Focus + 1}");
                string clipped = BrainClipped(main); if (clipped.Length > 0) brainFaults.Add("cut off: " + clipped);
                if (i == 1) { SampleBrain(main, "decision"); sampled++; }
                await ClickBrainSlot(main, slots, main.BrainLarge.Scroll, slot, false);
            }
        }
        GetTree().Root.Size = BrainWindow; await Frames(4);

        // Someone who switches a light on: a neighbour whose light was seen, or whoever does it first.
        for (int tries = 0; tries < 60 && !lightSeen; tries++)
        {
            long? lamp = main.DisplayedFrame.Selected?.Brain?.LastLook?.Around.FirstOrDefault(cell => cell.Place == ViewPlace.Neighbour && cell.Lights != 0)?.OrganismId;
            ViewCell[] alive = main.DisplayedFrame.Cells.Where(cell => cell.OrganismId.HasValue).ToArray(); ViewCell next = alive.FirstOrDefault(cell => cell.OrganismId == lamp); if (!next.OrganismId.HasValue) next = alive[tries * 7919 % alive.Length];
            if (next.OrganismId != main.SelectedId) await BrainPick(main, next); await BrainStep(main);
            lightSeen = main.DisplayedFrame.Selected!.Brain.LastTurn is { Kind: ViewTurnKind.Decision, Survived: true, Lights: not 0 };
        }
        Check("an organism that switches a light on was found", lightSeen, null, false); CompareBrain(main); await BrainCapture(main, "light_larger"); SampleBrain(main, "sends a light"); sampled++;
        Key(Godot.Key.Escape); await Frames(3); Reveal(scroll, main.BrainTab.Canvases[2], 100); await BrainCapture(main, "light_tab");
        Check("every displayed number equals the recorded turn", brainTurnsCompared >= 20 && brainFaults.Count == 0, $"{brainTurnsCompared} turns compared; {brainFaults.Count} faults; {string.Join("; ", brainFaults.Take(8))}", false);
        Check("winners were seen that are not the highest activation of all", brainLowerWinners > 0, $"{brainLowerWinners} of {brainTurnsCompared}", false); Check("samples are in the report", sampled >= 3, null, false);

        await BrainDeath(main); await BrainRestart(main);
        await BrainRunning(viewer!); await viewer!.StopSimulationAsync(); viewer.QueueFree(); await Frames(2); return decision!;
    }

    private void BrainTitles(TabContainer tabs, string window)
    {
        TabBar bar = tabs.GetTabBar(); Font font = tabs.GetThemeFont("font"); int size = tabs.GetThemeFontSize("font_size"); string[] titles = Enumerable.Range(0, tabs.GetTabCount()).Select(tabs.GetTabTitle).ToArray();
        bool full = Enumerable.Range(0, titles.Length).All(i => bar.GetTabRect(i).Size.X >= font.GetStringSize(titles[i], HorizontalAlignment.Left, -1, size).X + 8 && bar.GetTabRect(i).End.X <= bar.Size.X + .5f);
        Check("four tabs in order with their full titles " + window, titles.SequenceEqual(new[] { "Organism", "Organism Brain", "Patterns", "Activity" }) && full && !bar.GetOffsetButtonsVisible() && Math.Abs(tabs.Size.X - 340) < 1, $"{string.Join(", ", titles)}; last ends at {bar.GetTabRect(titles.Length - 1).End.X} of {bar.Size.X}", false);
    }

    private async Task BrainSelectionChecks(Main main, TabContainer tabs, ViewCell[] choice, string first)
    {
        await BrainStep(main); await ClickBrainSlot(main, main.BrainTab.Canvases[0], main.BrainTab.Scroll, 4, false); bool pinned = main.BrainTab.Canvases[0].Scene is { Pinned: true, Focus: 4 };
        ViewCell second = main.DisplayedFrame!.Cells.First(cell => cell.OrganismId.HasValue && cell.OrganismId != choice[0].OrganismId && cell.X > 50); ViewFrame before = main.DisplayedFrame;
        main.SelectCell(second.X, second.Y); string[] texts = BrainTexts(main).ToArray();
        Check("a new selection clears the organism before it at once, before its own numbers arrive", ReferenceEquals(before, main.DisplayedFrame) && pinned && tabs.CurrentTab == 1 && texts.Contains($"ORGANISM #{second.OrganismId}") && texts.Contains("Fetching its brain…") && !texts.Any(text => text.Contains(first)) && BrainSilent(main), $"pinned={pinned}; " + string.Join(" | ", texts.Take(5)), false);
        await WaitFor(() => main.DisplayedFrame!.Selected?.Id == second.OrganismId, "second selection"); await Frames(2);
        Check("the picked slot does not go on to another organism", main.BrainTab.Canvases[0].Scene is { Pinned: false, State: BrainState.BeforeFirstTurn } && main.BrainTab.Title.Text.StartsWith($"ORGANISM #{second.OrganismId}"), main.BrainTab.Title.Text, false);
        ViewCell empty = main.DisplayedFrame.Cells.First(cell => !cell.OrganismId.HasValue && cell.X > 5); main.SelectCell(empty.X, empty.Y); await Frames(6);
        Check("an empty cell keeps the tab and shows that nobody is there", tabs.CurrentTab == 1 && main.BrainTab.Title.Text == $"CELL {empty.X}, {empty.Y}" && BrainSilent(main), main.BrainTab.Title.Text, false);
        var kept = new List<string>();
        foreach (int tab in new[] { 0, 2, 3, 1 }) { tabs.CurrentTab = tab; await Frames(2); main.SelectCell(tab % 2 == 0 ? second.X : empty.X, tab % 2 == 0 ? second.Y : empty.Y); await Frames(6); if (tabs.CurrentTab != (tab == 1 ? 1 : 0)) kept.Add($"from {tab} to {tabs.CurrentTab}"); }
        tabs.CurrentTab = 1; Check("a click keeps the open brain tab, and goes to Organism from every other tab", kept.Count == 0, string.Join(", ", kept), false);
    }

    private async Task BrainLargerChecks(Main main, string size)
    {
        BrainLargePanel large = main.BrainLarge; ScrollContainer scroll = main.BrainTab.Scroll; Rect2 board = large.GetParent<Godot.Control>().GetGlobalRect(); long? selected = main.SelectedId;
        scroll.ScrollVertical = 37; await Frames(2); int old = scroll.ScrollVertical; Press(main.BrainTab.LargerButton); await Frames(5);
        BrainCanvas lights = main.BrainTab.Canvases[2]; float gap = lights.GlobalPosition.Y - scroll.GlobalPosition.Y; bool end = scroll.ScrollVertical >= scroll.GetVScrollBar().MaxValue - scroll.GetVScrollBar().Page - 1;
        Check("the larger view covers the board and nothing else " + size, large.IsVisibleInTree() && large.GetGlobalRect().IsEqualApprox(board) && main.StepButton.IsVisibleInTree() && main.BrainTab.IsVisibleInTree(), $"{large.GetGlobalRect()} over {board}", false);
        Check("the tab goes to its lights while the larger view is open " + size, Math.Abs(gap) < 2 || gap > 0 && end, $"lights {gap} px below the top; end={end}", false);
        BrainCanvas inputs = large.Canvases[1]; string[] missing = BrainExplanation.SensorNames.Concat(Enumerable.Range(1, 8).Select(slot => $"Slot {slot} before")).Concat(new[] { "Inherited bias", "Learned bias", "→ light A", "→ light B" }).Where(name => inputs.Items.Count(item => item.Text == name) != 1).ToArray();
        Check("all 24 inputs, both biases and both lights are in the larger view " + size, missing.Length == 0 && large.Canvases.All(canvas => canvas.GetGlobalRect().Position.X >= board.Position.X && canvas.GetGlobalRect().End.X <= large.Scroll.GetGlobalRect().End.X - 6), string.Join(", ", missing) + "; " + string.Join(" ", large.Canvases.Select(canvas => canvas.GetGlobalRect().ToString())), false);
        if (size != "1024x640")
        {
            // Without scrolling: slots and inputs with their results in the larger view, lights and history in the tab.
            float bottom = large.Scroll.GetGlobalRect().End.Y, low = inputs.GlobalPosition.Y + inputs.Items.Max(item => item.Area.End.Y), slots = large.Canvases[0].GlobalPosition.Y + SlotRow(large.Canvases[0], 7) + 16, past = main.BrainTab.Canvases[3].GlobalPosition.Y + main.BrainTab.Canvases[3].Items.Max(item => item.Area.End.Y);
            Check("slots, inputs, results, lights and history are on the screen together " + size, low <= bottom + 1 && slots <= bottom && past <= scroll.GetGlobalRect().End.Y + 1, $"inputs end at {low}, slots at {slots} of {bottom}; history at {past} of {scroll.GetGlobalRect().End.Y}", false);
        }
        await BrainCapture(main, "larger_" + size);

        float zoom = main.FullView.Zoom; Vector2 focus = main.FullView.Focus;
        // On its contents and on its bare edges, where no other control would stop them.
        foreach (Vector2 at in new[] { board.Size * new Vector2(.5f, .55f), board.Size * new Vector2(.95f, .9f), board.Size * new Vector2(.3f, .97f), board.Size * new Vector2(.6f, .06f), new Vector2(4, board.Size.Y * .6f), new Vector2(board.Size.X * .5f, board.Size.Y - 3) }) { await BrainMouse(board.Position + at); await BrainMouse(board.Position + at, MouseButton.WheelUp); }
        await Frames(2); Check("clicks and the wheel on the larger view do not reach the board " + size, main.SelectedId == selected && main.FullView.Zoom == zoom && main.FullView.Focus == focus && large.Visible, $"selected {selected} to {main.SelectedId}; zoom {zoom} to {main.FullView.Zoom}", false);
        if (large.Canvases[0].Scene!.Pinned) await ClickBrainSlot(main, large.Canvases[0], large.Scroll, large.Canvases[0].Scene!.Focus, false);
        large.Scroll.ScrollVertical = 0;

        int season = main.DisplayedFrame!.Season; Press(main.StepButton); await WaitFor(() => main.DisplayedFrame!.Season == season + 1 && main.DisplayedFrame.Status == "Paused" && main.PendingCommand == 0, "step below the larger view", 60); await Frames(3); CompareBrain(main);
        Check("Step works while the larger view is open, and it follows " + size, large.Visible && large.Canvases[0].Scene!.Brain!.Season == season + 1, null, false);
        ViewMode mode = main.CurrentView; var views = new List<string>(); foreach (ViewMode other in AllViews) { main.SetViewMode(other); await Frames(2); if (!large.IsVisibleInTree() || !BoardOf(other).IsVisibleInTree()) views.Add(other.ToString()); }
        main.SetViewMode(mode); await Frames(2); Check("all views can be chosen below the larger view " + size, views.Count == 0 && main.SelectedId == selected, string.Join(", ", views), false);
        Key(Godot.Key.H); await Frames(4); bool alone = large.IsVisibleInTree() && !main.BrainTab.IsVisibleInTree(); await BrainCapture(main, $"larger_{size}_panels_hidden"); Key(Godot.Key.H); await Frames(5);
        Check("the larger view stays with hidden panels, and H brings them back " + size, alone && large.IsVisibleInTree() && main.BrainTab.IsVisibleInTree(), null, false);
        bool escape = size == "1440x900"; if (escape) Key(Godot.Key.Escape); else Press(large.CloseButton); await Frames(4);
        Check((escape ? "Escape" : "the close button") + " closes the larger view, and the tab goes back to its place " + size, !large.Visible && Math.Abs(scroll.ScrollVertical - old) <= 1 && old > 0 && main.BrainTab.LargerButton.Text == "Larger view", $"scroll {old} to {scroll.ScrollVertical}", false);
        Press(main.BrainTab.LargerButton); await Frames(4); scroll.ScrollVertical = 90; await Frames(3); int chosen = scroll.ScrollVertical; Press(main.BrainTab.LargerButton); await Frames(4);
        Check("a tab scrolled by the user stays where it is " + size, !large.Visible && scroll.ScrollVertical == chosen && chosen > 0, $"{chosen} to {scroll.ScrollVertical}", false);
    }

    private async Task BrainFocusChecks(Main main)
    {
        BrainCanvas slots = main.BrainTab.Canvases[0]; ScrollContainer scroll = main.BrainTab.Scroll; for (int i = 0; i < 9 && main.DisplayedFrame!.Selected.Brain.LastTurn.Kind != ViewTurnKind.Decision; i++) await BrainStep(main);
        int winner = slots.Scene!.Turn!.Slot, node = (winner + 3) % 8, row = (winner + 5) % 8; bool follows = slots.Scene.Focus == winner && !slots.Scene.Pinned;
        await ClickBrainSlot(main, slots, scroll, node, true); bool byNode = slots.Scene!.Focus == node && slots.Scene.Pinned && Named(main.BrainTab.Canvases[1], text => text.StartsWith("SLOT ")).Text.StartsWith($"SLOT {node + 1} ");
        await ClickBrainSlot(main, slots, scroll, row, false); bool byRow = slots.Scene!.Focus == row && slots.Scene.Pinned;
        Check("a slot is focused by a click on its circle and on its row", follows && byNode && byRow, $"follows={follows}; circle={byNode}; row={byRow}", false);
        if (gpu)
        {
            scroll.ScrollVertical = 0; await Frames(4); using Image image = GetViewport().GetTexture().GetImage(); Vector2 At(int slot, float x) => slots.GlobalPosition + new Vector2(x, SlotRow(slots, slot));
            bool Near(Vector2 at, Color wanted) => Enumerable.Range(-2, 5).Any(x => { Color seen = image.GetPixelv(new Vector2I((int)at.X + x, (int)at.Y)); return Math.Abs(seen.R - wanted.R) + Math.Abs(seen.G - wanted.G) + Math.Abs(seen.B - wanted.B) < .25f; });
            Color gold = Main.Warm, blue = new("7fb2ff"); var ring = (Near(At(winner, 53), gold), Near(At(row, 53), gold)); var frame = (Near(At(winner, slots.Size.X - 1), blue), Near(At(row, slots.Size.X - 1), blue));
            Check("the chosen slot has a gold ring and the inspected one a blue frame", ring == (true, false) && frame == (false, true), $"gold ring: chosen {ring.Item1}, inspected {ring.Item2}; blue frame: chosen {frame.Item1}, inspected {frame.Item2}", false);
            await BrainCapture(main, "tab_other_slot");
        }
        await BrainStep(main); bool stays = slots.Scene!.Focus == row; await ClickBrainSlot(main, slots, scroll, row, false);
        Check("a picked slot stays over a new season, and a second click follows the choice again", stays && !slots.Scene!.Pinned && slots.Scene.Focus == Math.Max(0, slots.Scene.Turn!.Slot), null, false);
        await ClickBrainSlot(main, slots, scroll, 2, true); Press(main.BrainTab.LargerButton); await Frames(4); BrainCanvas big = main.BrainLarge.Canvases[0]; bool same = big.Scene!.Focus == 2; await ClickBrainSlot(main, big, main.BrainLarge.Scroll, 6, true);
        Check("tab and larger view share the focused slot", same && slots.Scene!.Focus == 6 && big.Scene!.Focus == 6, null, false); await ClickBrainSlot(main, big, main.BrainLarge.Scroll, 6, true); Key(Godot.Key.Escape); await Frames(3);
    }

    private async Task BrainCostChecks(Main main, TabContainer tabs)
    {
        BrainCanvas[] all = main.BrainTab.Canvases.Concat(main.BrainLarge.Canvases).ToArray(); (int, int) Count() => (all.Sum(canvas => canvas.BuildCount), all.Sum(canvas => canvas.DrawCount));
        await Frames(4); var before = Count(); await Frames(30); Check("an unchanged tab is neither built nor drawn again", Count() == before, $"{before} to {Count()}", false);
        tabs.CurrentTab = 0; await Frames(3); before = Count(); for (int i = 0; i < 3; i++) await BrainStep(main); await Frames(3); bool tab = Count() == before; tabs.CurrentTab = 1; await Frames(3);
        main.RightButton.ButtonPressed = false; await Frames(3); var hidden = Count(); for (int i = 0; i < 3; i++) await BrainStep(main); await Frames(3); bool panel = Count() == hidden; main.RightButton.ButtonPressed = true; await Frames(4);
        Check("a hidden tab costs nothing, behind another tab and with the right side hidden", tab && panel && ReferenceEquals(main.BrainTab.Canvases[0].Scene!.Organism, main.DisplayedFrame!.Selected), $"behind another tab={tab}, right side hidden={panel}; another tab {before}; hidden {hidden}; shown again {Count()}", false);
        foreach (bool large in new[] { false, true })
        {
            if (large) { Press(main.BrainTab.LargerButton); await Frames(4); }
            var build = new List<double>(); var draw = new List<double>(); BrainCanvas slots = main.BrainTab.Canvases[0];
            // Real new seasons, so that new numbers have to be written.
            for (int i = 0; i < 24; i++)
            {
                if (!main.DisplayedFrame!.Selected.IsAlive) await BrainPick(main, main.DisplayedFrame.Cells.First(cell => cell.OrganismId.HasValue && cell.X > 50));
                await BrainStep(main); await Frames(2); build.Add(main.LastBrainMilliseconds); draw.Add(all.Where(canvas => canvas.IsVisibleInTree()).Sum(canvas => canvas.LastDrawMilliseconds));
            }
            build.Sort(); draw.Sort(); measurements.Add(new { kind = "brain_update_cost", views = large ? "tab and larger view" : "tab", window = GetTree().Root.Size.ToString(), updates = build.Count, medianBuildMilliseconds = build[12], p95BuildMilliseconds = build[22], medianDrawCallMilliseconds = draw[12], p95DrawCallMilliseconds = draw[22], excludes = "GPU time", configuration = "Debug" });
            Check(large ? "one update of the tab and the larger view costs little" : "one update of the tab costs little", build[12] + draw[12] < 16, $"build median {build[12]:0.00}, p95 {build[22]:0.00} ms; draw calls median {draw[12]:0.00}, p95 {draw[22]:0.00} ms", false);
            if (large) { Key(Godot.Key.Escape); await Frames(3); }
        }
    }

    private async Task BrainDeath(Main main)
    {
        bool died = false;
        for (int tries = 0; tries < 40 && !died; tries++)
        {
            ViewCell[] alive = main.DisplayedFrame!.Cells.Where(cell => cell.OrganismId.HasValue).ToArray(); await BrainPick(main, alive[(tries * 6271 + 13) % alive.Length]);
            for (int i = 0; i < 10 && !died; i++) { await BrainStep(main); died = !main.DisplayedFrame.Selected.IsAlive; }
        }
        if (!died) { Check("a death was seen", !gpu, "none in this small world", false); return; }
        await BrainCapture(main, "death"); string title = main.BrainTab.Title.Text; long? id = main.SelectedId; int turns = main.BrainTab.Canvases[0].Scene!.Brain!.Turns.Count; await BrainStep(main);
        Check("a dead organism is named as dead, keeps its last seasons and is not replaced by who comes next", title == $"ORGANISM #{id}  ·  died" && main.BrainTab.Title.Text == title && main.SelectedId == id && main.BrainTab.Canvases[0].Scene!.Brain!.Turns.Count == turns && BrainTexts(main).Contains("Now: it is dead and shows no light."), $"{title}, then {main.BrainTab.Title.Text}; {main.BrainTab.Note.Text}", false);
    }

    private async Task BrainRestart(Main main)
    {
        await main.StopSimulationAsync(); main.QueueFree(); await Frames(2); main = await BrainWorld(LearningPolicy.Gp8, 0); ViewCell cell = main.DisplayedFrame!.Cells.First(one => one.OrganismId.HasValue);
        await BrainPick(main, cell); for (int i = 0; i < 3; i++) await BrainStep(main); bool followed = main.BrainTab.Canvases[0].Scene!.Brain!.Turns.Count == 3; long run = main.DisplayedFrame.RunId;
        Press(main.BrainTab.LargerButton); await Frames(3); await BrainStep(main); bool open = main.BrainLarge.Visible;
        main.RestartButton.EmitSignal(Button.SignalName.Pressed); await WaitFor(() => main.DisplayedFrame!.RunId != run && main.DisplayedFrame.Status == "Paused" && main.PendingCommand == 0, "brain restart", 20); await Frames(2);
        Check("a new run closes the larger view, a step does not", open && !main.BrainLarge.Visible && main.BrainTab.LargerButton.Text == "Larger view", $"open before={open}, after={main.BrainLarge.Visible}", false);
        bool cleared = main.BrainTab.Title.Text == "SEE AN ORGANISM THINK" && BrainSilent(main); ViewCell again = main.DisplayedFrame.Cells[cell.Y * 100 + cell.X]; await BrainPick(main, again); BrainScene scene = main.BrainTab.Canvases[0].Scene!;
        Check("after a restart the same ID begins without its old seasons", followed && cleared && again.OrganismId == cell.OrganismId && scene.State == BrainState.BeforeFirstTurn && scene.Brain!.Turns.Count == 0 && !scene.Pinned, $"cleared={cleared}; ID {cell.OrganismId} and {again.OrganismId}; {scene.State}", false);
    }

    private async Task BrainRunning(Main main)
    {
        BrainCanvas slots = main.BrainTab.Canvases[0]; int builds = slots.BuildCount, season = main.DisplayedFrame!.Season; Press(main.RunButton); await Delay(3); int during = slots.BuildCount - builds;
        Press(main.PauseButton); await WaitFor(() => main.DisplayedFrame!.Status == "Paused" && main.PendingCommand == 0, "pause", 20); await Frames(2); int passed = main.DisplayedFrame!.Season - season;
        Check("while seasons fly by the tab follows at most four times a second, and a pause shows the last season", passed > during && during is >= 4 and <= 14 && ReferenceEquals(slots.Scene!.Organism, main.DisplayedFrame.Selected), $"{passed} seasons, {during} updates in 3 s", false);
    }

    // ---- Turns that are too rare to wait for: a real one, changed by hand ----

    private async Task BrainMadeUpTurns(ViewFrame real)
    {
        viewer = NewViewer(true); Main main = viewer; BrainTabs.CurrentTab = 1; await Frames(3); ViewOrganism organism = real.Selected; ViewBrain brain = organism.Brain; ViewBrainTurn turn = brain.LastLook; long run = 5000;
        Check("before a world is ready the tab says so", main.BrainTab.Title.Text == "NO WORLD YET" && BrainSilent(main), main.BrainTab.Title.Text, false);
        async Task<string> Show(ViewBrain changed, bool alive = true, string? capture = null)
        {
            var written = new List<string>();
            foreach (Vector2I window in new[] { BrainWindow, SmallWindow })
            {
                GetTree().Root.Size = window; main.DisplayFrame(real with { RunId = run++, Selected = organism with { Brain = changed, IsAlive = alive } }, true); await Frames(3); if (!main.BrainLarge.Visible) Press(main.BrainTab.LargerButton); await Frames(4);
                string clipped = BrainClipped(main); if (clipped.Length > 0) written.Add("CUT OFF " + clipped); written.AddRange(BrainTexts(main));
                if (capture != null && window == BrainWindow) await BrainCapture(main, capture);
            }
            return string.Join(" ", written);
        }
        string Start(string text) => text.Contains("CUT OFF") ? text[text.IndexOf("CUT OFF")..][..200] : text[..Math.Min(300, text.Length)];
        ViewBrain With(params ViewBrainTurn[] turns) => brain with { Turns = turns };
        ViewBrainTurn stuck = turn with { Kind = ViewTurnKind.NoEligibleGene, Slot = -1, Lights = 0, Outcome = null!, After = turn.Before, Genes = turn.Genes.Select(gene => gene with { Eligible = false }).ToArray() };
        string text = await Show(With(turn with { Season = turn.Season - 1 }, stuck), true, "no_possible_action_made_up");
        Check("made up, no possible action: it says so and adds nothing up", text.Contains("it looked, but nothing was possible") && text.Contains("nothing was possible: no light") && text.Contains("×") && !text.Contains("Sum z") && !text.Contains("★") && !text.Contains("CUT OFF") && main.BrainTab.Canvases[0].Tips.Where(tip => tip.Text.StartsWith("Slot ")).All(tip => tip.Text.Contains("Nothing was possible in this season, so it kept its earlier activation.") && !tip.Text.Contains("counts for the lights")), Start(text), false);
        float[] none = System.Array.Empty<float>(); ViewBrainTurn silent = new(turn.Season + 1, ViewTurnKind.AgeLimit, turn.X, turn.Y, false, System.Array.Empty<ViewBrainGene>(), none, none, none, none, none, -1, 0, System.Array.Empty<ViewLight>(), null!);
        text = await Show(With(turn, silent), false);
        Check("made up, highest age: it died before it looked, and the last look keeps its season", text.Contains("it had reached the highest age and died before it looked") && text.Contains($"in season {turn.Season:N0}") && text.Contains("·  died") && !text.Contains("CUT OFF"), Start(text), false);
        ViewBrainTurn unknown = silent with { Kind = ViewTurnKind.Unknown, Survived = true }; text = await Show(With(turn, unknown), true, "not_recorded_made_up"); BrainCanvas history = main.BrainTab.Canvases[3];
        float last = history.Items.Where(item => item.Align == HorizontalAlignment.Center).Max(item => item.Area.Position.X); string[] column = history.Items.Where(item => item.Align == HorizontalAlignment.Center && item.Area.Position.X == last).Select(item => item.Text).ToArray();
        string about = history.Tips.Single(tip => tip.Text.StartsWith($"Season {unknown.Season:N0}:")).Text;
        Check("made up, a season that was not recorded: a mark of its own, and no word about aging, death or lights that were off", column.SequenceEqual(new[] { "?" }) && about.EndsWith("not recorded. Nobody saw what it did or whether it sent light.") && main.BrainTab.Note.Text == $"Season {unknown.Season:N0} was not recorded: nobody saw what it did or whether it sent light. Below is its last look, in season {turn.Season:N0}." && main.BrainTab.Status.Text == $"Decision of season {turn.Season:N0}" && !text.Contains("CUT OFF"), $"{string.Join(" ", column)}; {about}; {main.BrainTab.Note.Text}", false);
        text = await Show(With(silent with { Kind = ViewTurnKind.Aging, Survived = true }));
        Check("made up, the first watched season is an aging turn: no numbers of a decision", text.Contains("was its aging turn") && text.Contains("No decision was watched yet") && !text.Contains("Sum z") && !text.Contains("CUT OFF"), Start(text), false);
        text = await Show(With(turn with { Outcome = turn.Outcome with { StaleCredit = true, Learned = false } }));
        Check("made up, gene changed during the season: the result taught nothing", text.Contains("result taught nothing") && !text.Contains("CUT OFF"), Start(text), false);
        text = await Show(With(turn with { Outcome = turn.Outcome with { Status = "committed", WentThrough = false } }));
        Check("made up, carried out without a result: it does not contradict itself", text.Contains("It was carried out, but brought nothing, so the learning rule counts it as not gone through.") && !text.Contains("did not go through") && !text.Contains("CUT OFF"), Start(text), false);
        text = await Show(With(turn with { Genes = turn.Genes.Select((gene, slot) => slot == turn.Slot ? gene with { InBounds = false, TargetX = -1, TargetY = -1, TargetId = null } : gene).ToArray() }));
        Check("made up, a target off the board: no blue frame is promised", text.Contains($"slot {turn.Slot + 1} aims off the board") && !text.Contains("blue frame") && !text.Contains("CUT OFF"), Start(text), false);
        // Three ways a gene can differ from the shown turn. Only the weights tell a new gene from a turned one.
        int own = turn.Slot; string otherTarget = turn.Genes.Select(gene => gene.Target).First(target => target != organism.Genes[own].Target);
        ViewBrain Now(bool newWeights, string? name, string? target) => With(turn with { Genes = turn.Genes.Select((gene, slot) => slot == own ? gene with { Name = name ?? organism.Genes[own].Name, Target = target ?? organism.Genes[own].Target } : gene).ToArray() }) with
            { Weights = turn.Weights.Select((weight, k) => newWeights && k == own * 28 + 5 ? weight + .25f : weight).ToArray() };
        string SlotTip() => main.BrainTab.Canvases[0].Tips.Single(tip => tip.Text.StartsWith($"Slot {own + 1}:")).Text; string present = $"{organism.Genes[own].Name} {Main.Target(organism.Genes[own].Target)}";
        text = await Show(Now(true, "Older gene", otherTarget));
        Check("made up, a replaced gene: the shown gene is the one of the decision, and the new one has new weights", text.Contains("Older gene") && text.Contains("Since then this slot has a new gene: Older gene") && text.Contains($"→ {present}. Its weights are new, not the ones above.") && !text.Contains("has turned") && SlotTip().Contains("new gene with new weights: " + present) && !text.Contains("CUT OFF"), Start(text), false);
        text = await Show(Now(true, null, null));
        Check("made up, a gene replaced by one with the same action and target is still a new gene", text.Contains($"Since then this slot has a new gene: {present} → {present}. Its weights are new") && SlotTip().Contains("new gene with new weights") && !text.Contains("CUT OFF"), Start(text), false);
        text = await Show(Now(false, null, otherTarget));
        Check("made up, a turned gene keeps its weights and is not called new", text.Contains($"Since then this gene has turned to {Main.Target(organism.Genes[own].Target)}. It keeps the weights above, but forgot its activation and learned bias.") && !text.Contains("new gene") && SlotTip().Contains("It keeps its weights") && !SlotTip().Contains("new gene") && !text.Contains("CUT OFF"), Start(text), false);
        text = await Show(Now(false, null, null));
        Check("made up, an unchanged gene: nothing is said about a change", !text.Contains("Since then") && !SlotTip().Contains("Since then"), Start(text), false);
        float[] tiny = turn.Before.ToArray(); tiny[0] = .0004f; tiny[1] = -.00001f; tiny[2] = 0; text = await Show(With(turn with { Before = tiny }));
        Check("made up, tiny numbers: only an exact zero is written as zero", text.Contains("0.0004") && text.Contains("−<0.0001") && !text.Contains("CUT OFF"), Start(text), false);
        main.QueueFree(); await Frames(2);
    }

    // ---- Rules without a brain ----

    private async Task BrainNoNetwork(LearningPolicy rule, string name)
    {
        GetTree().Root.Size = BrainWindow; Main main = await BrainWorld(rule, 8); await BrainPick(main, main.DisplayedFrame!.Cells.First(cell => cell.OrganismId.HasValue)); await BrainStep(main);
        Check($"{name}: names the rule, says that there is no network and where brains are", main.BrainTab.Title.Text == "NO NEURAL NETWORK HERE" && main.BrainTab.Status.Text.Contains($"\"{name}\"") && main.BrainTab.Note.Text.Contains("New simulation… → Learning → GP8 brains (experimental)") && BrainSilent(main) && !main.BrainTab.LargerButton.Visible, main.BrainTab.Status.Text, false);
        await BrainCapture(main, rule == LearningPolicy.RepairedLegacy ? "legacy" : "exploratory"); await main.StopSimulationAsync(); main.QueueFree(); await Frames(2); viewer = null;
    }
}

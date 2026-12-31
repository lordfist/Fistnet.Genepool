using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using Godot;
using DnaCommon = Fistnet.Genepool.Dna.Common;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>
/// The species ID and its square in the panels, and one species highlighted from there in every view. The expected IDs are the digits
/// written here or packed in the cells, not what the code that names species says.
/// </summary>
public partial class VerificationRunner
{
    // Most common first: three species that once looked alike, black DNA, the longest description, and others.
    private static readonly string[] PaletteCommon = { "14211425", "14212424", "14212421", "00000000", "22222222", "01234567", "76543210", "77777777", "11111111", "33333333", "44444444", "55555555", "66666666" };
    // A single organism, so it is never in the list of twelve. One action away from the first species.
    private const string PaletteRare = "14211424";
    private const string PaletteOn = "Highlighted · click again to clear", PaletteOff = "Click to highlight this species";
    private static readonly string[] PaletteActions = { "Eat reserves", "Move", "Gather local food", "Attack", "Reproduce", "Mutate", "Heal", "Infect" };

    private async Task PaletteChecks()
    {
        await PalettePanels();
        await PaletteHighlight();
        await PaletteLost();
        await PaletteOldKeys();
        await PaletteRoom();
        await PaletteHeld();
        if (gpu) await PalettePictures();
        viewer!.QueueFree(); await Frames(2);
        await PaletteWorld();
    }

    // ---- Tools ----

    private static string PaletteKey(string digits) => string.Join(",", digits.ToCharArray());
    private static string PaletteDigits(ViewCell cell) => Convert.ToString(cell.ColorArgb & 0xFFFFFF, 8).PadLeft(8, '0');
    private static string PaletteText(Color color) => "#" + color.ToHtml(false);
    private static string PaletteColor(string digits) => $"#{SpeciesDisplay.Argb(Convert.ToInt32(digits, 8)) & 0xFFFFFF:x6}";
    private static ViewCell PaletteCell(ViewCell cell, string digits) => cell with { ColorArgb = unchecked((int)0xFF000000) | Convert.ToInt32(digits, 8), PatternKey = PaletteKey(digits) };

    /// <summary>A world of fourteen species. The selected organism is the only one of the rare species.</summary>
    private static ViewFrame PaletteFixture(long run, int season = 64)
    {
        ViewFrame frame = ViewerFixtures.Create(3000, season, run); int next = 0;
        string[] order = PaletteCommon.SelectMany((digits, place) => Enumerable.Repeat(digits, PaletteCommon.Length - place)).ToArray();
        ViewCell[] cells = frame.Cells.Select(cell => !cell.OrganismId.HasValue ? cell : PaletteCell(cell, cell.OrganismId == frame.Selected.Id ? PaletteRare : order[next++ % order.Length])).ToArray();
        return PaletteCounted(frame with { Selected = PaletteOrganism(frame.Selected, PaletteRare) }, cells);
    }

    /// <summary>The organism as one of this species: its genes spell the ID, and its actions come from slots that have them.</summary>
    private static ViewOrganism PaletteOrganism(ViewOrganism organism, string digits) => organism with
    {
        Pattern = PaletteKey(digits), Genes = System.Array.AsReadOnly(digits.Select((digit, slot) => new ViewGene(slot, PaletteActions[digit - '0'], slot % 2 == 0 ? "Self" : "MiddleRight", digit - '0')).ToArray()),
        Trace = System.Array.AsReadOnly(organism.Trace.Select(action =>
        {
            int type = System.Array.FindIndex(PaletteActions, name => name.StartsWith(action.Action, StringComparison.Ordinal)); return action with { Action = PaletteActions[type], Slot = digits.IndexOf((char)('0' + type)) };
        }).ToArray())
    };

    /// <summary>The frame with these cells and the list of species that belongs to them.</summary>
    private static ViewFrame PaletteCounted(ViewFrame frame, ViewCell[] cells) => frame with
    {
        Cells = System.Array.AsReadOnly(cells), Population = cells.Count(cell => cell.OrganismId.HasValue),
        Patterns = System.Array.AsReadOnly(cells.Where(cell => cell.OrganismId.HasValue).GroupBy(cell => cell.PatternKey).OrderByDescending(group => group.Count()).Take(12)
            .Select(group => new ViewPattern(group.Key, string.Join(" → ", group.Key.Split(',').Select(digit => PaletteActions[int.Parse(digit)])), group.Count())).ToArray())
    };

    private static int PaletteLiving(ViewFrame frame, string digits) => frame.Cells.Count(cell => cell.OrganismId.HasValue && PaletteDigits(cell) == digits);

    private Button[] PaletteCards() => Control<VBoxContainer>("PatternList").GetChildren().OfType<Button>().ToArray();
    private static Label[] PaletteLabels(Node parent) => parent.FindChildren("*", nameof(Label), true, false).OfType<Label>().ToArray();
    private static string PaletteLabel(Node card, string name) => (card.FindChild(name, true, false) as Label)?.Text ?? "";

    private static StyleBoxFlat? PaletteSquare(Node parent) => parent.FindChild("Swatch", true, false) is Panel { Visible: true } panel ? panel.GetThemeStylebox("panel") as StyleBoxFlat : null;

    private static void PaletteSquareIs(List<string> faults, string what, Node parent, string digits, bool outlined)
    {
        if (PaletteSquare(parent) is not { } box) { faults.Add(what + " is missing"); return; }
        Gp16Equal(faults, what, PaletteColor(digits), PaletteText(box.BgColor));
        Gp16Equal(faults, what + ", white outline", outlined, box.BorderWidthLeft == 2 && box.BorderWidthTop == 2 && box.BorderColor == Colors.White);
    }

    /// <summary>Everything that names or shows the highlighted species, or that shows none.</summary>
    private void PaletteShows(List<string> faults, string when, string? digits, int living = 0)
    {
        Main main = viewer!; string? key = digits == null ? null : PaletteKey(digits);
        foreach (var (name, found) in new[] { ("panels", main.HighlightedPattern), ("Original 2D", main.BoardView.HighlightedPattern), ("Habitat", main.DepthView.HighlightedPattern), ("Full 3D", main.FullView.HighlightedPattern), ("minimap", main.Minimap.HighlightedPattern) })
            Gp16Equal(faults, $"{when}: species of {name}", key, found);
        if (main.CurrentView == ViewMode.Original2D && main.BoardView.Layer != BoardLayer.Food) Gp16Equal(faults, $"{when}: organisms with a light surround", living, main.BoardView.HighlightInstanceCount);
        Gp16Equal(faults, $"{when}: bar visible", digits != null, main.HighlightBar.IsVisibleInTree());
        foreach (Button card in PaletteCards()) Gp16Equal(faults, $"{when}: row {PaletteLabel(card, "SpeciesId")} says highlighted", digits != null && PaletteLabel(card, "SpeciesId") == "S-" + digits, PaletteLabels(card).Any(label => label.Text == "highlighted"));
        if (digits == null) return;
        Gp16Equal(faults, $"{when}: text of the bar", $"S-{digits} highlighted   ·   {(living == 0 ? "none living" : $"{living:N0} living")}", Control<Label>("HighlightLabel").Text);
        PaletteSquareIs(faults, $"{when}: square of the bar", main.HighlightBar, digits, true);
    }

    private void PaletteInspector(List<string> faults, string when, string digits, bool highlighted)
    {
        string text = viewer!.InspectorText.GetParsedText(); int age = text.IndexOf("Sequence age", StringComparison.Ordinal), id = text.IndexOf("S-" + digits, StringComparison.Ordinal), health = text.IndexOf("Health ", StringComparison.Ordinal);
        if (age < 0 || id < age || health < id) faults.Add($"{when}: S-{digits} is not between age and health; found at {id}, age at {age}, health at {health}");
        for (int slot = 0; slot < digits.Length; slot++) if (!text.Contains($" {slot + 1}  {PaletteActions[digits[slot] - '0']}  ")) faults.Add($"{when}: slot {slot + 1} of S-{digits} is not shown as {PaletteActions[digits[slot] - '0']}");
        Gp16Says(faults, $"{when}: Organism tab", text, highlighted ? PaletteOn : PaletteOff); Gp16Equal(faults, $"{when}: Organism tab says the opposite too", false, text.Contains(highlighted ? PaletteOff : PaletteOn));
        using Image? square = viewer.InspectorSwatch?.GetImage(); if (square == null) { faults.Add($"{when}: no square in the Organism tab"); return; }
        Gp16Equal(faults, $"{when}: square of the Organism tab", PaletteColor(digits), PaletteText(square.GetPixel(square.GetWidth() / 2, square.GetHeight() / 2)));
        Gp16Equal(faults, $"{when}: edge of that square", highlighted ? "#ffffff" : PaletteColor(digits), PaletteText(square.GetPixel(0, 0)));
    }

    /// <summary>A place in the text of the Organism tab, on the line with these words, from the text's own layout.</summary>
    private Vector2 PalettePlace(string words, float x)
    {
        RichTextLabel text = viewer!.InspectorText; int at = text.GetParsedText().IndexOf(words, StringComparison.Ordinal); if (at < 0) throw new InvalidOperationException($"The Organism tab does not say '{words}'.");
        return text.GlobalPosition + new Vector2(x, text.GetLineOffset(text.GetCharacterLine(at)) - (float)text.GetVScrollBar().Value + 10);
    }

    /// <summary>The ID itself: after the word, the square of 16 and the first letters.</summary>
    private Vector2 PaletteIdPlace(string digits)
    {
        RichTextLabel text = viewer!.InspectorText; float Width(string part) => text.GetThemeFont("normal_font").GetStringSize(part, HorizontalAlignment.Left, -1, text.GetThemeFontSize("normal_font_size")).X;
        return PalettePlace("S-" + digits, Width("Species  ") + 16 + Width(" S-14"));
    }

    private async Task PaletteClick(string words, float x) { await BrainMouse(PalettePlace(words, x)); await Frames(1); }
    private async Task PaletteClickId(string digits) { await BrainMouse(PaletteIdPlace(digits)); await Frames(1); }

    /// <summary>One event of the left button, or with null a move while it is down, through the window's own input.</summary>
    private void PaletteMouse(Vector2 at, bool? pressed)
    {
        InputEventMouse input = pressed is { } down ? new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down } : new InputEventMouseMotion();
        input.ButtonMask = pressed == false ? 0 : MouseButtonMask.Left; input.Position = input.GlobalPosition = at;
        if (gpu) { Input.ParseInputEvent(input); Input.FlushBufferedEvents(); } else GetViewport().PushInput(input, true);
    }

    /// <summary>The panels of a live world follow at most twice a second. Waits until they show the present season, and these words in the Organism tab.</summary>
    private async Task PaletteFollows(string words = "")
    {
        Main main = viewer!; Label season = Control<Label>("StatisticsLabel");
        await WaitFor(() => season.Text.Contains($"Season {main.DisplayedFrame!.Season:N0} ") && main.InspectorText.GetParsedText().Contains(words), $"panels at the present season, saying '{words}'", 5); await Frames(2);
    }

    private static double PaletteContrast(Color a, Color b)
    {
        static double Linear(float part) => part <= .04045f ? part / 12.92 : Math.Pow((part + .055) / 1.055, 2.4);
        static double Light(Color color) => .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B) + .05;
        return Math.Max(Light(a), Light(b)) / Math.Min(Light(a), Light(b));
    }

    // ---- A made up world ----

    private async Task PalettePanels()
    {
        Main main = viewer!; GetTree().Root.Size = BrainWindow; BrainTabs.CurrentTab = 0; ViewFrame frame = PaletteFixture(900); main.DisplayFrame(frame, true); await Frames(4);
        var faults = new List<string>(); PaletteInspector(faults, "nothing highlighted", PaletteRare, false); PaletteShows(faults, "nothing highlighted", null);
        Button[] cards = PaletteCards(); Gp16Equal(faults, "rows", 12, cards.Length);
        for (int i = 0; i < cards.Length; i++)
        {
            string digits = PaletteCommon[i], row = $"row {i + 1}"; ViewPattern pattern = frame.Patterns[i];
            Gp16Equal(faults, "ID of " + row, "S-" + digits, PaletteLabel(cards[i], "SpeciesId")); PaletteSquareIs(faults, "square of " + row, cards[i], digits, false);
            Gp16Says(faults, "count of " + row, PaletteLabel(cards[i], "SpeciesCount"), $"{PaletteLiving(frame, digits):N0} organisms"); Gp16Equal(faults, "actions of " + row, pattern.Description, PaletteLabel(cards[i], "SpeciesActions"));
            Gp16Says(faults, "tooltip of " + row, cards[i].TooltipText, "S-" + digits + "\n" + pattern.Description);
        }
        Check("palette: the Organism tab has the ID and its square between age and health, and each row its own, with the count and all eight actions", faults.Count == 0, string.Join("; ", faults.Take(6)), false);

        faults.Clear(); Color[] shown = cards.Take(4).Select(card => PaletteSquare(card)?.BgColor ?? Colors.Black).ToArray(); string list = string.Join(" ", shown.Select(PaletteText));
        for (int i = 0; i < 4; i++)
        {
            for (int j = i + 1; j < 4; j++)
            {
                double apart = new Vector3(shown[i].R - shown[j].R, shown[i].G - shown[j].G, shown[i].B - shown[j].B).Length(), wanted = j < 3 ? .6 : .25;
                if (apart < wanted) faults.Add($"{PaletteCommon[i]} and {PaletteCommon[j]} are only {apart:0.00} apart, expected {wanted}");
            }
            if (PaletteContrast(shown[i], Main.Surface) < 3) faults.Add($"{PaletteCommon[i]} is too dark for the panel: {PaletteContrast(shown[i], Main.Surface):0.0}");
        }
        Check("palette: the three species that once looked alike have clearly different squares, and black DNA has a bright one", faults.Count == 0, list + "; " + string.Join("; ", faults), false);

        faults.Clear(); main.DisplayFrame(frame with { RunId = 901, Selected = null! }, true); await Frames(2); string general = main.InspectorText.GetParsedText();
        foreach (string words in new[] { "S-14211425", "same color in every view and every world", "different species can look alike", "Click a species ID" }) Gp16Says(faults, "general text", general, words);
        Check("palette: the general text explains the ID, the color and the highlight", faults.Count == 0, string.Join("; ", faults), false);
    }

    private async Task PaletteHighlight()
    {
        Main main = viewer!; ViewFrame frame = PaletteFixture(902); main.DisplayFrame(frame, true); main.SetViewMode(ViewMode.HabitatAngled); BrainTabs.CurrentTab = 0; await Frames(4); var faults = new List<string>();
        await PaletteClick("Position ", 40); PaletteShows(faults, "click beside the ID", null);
        await PaletteClickId(PaletteRare); PaletteShows(faults, "click on the ID", PaletteRare, 1); PaletteInspector(faults, "click on the ID", PaletteRare, true);
        foreach (ViewMode mode in AllViews) { main.SetViewMode(mode); await Frames(2); PaletteShows(faults, "then " + mode, PaletteRare, 1); PaletteInspector(faults, "then " + mode, PaletteRare, true); }
        main.SetViewMode(ViewMode.Original2D); main.DisplayFrame(frame with { Season = 65 }, true); await Frames(2); PaletteShows(faults, "next season", PaletteRare, 1); Gp16Equal(faults, "organism still selected", frame.Selected.Id, main.SelectedId);
        await PaletteClickId(PaletteRare); PaletteShows(faults, "second click on the ID", null); PaletteInspector(faults, "second click on the ID", PaletteRare, false);
        await PaletteClick(PaletteOff, 60); PaletteShows(faults, "click on the line below the ID", PaletteRare, 1); await PaletteClick(PaletteOn, 60); PaletteShows(faults, "second click on that line", null);
        Check("palette: a click on the ID highlights a species outside the twelve rows in every view and on the minimap, and another click clears it", faults.Count == 0, string.Join("; ", faults.Take(6)), false);

        // The rows, on the flat board, whose light surrounds can be counted.
        faults.Clear(); BrainTabs.CurrentTab = 2; await Frames(3);
        foreach (int row in new[] { 1, 0 })
        {
            Press(PaletteCards()[row]); await Frames(3); PaletteShows(faults, $"row {row + 1} pressed", PaletteCommon[row], PaletteLiving(frame, PaletteCommon[row]));
            PaletteSquareIs(faults, $"square of row {row + 1} pressed", PaletteCards()[row], PaletteCommon[row], true); PaletteInspector(faults, $"row {row + 1} pressed", PaletteRare, false);
        }
        Press(PaletteCards()[0]); await Frames(3); PaletteShows(faults, "row 1 pressed again", null);
        Check("palette: a row highlights exactly its species, another row takes over, and the same row clears", faults.Count == 0, string.Join("; ", faults.Take(6)), false);

        // Clear in the bar, with any tab and without panels. The click must not reach the board.
        faults.Clear(); (int, int)? cell = main.BoardView.SelectedCell; long? selected = main.SelectedId;
        foreach (ViewMode mode in AllViews)
            foreach (bool panels in new[] { true, false })
            {
                main.SetViewMode(mode); await AllPanels(true); BrainTabs.CurrentTab = 0; await Frames(3); await PaletteClickId(PaletteRare); BrainTabs.CurrentTab = 3; await AllPanels(panels); string when = $"{mode}, panels {panels}";
                PaletteShows(faults, when, PaletteRare, 1); await BrainMouse(main.ClearHighlightButton.GetGlobalRect().GetCenter()); PaletteShows(faults, when + ", Clear", null);
                Gp16Equal(faults, when + ": selected organism", selected, main.SelectedId); Gp16Equal(faults, when + ": selected cell", cell, main.BoardView.SelectedCell);
            }
        await AllPanels(true);
        Check("palette: the bar on the board names the species and clears it in every view, with and without panels, and selects nothing", faults.Count == 0, string.Join("; ", faults.Take(6)), false);
    }

    private async Task PaletteLost()
    {
        Main main = viewer!; main.SetViewMode(ViewMode.Original2D); BrainTabs.CurrentTab = 0; ViewFrame frame = PaletteFixture(903); main.DisplayFrame(frame, true); await Frames(4); var faults = new List<string>(); long id = frame.Selected.Id;
        await PaletteClickId(PaletteRare); PaletteShows(faults, "alive", PaletteRare, 1);
        const string mutant = "14211434"; ViewCell[] changed = frame.Cells.Select(cell => cell.OrganismId == id ? PaletteCell(cell, mutant) : cell).ToArray();
        main.DisplayFrame(PaletteCounted(frame with { Season = 65, Selected = PaletteOrganism(frame.Selected, mutant) }, changed), true); await Frames(3);
        PaletteShows(faults, "mutated", PaletteRare, 0); PaletteInspector(faults, "mutated", mutant, false);
        main.DisplayFrame(PaletteCounted(frame with { Season = 66, Selected = null! }, frame.Cells.Select(cell => cell.OrganismId == id ? new ViewCell(cell.X, cell.Y, cell.Food, null, 0, null!) : cell).ToArray()), true); await Frames(3);
        PaletteShows(faults, "gone", PaletteRare, 0);
        main.DisplayFrame(frame with { Season = 67 }, true); await Frames(3); PaletteShows(faults, "back again", PaletteRare, 1); PaletteInspector(faults, "back again", PaletteRare, true);
        main.DisplayFrame(PaletteCounted(frame with { Season = 68, Selected = null! }, changed), true); await Frames(3);
        await BrainMouse(main.ClearHighlightButton.GetGlobalRect().GetCenter()); PaletteShows(faults, "cleared while none is living", null);
        Check("palette: the highlight stays and can be cleared when its organism mutates or is gone", faults.Count == 0, string.Join("; ", faults.Take(6)), false);

        faults.Clear(); main.DisplayFrame(frame with { Season = 69 }, true); await Frames(3); await PaletteClickId(PaletteRare); PaletteShows(faults, "before", PaletteRare, 1);
        main.DisplayFrame(PaletteFixture(904, 0), true); await Frames(3); PaletteShows(faults, "new world", null); PaletteInspector(faults, "new world", PaletteRare, false);
        await PaletteClickId(PaletteRare); PaletteShows(faults, "highlighted in the new world", PaletteRare, 1); await PaletteClickId(PaletteRare); PaletteShows(faults, "cleared in the new world", null);
        Check("palette: a new world starts without a highlight and has the same colors", faults.Count == 0, string.Join("; ", faults.Take(6)), false);
    }

    /// <summary>Keys of older test worlds name no species. They may be highlighted, but no ID or colour is made up for them.</summary>
    private async Task PaletteOldKeys()
    {
        Main main = viewer!; ViewFrame frame = ViewerFixtures.Create(1000, run: 905); main.DisplayFrame(frame, true); await Frames(3); var faults = new List<string>();
        foreach (ViewFrame old in new[] { frame, frame with { Selected = frame.Selected with { Pattern = null! } }, frame with { Selected = frame.Selected with { Pattern = "1,4,2,1,1,4,2" } }, frame with { Selected = frame.Selected with { Pattern = "1,4,2,1,1,4,2,8" } } })
        {
            main.DisplayFrame(old, true); await Frames(2); string text = main.InspectorText.GetParsedText();
            Gp16Says(faults, "Organism tab", text, $"ORGANISM #{frame.Selected.Id}"); Gp16Equal(faults, $"species named for the key '{old.Selected.Pattern}'", false, text.Contains("S-") || text.Contains("Species") || text.Contains(PaletteOff));
        }
        foreach (Button card in PaletteCards()) { Gp16Equal(faults, "ID of an old key", "No species ID", PaletteLabel(card, "SpeciesId")); Gp16Equal(faults, "square of an old key", null, PaletteSquare(card)); }
        ViewPattern first = frame.Patterns[0]; BrainTabs.CurrentTab = 2; await Frames(3); Press(PaletteCards()[0]); await Frames(3);
        Gp16Equal(faults, "highlighted key", first.Key, main.BoardView.HighlightedPattern); Gp16Equal(faults, "text of the bar", $"One species highlighted   ·   {first.Count:N0} living", Control<Label>("HighlightLabel").Text); Gp16Equal(faults, "square of the bar", null, PaletteSquare(main.HighlightBar));
        Press(PaletteCards()[0]); await Frames(3); PaletteShows(faults, "cleared", null); BrainTabs.CurrentTab = 0;
        Check("palette: a key that names no species gets neither ID nor square, and can still be highlighted", faults.Count == 0, string.Join("; ", faults.Take(6)), false);
    }

    private async Task PaletteRoom()
    {
        Main main = viewer!; main.DisplayFrame(PaletteFixture(906), true); int longest = System.Array.IndexOf(PaletteCommon, "22222222");
        foreach (Vector2I window in new[] { BrainWindow, SmallWindow })
        {
            var faults = new List<string>(); string size = $"{window.X}x{window.Y}"; GetTree().Root.Size = window; BrainTabs.CurrentTab = 2; await Frames(5);
            foreach (bool highlighted in new[] { false, true })
            {
                // Its signal, because this row lies below the visible part of the list.
                if (highlighted) { PaletteCards()[longest].EmitSignal(Button.SignalName.Pressed); await Frames(5); }
                var scroll = (ScrollContainer)Control<VBoxContainer>("PatternList").GetParent(); VScrollBar bar = scroll.GetVScrollBar(); float right = scroll.GetGlobalRect().End.X - (bar.Visible ? bar.Size.X : 0);
                foreach (Button card in PaletteCards())
                {
                    Rect2 area = card.GetGlobalRect(); string row = PaletteLabel(card, "SpeciesId"); Color ground = ((StyleBoxFlat)card.GetThemeStylebox("normal")).BgColor;
                    if (area.End.X > right + 1) faults.Add($"{row} reaches {area.End.X}, there is room to {right}");
                    foreach (Label label in PaletteLabels(card))
                    {
                        Rect2 place = label.GetGlobalRect(); double contrast = PaletteContrast(label.GetThemeColor("font_color"), ground);
                        if (place.Position.Y < area.Position.Y || place.End.X > area.End.X + .5f || place.End.Y > area.End.Y + .5f || label.GetVisibleLineCount() < label.GetLineCount()) faults.Add($"{row}: '{label.Text}' takes {place}, the row has {area}");
                        if (contrast < 4.5) faults.Add($"{row}: '{label.Text}' has a contrast of only {contrast:0.0}");
                    }
                    if (PaletteSquare(card) is not { } square || PaletteContrast(square.BorderWidthLeft > 0 ? square.BorderColor : square.BgColor, ground) < 3) faults.Add($"{row}: its square is missing or too close to the color of the row");
                }
            }
            BrainTabs.CurrentTab = 0; await Frames(5); RichTextLabel text = main.InspectorText; string all = text.GetParsedText();
            foreach (string words in new[] { "S-" + PaletteRare, PaletteOff }) { int at = all.IndexOf(words, StringComparison.Ordinal); Gp16Equal(faults, $"line of the end of '{words}'", text.GetCharacterLine(at), text.GetCharacterLine(at + words.Length - 1)); }
            foreach (ViewMode mode in AllViews)
                foreach (bool panels in new[] { true, false })
                {
                    main.SetViewMode(mode); await AllPanels(panels); Rect2 bar = main.HighlightBar.GetGlobalRect(), board = BoardOf(mode).GetGlobalRect(); string when = $"{mode}, panels {panels}";
                    if (!main.HighlightBar.IsVisibleInTree() || !board.Encloses(bar)) faults.Add($"{when}: the bar takes {bar}, the board has {board}");
                    if (bar.Intersects(Control<PanelContainer>("PanelButtons").GetGlobalRect()) || main.Minimap.IsVisibleInTree() && bar.Intersects(main.Minimap.GetGlobalRect())) faults.Add($"{when}: the bar at {bar} covers the panel buttons or the minimap");
                    foreach (Godot.Control part in new Godot.Control[] { Control<Label>("HighlightLabel"), main.ClearHighlightButton }) if (!bar.Encloses(part.GetGlobalRect()) || part.GetMinimumSize().X > part.Size.X + .5f) faults.Add($"{when}: {part.Name} takes {part.GetGlobalRect()}, the bar has {bar}");
                }
            await AllPanels(true); main.SetViewMode(ViewMode.Original2D); main.ClearHighlightButton.EmitSignal(Button.SignalName.Pressed); await Frames(2);
            Check($"palette: IDs, squares, all actions and the bar fit and stand out, {size}", faults.Count == 0, $"{faults.Count} faults; {string.Join("; ", faults.Distinct().Take(6))}", false);
        }
        GetTree().Root.Size = BrainWindow; await Frames(4);
    }

    /// <summary>
    /// Rows and texts are built anew while seasons run, but never one that is pressed: the season that arrives in the middle of a click shows after it.
    /// Each press is made once with the season in the same frame, and where the real mouse cannot disturb it also over several frames.
    /// </summary>
    private async Task PaletteHeld()
    {
        Main main = viewer!; GetTree().Root.Size = BrainWindow; main.SetViewMode(ViewMode.Original2D); BrainTabs.CurrentTab = 2; ViewFrame frame = PaletteFixture(907); main.DisplayFrame(frame, true); await Frames(4);
        var faults = new List<string>(); var scroll = (ScrollContainer)Control<VBoxContainer>("PatternList").GetParent(); Label panels = Control<Label>("StatisticsLabel"); string pink = PaletteCommon[0]; int living = PaletteLiving(frame, pink);
        // The panels are due half a second of real time after they were last built. The season then arrives as in a running world, without asking for them.
        async Task Due() { long since = System.Diagnostics.Stopwatch.GetTimestamp(); await WaitFor(() => System.Diagnostics.Stopwatch.GetElapsedTime(since).TotalMilliseconds > 550, "panels due", 5); scroll.ScrollVertical = 0; await Frames(2); }
        void Arrives(string when, bool shown)
        {
            main.DisplayFrame(frame = frame with { Season = frame.Season + 1 }); Gp16Equal(faults, $"{when}: panels show season {frame.Season}", shown, panels.Text.Contains($"Season {frame.Season} "));
        }
        // The first row, seen whole, and the middle of it.
        (Button Card, Vector2 At) First(string when)
        {
            Button card = PaletteCards()[0]; Rect2 area = card.GetGlobalRect(); if (scroll.ScrollVertical != 0 || !scroll.GetGlobalRect().Grow(1).Encloses(area)) faults.Add($"{when}: the first row at {area} is not whole in the list at {scroll.GetGlobalRect()}");
            return (card, area.GetCenter());
        }
        static bool There(Button card) => IsInstanceValid(card) && card.IsInsideTree();

        // Without a press the same season does replace the row. Otherwise the rest would prove nothing.
        await Due(); Button loose = First("not pressed").Card; Arrives("not pressed", true); Gp16Equal(faults, "not pressed: the old row is still there", false, There(loose));
        foreach (int frames in new[] { 0, 3 })
        {
            string when = $"row pressed for {frames} frames"; await Due(); var (card, at) = First(when); PaletteMouse(at, true); Arrives(when, false);
            if (frames > 0) { await Frames(frames); Arrives(when + ", second season", false); }
            Gp16Equal(faults, when + ": the row is still there", true, There(card)); PaletteShows(faults, when, null);
            // The move brings the press back into the row, wherever the real mouse has been meanwhile.
            PaletteMouse(at, null); PaletteMouse(at, false); await Frames(2); PaletteShows(faults, when + ", released", pink, living); Arrives(when + ", afterwards", true);
            await Frames(2); main.ClearHighlightButton.EmitSignal(Button.SignalName.Pressed); await Frames(2); PaletteShows(faults, when + ", cleared", null);
        }
        Check("palette: a click on a row counts although a new season arrives in the middle of it", faults.Count == 0, string.Join("; ", faults.Take(8)), false);

        // Released beside the list: no click, and the panels do not stay behind.
        faults.Clear(); await Due(); var (left, inside) = First("left"); Vector2 outside = scroll.GetGlobalRect().Position - new Vector2(200, 0); PaletteMouse(inside, true); PaletteMouse(outside, null); Arrives("left", false);
        Gp16Equal(faults, "left: the row is still there", true, There(left)); PaletteMouse(outside, false); await Frames(2); PaletteShows(faults, "released outside", null); Arrives("released outside", true); await Frames(2);
        // Pressed, and then the world is replaced: nothing of the press remains.
        await Due(); PaletteMouse(First("new world").At, true); main.DisplayFrame(frame = PaletteFixture(909)); PaletteMouse(inside, false); await Frames(2); PaletteShows(faults, "new world", null); await Due(); Arrives("new world", true); await Frames(2);
        Check("palette: a press that leaves the row or its world highlights nothing and does not hold the panels back", faults.Count == 0, string.Join("; ", faults.Take(8)), false);

        // The ID, also in a text that is scrolled down a little, where building it anew moves it.
        faults.Clear(); BrainTabs.CurrentTab = 0; await Frames(3); VScrollBar bar = main.InspectorText.GetVScrollBar();
        foreach (int down in new[] { 0, 30 })
            foreach (int frames in gpu ? new[] { 0 } : new[] { 0, 3 })
            {
                string when = $"ID pressed for {frames} frames, text scrolled by {down}"; await Due(); bar.Value = down; await Frames(2); Gp16Equal(faults, when + ": scrolled", (double)down, bar.Value);
                Vector2 at = PaletteIdPlace(PaletteRare); PaletteMouse(at, true); Arrives(when, false); if (frames > 0) { await Frames(frames); Arrives(when + ", second season", false); }
                PaletteMouse(at, false); await Frames(2); PaletteShows(faults, when + ", released", PaletteRare, 1); Arrives(when + ", afterwards", true);
                await Frames(2); main.ClearHighlightButton.EmitSignal(Button.SignalName.Pressed); await Frames(2);
            }
        bar.Value = 0; await Frames(2);
        Check("palette: a click on the ID counts although a new season arrives in the middle of it", faults.Count == 0, string.Join("; ", faults.Take(8)), false);
    }

    // ---- Only in a window ----

    private async Task PalettePictures()
    {
        Main main = viewer!; main.DisplayFrame(PaletteFixture(908), true); main.MarkersToggle.ButtonPressed = false;
        foreach (string? digits in new[] { null, PaletteCommon[0], PaletteCommon[2], PaletteRare })
        {
            if (digits != null) main.ToggleHighlight(PaletteKey(digits));
            foreach (ViewMode mode in AllViews)
            {
                main.SetViewMode(mode); BrainTabs.CurrentTab = mode == ViewMode.Original2D ? 2 : 0; await Delay(.6); using Image image = GetViewport().GetTexture().GetImage();
                string name = $"palette_{mode}_{digits ?? "plain"}.png".ToLowerInvariant(); Check("palette capture " + name, image.SavePng(Path.Combine(Path.GetDirectoryName(output)!, name)) == Error.Ok, "expected a saved PNG", false);
            }
        }
        main.ClearHighlightButton.EmitSignal(Button.SignalName.Pressed); main.MarkersToggle.ButtonPressed = true; BrainTabs.CurrentTab = 0; main.SetViewMode(ViewMode.Original2D); await Frames(2);
    }

    // ---- A real world ----

    private async Task PaletteWorld()
    {
        GetTree().Root.Size = BrainWindow; Main main = await BrainWorld(LearningPolicy.RepairedLegacy, 8); main.SetViewMode(ViewMode.Original2D); BrainTabs.CurrentTab = 0;
        await PaletteFollows(); ViewFrame frame = main.DisplayedFrame!; var faults = new List<string>(); Button[] cards = PaletteCards();
        Gp16Equal(faults, "rows", frame.Patterns.Count, cards.Length);
        for (int i = 0; i < cards.Length; i++)
        {
            string digits = frame.Patterns[i].Key.Replace(",", ""); Gp16Equal(faults, $"ID of row {i + 1}", "S-" + digits, PaletteLabel(cards[i], "SpeciesId")); PaletteSquareIs(faults, $"square of row {i + 1}", cards[i], digits, false);
            Gp16Says(faults, $"count of row {i + 1}", PaletteLabel(cards[i], "SpeciesCount"), $"{PaletteLiving(frame, digits):N0} organisms");
            Gp16Equal(faults, $"actions of row {i + 1}", string.Join(" → ", digits.Select(digit => PaletteActions[digit - '0'])), PaletteLabel(cards[i], "SpeciesActions"));
        }
        HashSet<string> listed = frame.Patterns.Select(pattern => pattern.Key).ToHashSet(); ViewCell rare = frame.Cells.First(cell => cell.OrganismId.HasValue && !listed.Contains(cell.PatternKey)); string species = PaletteDigits(rare);
        await BrainPick(main, rare); await PaletteFollows("S-" + species); PaletteInspector(faults, "picked", species, false); Gp16Equal(faults, "actions of the picked organism", string.Join(" → ", species.Select(digit => PaletteActions[digit - '0'])), string.Join(" → ", main.DisplayedFrame!.Selected.Genes.OrderBy(gene => gene.Slot).Select(gene => gene.Name)));
        Check("palette: in a real world the IDs are the actions of the organisms, and the rows count them", faults.Count == 0, $"S-{species}, one of {PaletteLiving(frame, species)}; {string.Join("; ", faults.Take(6))}", false);

        faults.Clear(); string state = SimulationSnapshot.Capture().Sha256, random = DnaCommon.RandomSource.State; long draws = DnaCommon.RandomSource.DrawCount;
        await PaletteClickId(species); PaletteShows(faults, "highlighted", species, PaletteLiving(frame, species)); PaletteInspector(faults, "highlighted", species, true);
        foreach (ViewMode mode in AllViews) { main.SetViewMode(mode); await Frames(2); PaletteShows(faults, "then " + mode, species, PaletteLiving(frame, species)); }
        main.SetViewMode(ViewMode.Original2D); await Frames(2);
        Check("palette: highlighting leaves the state and the random numbers of the simulation unchanged", state == SimulationSnapshot.Capture().Sha256 && random == DnaCommon.RandomSource.State && draws == DnaCommon.RandomSource.DrawCount, $"season {main.DisplayedFrame!.Season}, {draws} draws", false);
        await BrainStep(main, 8); await PaletteFollows(); PaletteShows(faults, "eight seasons later", species, PaletteLiving(main.DisplayedFrame!, species)); int left = PaletteLiving(main.DisplayedFrame!, species);
        await RealismNew(main, main.RestartButton); PaletteShows(faults, "restarted", null);
        Check("palette: in a real world the highlight follows its species through the seasons, and Restart ends it", faults.Count == 0, $"{left} living after eight more seasons; {string.Join("; ", faults.Take(6))}", false);
        await Gp16End(main);
    }
}

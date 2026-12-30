using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

public partial class VerificationRunner
{
    private long gp16Run = 700;
    private static readonly (string Name, Vector2I Size)[] Gp16Windows = { ("1024x640", new(1024, 640)), ("1440x900", new(1440, 900)), ("1920x1080", new(1920, 1080)) };

    private async Task Gp16Checks()
    {
        // Without a graphics card there is nothing to photograph and no pixel to read: say so instead of passing.
        if (!gpu) measurements.Add(new { kind = "gp16_not_run", what = "all gp16_ captures and all pixel comparisons", reason = "headless display" });
        await Gp16SelectorChecks();
        await Gp16BoardChecks();
        await Gp16LinkChecks();
        await Gp16BrainChecks();
        await Gp16WithoutSignalsChecks();
        viewer!.QueueFree(); await Frames(2);
        await Gp16LiveChecks();
        await Gp16SettingsWorld();
    }

    private async Task Gp16Capture(string name)
    {
        if (!gpu) return;
        await Frames(4); await Delay(.6); Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(4, 4), GlobalPosition = new Vector2(4, 4) }); await Frames(2);
        using Image image = GetViewport().GetTexture().GetImage();
        Check("gp16 capture " + name, image.SavePng(Path.Combine(Path.GetDirectoryName(output)!, $"gp16_{name}.png")) == Error.Ok, "expected a saved PNG", false);
    }

    /// <summary>A new world each time, so that the passive viewer selects the followed organism again.</summary>
    private async Task<ViewFrame> Gp16Show(Gp16Case what = Gp16Case.Changed, Gp16Reach reach = Gp16Reach.Three)
    {
        ViewFrame frame = Gp16Fixtures.Create(what, reach, gp16Run++);
        viewer!.DisplayFrame(frame, true); await Frames(3); return frame;
    }

    private async Task Gp16Large(bool open)
    {
        if (viewer!.BrainLarge.Visible != open) Press(viewer.BrainTab.LargerButton);
        await Frames(5);
    }

    // ---- The controls ----

    private async Task Gp16SelectorChecks()
    {
        Main main = viewer!; GetTree().Root.Size = BrainWindow;
        await Gp16Show(); var wrong = new List<string>();
        foreach (ViewMode view in AllViews)
        {
            main.SetViewMode(view); await Frames(2); bool wanted = view == ViewMode.Original2D;
            if (main.SignalBox.IsVisibleInTree() != wanted || main.LinksToggle.IsVisibleInTree() != wanted) wrong.Add($"{view}: expected visible={wanted}, found selector={main.SignalBox.IsVisibleInTree()}, links={main.LinksToggle.IsVisibleInTree()}");
        }
        Check("GP16 the signal selector and the link toggle are visible on Original 2D only", wrong.Count == 0, string.Join("; ", wrong), false);
        main.SetViewMode(ViewMode.Full3D); await Frames(2); main.ShowSignals(SignalMode.Channel3); await Frames(3);
        Check("GP16 asking for signals goes to Original 2D and shows that mode", main.CurrentView == ViewMode.Original2D && main.BoardView.Signal == SignalMode.Channel3 && main.SignalBox.Selected == (int)SignalMode.Channel3,
            $"expected Original2D and Channel3, found {main.CurrentView}, board {main.BoardView.Signal}, selector {main.SignalBox.Selected}", false);
        main.ShowSignals(SignalMode.Off); await Frames(2); BrainTabs.CurrentTab = 1; main.SetViewMode(ViewMode.Full3D); await Frames(3);
        bool button = main.BrainTab.SignalsButton.IsVisibleInTree(); Press(main.BrainTab.SignalsButton); await Frames(4);
        Check("GP16 the button of the brain tab shows the activity on Original 2D", button && main.CurrentView == ViewMode.Original2D && main.BoardView.Signal == SignalMode.Activity, $"expected a visible button leading to Original2D and Activity, found visible={button}, {main.CurrentView}, {main.BoardView.Signal}", false);
        main.ShowSignals(SignalMode.Off); await Frames(2);
    }

    // ---- The board ----

    private static float[] Gp16Buffer(BoardView2D board, string name) =>
        (float[])(typeof(BoardView2D).GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?? throw new InvalidOperationException("The board has no field " + name)).GetValue(board)!;

    /// <summary>What is in the instance buffer of organisms and marks, by cell.</summary>
    private static Dictionary<(int, int), (int Argb, float Side)> Gp16Marks(BoardView2D board)
    {
        float[] buffer = Gp16Buffer(board, "organismBuffer"); var marks = new Dictionary<(int, int), (int, float)>();
        for (int i = 0; i < board.OrganismInstanceCount; i++)
        {
            int at = i * BoardPresentation.InstanceStride; int Part(int k) => (int)MathF.Round(buffer[at + k] * 255);
            marks[((int)buffer[at + 3], (int)buffer[at + 7])] = (unchecked((int)0xff000000) | Part(8) << 16 | Part(9) << 8 | Part(10), buffer[at]);
        }
        return marks;
    }

    private static float[] Gp16Picture(BoardView2D board) => new float[] { board.FoodInstanceCount, board.OrganismInstanceCount }
        .Concat(Gp16Buffer(board, "foodBuffer").Take(board.FoodInstanceCount * BoardPresentation.InstanceStride))
        .Concat(Gp16Buffer(board, "organismBuffer").Take(board.OrganismInstanceCount * BoardPresentation.InstanceStride)).ToArray();

    private byte[] Gp16Pixels() { using Image image = viewer!.BoardView.BoardViewport.GetTexture().GetImage(); return image.GetData(); }

    private bool Gp16Written(string text) => viewer!.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.IsVisibleInTree() && label.Text == text);

    private async Task Gp16BoardChecks()
    {
        Main main = viewer!; GetTree().Root.Size = BrainWindow; BrainTabs.CurrentTab = 0; main.SetViewMode(ViewMode.Original2D);
        ViewFrame frame = await Gp16Show(); BoardView2D board = main.BoardView; board.ShowMarkers = board.ShowTrail = false; main.LinksToggle.ButtonPressed = false; board.Fit(); await Frames(4);
        float[] plain = Gp16Picture(board); byte[]? pixels = gpu ? Gp16Pixels() : null;
        ViewCell[] living = frame.Cells.Where(cell => cell.OrganismId.HasValue).ToArray();
        Check("GP16 the made-up board has about two thousand organisms and all four influence values", living.Length is > 1800 and < 2200 && Enumerable.Range(0, 4).All(value => frame.Gp16.Influence.Contains((byte)value)), $"{living.Length} organisms, values {string.Join(",", frame.Gp16.Influence.Distinct().Order())}", false);
        // The meaning of the colours, apart from the exact shades that the presentation chooses.
        static (int R, int G, int B) Rgb(int argb) => (argb >> 16 & 255, argb >> 8 & 255, argb & 255);
        var zero = Rgb(SignalPresentation.SignedArgb(0)); var above = Rgb(SignalPresentation.SignedArgb(.0004f)); var below = Rgb(SignalPresentation.SignedArgb(-.0004f));
        Check("GP16 zero, a tiny positive and a tiny negative value have three different colours, orange above and blue below", above.R > above.B && below.B > below.R && above != zero && below != zero, $"zero {zero}, above {above}, below {below}", false);

        foreach (SignalMode mode in Enum.GetValues<SignalMode>().Where(mode => mode != SignalMode.Off))
        {
            main.ShowSignals(mode); await Frames(4); var marks = Gp16Marks(board); var faults = new List<string>(); int expected = 0;
            for (int index = 0; index < 10_000; index++)
            {
                ViewCell cell = frame.Cells[index]; (int Argb, float Side)? wanted = null;
                if (mode == SignalMode.Influence)
                {
                    var mark = (ViewInfluence)frame.Gp16.Influence[index];
                    if (mark != ViewInfluence.None) wanted = (SignalPresentation.InfluenceArgb(mark), SignalPresentation.InfluenceSide(mark));
                }
                else if (cell.OrganismId.HasValue)
                {
                    float[] four = Enumerable.Range(0, 4).Select(c => frame.Gp16.Published[index * 4 + c]).ToArray();
                    float value = mode == SignalMode.Activity ? four.Max(MathF.Abs) : four[mode - SignalMode.Channel1];
                    wanted = (mode == SignalMode.Activity ? SignalPresentation.ActivityArgb(value) : SignalPresentation.SignedArgb(value), 1f);
                }
                if (wanted is not { } colour) { if (marks.ContainsKey((cell.X, cell.Y))) faults.Add($"{cell.X},{cell.Y}: expected nothing, found a mark"); continue; }
                expected++;
                if (!marks.TryGetValue((cell.X, cell.Y), out var found)) faults.Add($"{cell.X},{cell.Y}: expected {colour.Argb:X8}, found nothing");
                else if (found.Argb != colour.Argb || Math.Abs(found.Side - colour.Side) > 1e-6f) faults.Add($"{cell.X},{cell.Y}: expected {colour.Argb:X8} side {colour.Side}, found {found.Argb:X8} side {found.Side}");
            }
            Check($"GP16 {mode}: the right number of cells, each in exactly its colour", faults.Count == 0 && board.SignalCellCount == expected && board.OrganismInstanceCount == expected,
                $"expected {expected} cells, found {board.SignalCellCount} signal cells and {board.OrganismInstanceCount} instances; {faults.Count} faults; {string.Join("; ", faults.Take(5))}", false);
            string status = SignalPresentation.Status(mode, frame.Gp16)!;
            Check($"GP16 {mode}: the line above the board names it and its season", Gp16Written(status) && status.Contains($"season {Gp16Fixtures.Season}"), "expected " + status, false);
            if (gpu) Gp16PixelCheck(mode, frame, marks);
            foreach (var (size, window) in Gp16Windows)
            {
                if (size != "1440x900" && mode is not (SignalMode.Activity or SignalMode.Influence)) continue;
                GetTree().Root.Size = window; await Frames(4); board.Fit(); await Frames(3); Gp16Fits($"{mode} {size}", window);
                await Gp16Capture($"board_{mode}_{size}".ToLowerInvariant());
            }
            GetTree().Root.Size = BrainWindow; await Frames(4); board.Fit();
        }

        main.ShowSignals(SignalMode.Influence); await Frames(3); var influence = Gp16Marks(board);
        ViewBrainTurn turn = frame.Selected.Brain.LastLook; int moved = Enumerable.Range(0, 10_000).Count(index => frame.Gp16.Influence[index] != 0 && !frame.Cells[index].OrganismId.HasValue);
        Check("GP16 influence marks lie where the decisions were made, not where the organisms stand now", moved > 100 && influence.ContainsKey((turn.X, turn.Y)) && !influence.ContainsKey((frame.Selected.X, frame.Selected.Y)),
            $"expected marks on empty origins, one at {turn.X},{turn.Y} and none at {frame.Selected.X},{frame.Selected.Y}; {moved} origins are empty now, origin marked={influence.ContainsKey((turn.X, turn.Y))}, present marked={influence.ContainsKey((frame.Selected.X, frame.Selected.Y))}", false);

        ViewFrame uncompared = await Gp16Show(Gp16Case.NoInfluence); board.ShowMarkers = false; await Frames(3);
        var quiet = Gp16Marks(board); int organisms = uncompared.Cells.Count(cell => cell.OrganismId.HasValue); string waiting = SignalPresentation.Status(SignalMode.Influence, uncompared.Gp16)!;
        Check("GP16 influence without a comparison marks nothing and says so", board.SignalCellCount == 0 && quiet.Count == organisms && quiet.Values.All(mark => mark.Argb == SignalPresentation.QuietOrganismArgb) && Gp16Written(waiting) && waiting.Contains("next completed season"),
            $"expected 0 marks, {organisms} quiet organisms and a waiting line; found {board.SignalCellCount} marks, {quiet.Count} instances, line '{waiting}' written={Gp16Written(waiting)}", false);
        await Gp16Capture("board_influence_not_compared");

        ViewFrame again = await Gp16Show(); board.ShowMarkers = false; main.ShowSignals(SignalMode.Off); await Frames(4); board.Fit(); await Frames(3);
        float[] off = Gp16Picture(board);
        Check("GP16 signals off gives the same instances as before any mode was chosen", off.SequenceEqual(plain) && board.SignalCellCount == 0, $"expected {plain.Length} equal numbers, found {off.Length}; signal cells {board.SignalCellCount}", false);
        if (gpu) { byte[] now = Gp16Pixels(); Check("GP16 signals off gives the same pixels as before", pixels!.SequenceEqual(now), $"expected {pixels!.Length} equal bytes, found {now.Length} with {pixels.Zip(now).Count(pair => pair.First != pair.Second)} differing", false); }
        await Gp16Capture("board_off");
        main.DisplayFrame(again with { Gp16 = null! }, true); await Frames(3);
        Check("GP16 signals off gives the same instances as a world without signals", off.SequenceEqual(Gp16Picture(board)), "expected equal buffers for the same cells with and without signals", false);
        main.LinksToggle.ButtonPressed = true;
    }

    private void Gp16PixelCheck(SignalMode mode, ViewFrame frame, Dictionary<(int, int), (int Argb, float Side)> marks)
    {
        BoardView2D board = viewer!.BoardView; using Image image = board.BoardViewport.GetTexture().GetImage(); var faults = new List<string>(); int read = 0;
        // One cell of every colour there is, away from the selection square around the followed organism.
        foreach (var group in marks.Where(mark => Math.Abs(mark.Key.Item1 - frame.Selected.X) > 3 || Math.Abs(mark.Key.Item2 - frame.Selected.Y) > 3).GroupBy(mark => mark.Value.Argb).Take(12))
        {
            var (x, y) = group.First().Key; Vector2 at = board.CellCenter(x, y); Color seen = image.GetPixel((int)at.X, (int)at.Y); int argb = group.Key; read++;
            if (Math.Abs(seen.R8 - (argb >> 16 & 255)) > 2 || Math.Abs(seen.G8 - (argb >> 8 & 255)) > 2 || Math.Abs(seen.B8 - (argb & 255)) > 2) faults.Add($"{x},{y}: expected {argb >> 16 & 255},{argb >> 8 & 255},{argb & 255}, found {seen.R8},{seen.G8},{seen.B8}");
        }
        Check($"GP16 {mode}: the pixels on the screen have these colours", read >= 2 && faults.Count == 0, $"{read} colours read; {string.Join("; ", faults)}", false);
    }

    private void Gp16Fits(string what, Vector2I window)
    {
        Main main = viewer!; var outside = new List<string>();
        foreach (Godot.Control control in new Godot.Control?[] { main.SignalBox, main.LinksToggle, main.FindChild("SignalLegend", true, false) as Godot.Control }.OfType<Godot.Control>().Where(control => control.IsVisibleInTree()))
        {
            Rect2 area = control.GetGlobalRect();
            if (area.Position.X < -.5f || area.End.X > window.X + .5f || area.End.Y > window.Y + .5f || control.Size.X + .5f < control.GetCombinedMinimumSize().X) outside.Add($"{control.Name} {area}");
        }
        Check("GP16 the signal controls and the legend are not cut off: " + what, outside.Count == 0, $"expected all within the window {window}; {string.Join("; ", outside)}", false);
    }

    // ---- Links ----

    private async Task Gp16LinkChecks()
    {
        Main main = viewer!; GetTree().Root.Size = BrainWindow; BrainTabs.CurrentTab = 1; main.SetViewMode(ViewMode.Original2D);
        foreach (Gp16Reach reach in Enum.GetValues<Gp16Reach>())
        {
            ViewFrame frame = await Gp16Show(Gp16Case.Changed, reach); BoardView2D board = main.BoardView; board.ShowMarkers = false; main.LinksToggle.ButtonPressed = true; main.ShowSignals(SignalMode.Activity); await Frames(4);
            var offset = Gp16Fixtures.Offset(reach); int x = Gp16Fixtures.OriginX, y = Gp16Fixtures.OriginY;
            // Three neighbours are there; the widths are the delivered channels of the design: 4, then 2 up to distance 4, 1 beyond, 0 for nobody.
            int width = reach switch { Gp16Reach.Empty or Gp16Reach.Outside => 0, Gp16Reach.Five or Gp16Reach.Twelve => 1, _ => 2 };
            string[] wanted = new[] { (x, y - 1), (x, y + 1), (x + 1, y + 1) }.Select(at => $"{at.Item1},{at.Item2} → {x},{y} width 4").Append($"{x + offset.X},{y + offset.Y} → {x},{y} width {width} distant").ToArray();
            string[] found = board.Links.Select(link => $"{link.Source.X},{link.Source.Y} → {link.X},{link.Y} width {link.Width}{(link.Distant ? " distant" : "")}").ToArray();
            Check($"GP16 links at distant place {reach}: sources, widths, and they end where the organism decided, not where it stands", wanted.SequenceEqual(found) && (frame.Selected.X, frame.Selected.Y) != (x, y),
                $"expected {string.Join(" | ", wanted)}; found {string.Join(" | ", found)}; it stands at {frame.Selected.X},{frame.Selected.Y}", false);
            board.Fit(); await Frames(2); await Gp16Capture($"links_{reach}_fitted".ToLowerInvariant());
            Press(Control<Button>("FocusButton")); await Frames(3); ViewSource far = frame.Selected.Brain.LastLook.Gp16.Sources[ViewGp16Turn.Distant]; bool inside = far.Place != ViewPlace.Outside;
            Vector2 place = board.CellCenter(far.X, far.Y), self = board.CellCenter(frame.Selected.X, frame.Selected.Y); var visible = new Rect2(Vector2.Zero, board.Size);
            Check($"GP16 zoom to selection shows both ends of the link to distant place {reach}", visible.HasPoint(self) && (inside ? visible.HasPoint(place) && board.Zoom is > 3 and <= 12.001f : Math.Abs(board.Zoom - 12) < .01f), $"distant place {far.X},{far.Y} at {place}, organism at {self}, view {board.Size}, zoom {board.Zoom}", false);
            await Gp16Capture($"links_{reach}_zoomed".ToLowerInvariant()); board.Fit();
            board.ZoomAt(5, board.CellCenter(x + 2, y)); board.PanBy(board.Size / 2 - board.CellCenter(x + 2, y)); await Frames(3); await Gp16Capture($"links_{reach}_after_motion".ToLowerInvariant()); board.Fit();
        }
        foreach (var (size, window) in Gp16Windows)
        {
            GetTree().Root.Size = window; await Frames(4); await Gp16Show(); main.LinksToggle.ButtonPressed = true; BoardView2D view = main.BoardView; view.Fit(); await Frames(3);
            view.ZoomAt(5, view.CellCenter(2, 50)); view.PanBy(view.Size / 2 - view.CellCenter(2, 50)); await Gp16Capture("links_after_motion_" + size);
        }
        GetTree().Root.Size = BrainWindow; await Frames(4); await Gp16Show();
        main.ShowSignals(SignalMode.Off); await Frames(3); int inOff = main.BoardView.Links.Count;
        main.LinksToggle.ButtonPressed = false; await Frames(3); int hidden = main.BoardView.Links.Count; main.LinksToggle.ButtonPressed = true; await Frames(3);
        ViewCell other = main.DisplayedFrame!.Cells.First(cell => cell.OrganismId.HasValue && cell.OrganismId != Gp16Fixtures.FollowedId && cell.X > 50); main.SelectCell(other.X, other.Y); await Frames(3); int elsewhere = main.BoardView.Links.Count;
        await Gp16Show(Gp16Case.Unwatched); int unwatched = main.BoardView.Links.Count;
        Check("GP16 links belong to the followed decision only and can be switched off", inOff == 4 && hidden == 0 && elsewhere == 0 && unwatched == 0, $"expected 4, 0, 0, 0 (signals off, switched off, another organism, no watched turn); found {inOff}, {hidden}, {elsewhere}, {unwatched}", false);
    }

    // ---- The brain views ----

    private static string Gp16Said(BrainCanvas canvas) => string.Join(" ", canvas.Items.Select(item => item.Text));
    private static T Gp16Canvas<T>(BrainCanvas[] view) where T : BrainCanvas => view.OfType<T>().Single();

    /// <summary>What stands on the same line as this text, from left to right.</summary>
    private static string[] Gp16Line(BrainCanvas canvas, string head)
    {
        BrainCanvas.Item? first = canvas.Items.FirstOrDefault(item => item.Text == head);
        return first == null ? Array.Empty<string>() : canvas.Items.Where(item => item != first && Math.Abs(item.Area.GetCenter().Y - first.Area.GetCenter().Y) < 1.5f).OrderBy(item => item.Area.Position.X).Select(item => item.Text).ToArray();
    }

    private static void Gp16Has(List<string> faults, string what, IEnumerable<string> found, params string[] wanted)
    {
        var rest = found.ToList(); if (!wanted.All(rest.Remove)) faults.Add($"{what}: expected {string.Join(" · ", wanted)}, found {string.Join(" · ", found)}");
    }

    private static void Gp16Says(List<string> faults, string what, string text, string wanted)
    {
        if (!text.Contains(wanted)) faults.Add($"{what}: expected '{wanted}', found '{(text.Length > 400 ? text[..400] + "…" : text)}'");
    }

    private static void Gp16Tip(List<string> faults, BrainCanvas canvas, string start, params string[] wanted)
    {
        string? tip = canvas.Tips.Select(one => one.Text).FirstOrDefault(text => text.StartsWith(start));
        if (tip == null) faults.Add($"{canvas.Name}: no tooltip begins with '{start}'");
        else foreach (string part in wanted) Gp16Says(faults, $"{canvas.Name} tooltip '{start}'", tip, part);
    }

    /// <summary>The parts that tab and larger view both have, against the recorded turn. Sums are added up here, not taken from the presentation.</summary>
    private static void Gp16View(BrainCanvas[] view, ViewBrainTurn turn, List<string> faults)
    {
        ViewGp16Turn part = turn.Gp16; BrainSlots slots = Gp16Canvas<BrainSlots>(view); BrainSources sources = Gp16Canvas<BrainSources>(view); BrainSent sent = Gp16Canvas<BrainSent>(view);
        BrainImpact impact = Gp16Canvas<BrainImpact>(view); BrainHistory history = Gp16Canvas<BrainHistory>(view);
        foreach (BrainCanvas canvas in new BrainCanvas[] { slots, sources, sent, impact, history }) if (!canvas.IsVisibleInTree()) faults.Add($"{canvas.Name}: expected visible, found hidden");
        string Action(int slot) => $"A{slot + 1} · {turn.Genes[slot].Name} {Main.Target(turn.Genes[slot].Target)}";

        for (int slot = 0; slot < 8; slot++)
        {
            BrainCanvas.Item? node = slots.Items.FirstOrDefault(item => item.Text == $"A{slot + 1}" && item.Align == HorizontalAlignment.Center);
            string[] row = node == null ? Array.Empty<string>() : slots.Items.Where(item => Math.Abs(item.Area.GetCenter().Y - node.Area.GetCenter().Y) < 15).Select(item => item.Text).ToArray();
            Gp16Has(faults, $"{slots.Name} A{slot + 1}", row, Digits(turn.After[slot], true));
            if (row.Contains("★ chosen") != (turn.Slot == slot)) faults.Add($"{slots.Name} A{slot + 1}: expected chosen={turn.Slot == slot}, found {string.Join(" · ", row)}");
        }

        string compared = Gp16Said(impact);
        if (turn.Slot >= 0)
        {
            Gp16Says(faults, "impact", compared, "Chose " + Action(turn.Slot) + ".");
            Gp16Says(faults, "impact", compared, "Without the received signals: " + (part.MutedSlot == turn.Slot ? "the same action" : Action(part.MutedSlot)));
            Gp16Says(faults, "impact", compared, part.MutedSlot == turn.Slot ? "did not change the choice" : "signals changed the choice");
        }
        else Gp16Says(faults, "impact", compared, turn.Kind == ViewTurnKind.Aging ? "aging turn: it thought and sent, but could choose nothing" : "none of its eight actions was possible");

        Gp16Says(faults, "sources", Gp16Said(sources), $"Read in season {turn.Season}, sent in season {turn.Season - 1}");
        Gp16Has(faults, "received nearby", Gp16Line(sources, "nearby"), Enumerable.Range(0, 4).Select(c => Digits(part.Received[c], true)).ToArray());
        Gp16Has(faults, "received distant", Gp16Line(sources, "distant"), Enumerable.Range(4, 4).Select(c => Digits(part.Received[c], true)).ToArray());
        for (int place = 0; place < 9; place++)
        {
            ViewSource source = part.Sources[place]; string start = $"{(place == ViewGp16Turn.Distant ? "Distant place" : "Cell")} {source.X}, {source.Y}:";
            if (source.Place == ViewPlace.Outside) Gp16Tip(faults, sources, start, "beyond the edge of the board");
            else if (source.Place == ViewPlace.Empty) Gp16Tip(faults, sources, start, "empty, so nothing arrives");
            else Gp16Tip(faults, sources, start, Enumerable.Range(0, 4).Select(c => $"C{c + 1}: {AllDigits(source.Values[c])}{(source.Delivered(c) ? ", delivered" : ", does not reach this far")}").Prepend($"organism #{source.OrganismId} was showing").ToArray());
        }

        for (int c = 0; c < 4; c++)
        {
            Gp16Has(faults, $"sent C{c + 1}", Gp16Line(sent, $"C{c + 1}"), Digits(part.Sent[c], true), part.Published == null ? "–" : Digits(part.Published[c], true));
            Gp16Tip(faults, sent, $"C{c + 1}, new inference value", "Wanted to send, z / (1 + |z|): " + AllDigits(part.Sent[c]), part.Published == null ? "nobody could read it" : "season was over: " + AllDigits(part.Published[c]));
        }
        Gp16Says(faults, "sent", Gp16Said(sent), part.Published == null ? $"It died in season {turn.Season}: nobody could read what it wanted to send." : $"Sent in season {turn.Season}, readable by others in season {turn.Season + 1}.");

        // By the middle: the light badges of a column are narrower than its numbers.
        float right = history.Items.Where(item => item.Align == HorizontalAlignment.Center).Max(item => item.Area.GetCenter().X);
        string[] column = history.Items.Where(item => item.Align == HorizontalAlignment.Center && Math.Abs(item.Area.GetCenter().X - right) < 2).OrderBy(item => item.Area.Position.Y).Take(6).Select(item => item.Text).ToArray();
        string[] last = new[] { turn.Kind == ViewTurnKind.Aging ? "~" : turn.Slot < 0 ? "×" : (turn.Slot + 1).ToString(), turn.Slot < 0 ? "–" : turn.Slot == part.MutedSlot ? "=" : "≠" }
            .Concat(part.Sent.Select(value => value > 0 ? "+" : value < 0 ? "−" : "0")).ToArray();
        if (!column.SequenceEqual(last)) faults.Add($"{history.Name} last season: expected {string.Join(" ", last)}, found {string.Join(" ", column)}");
    }

    /// <summary>The inference neurons of the larger view: all eight rows, and the focused one with its 21 inputs and four channels.</summary>
    private static void Gp16Neurons(BrainInference canvas, ViewBrainTurn turn, int focus, List<string> faults)
    {
        ViewGp16Turn part = turn.Gp16;
        for (int i = 0; i < 8; i++) Gp16Has(faults, $"N{i + 1}", Gp16Line(canvas, $"N{i + 1}"), Digits(part.After[i], true), Digits(part.Before[i], true));
        float sum = part.Weights[focus * 33 + 20];
        for (int k = 0; k < 20; k++)
        {
            float value = k < 4 ? turn.Sensors[k] : k < 12 ? part.Received[k - 4] : part.Before[k - 12], weight = part.Weights[focus * 33 + k], product = (float)(weight * value);
            sum = (float)(sum + product); string name = Gp16Explanation.InputNames[k];
            Gp16Tip(faults, canvas, name + ":", $"Value in season {turn.Season}: {AllDigits(value)}", "Inherited weight: " + AllDigits(weight), "Contribution, value × weight: " + AllDigits(product));
            Gp16Has(faults, $"N{focus + 1} input {name}", Gp16Line(canvas, name), Digits(value, false), Digits(weight, true), Digits(product, true));
        }
        float bias = part.Weights[focus * 33 + 20];
        Gp16Tip(faults, canvas, "Bias:", "Inherited weight: " + AllDigits(bias), "value × weight: " + AllDigits(bias));
        Gp16Has(faults, $"N{focus + 1} sum", canvas.Items.Select(item => item.Text), $"Sum z  {Digits(sum, true)}   →   new value  {Digits(part.After[focus], true)}");
        for (int c = 0; c < 4; c++)
        {
            float weight = part.Weights[focus * 33 + 21 + c], product = (float)(part.After[focus] * weight);
            Gp16Has(faults, $"N{focus + 1} → C{c + 1}", Gp16Line(canvas, $"→ C{c + 1}"), Digits(part.After[focus], false), Digits(weight, true), Digits(product, true));
        }
    }

    /// <summary>What the focused action neuron added from the inference neurons, in the larger view.</summary>
    private static void Gp16ActionInputs(BrainInputs canvas, ViewBrainTurn turn, int slot, List<string> faults)
    {
        if (turn.Kind != ViewTurnKind.Decision) return;
        for (int i = 0; i < 8; i++)
        {
            float value = turn.Gp16.After[i], weight = turn.Gp16.Weights[i * 33 + 25 + slot];
            Gp16Tip(faults, canvas, $"N{i + 1}: new value of inference neuron", AllDigits(value), "Inherited weight: " + AllDigits(weight), "Contribution, value × weight: " + AllDigits((float)(value * weight)));
        }
        Gp16Says(faults, "action activation", Gp16Said(canvas), "activation  " + Digits(turn.After[slot], true));
    }

    private async Task Gp16BrainChecks()
    {
        Main main = viewer!; main.SetViewMode(ViewMode.Original2D); main.ShowSignals(SignalMode.Off); BrainTabs.CurrentTab = 1;
        foreach (Gp16Case what in new[] { Gp16Case.Changed, Gp16Case.Same, Gp16Case.Aging, Gp16Case.NoAction, Gp16Case.Died })
        {
            var faults = new List<string>(); var cut = new List<string>(); string name = what.ToString().ToLowerInvariant();
            foreach (var (size, window) in Gp16Windows)
            {
                GetTree().Root.Size = window; await Frames(3); ViewFrame frame = await Gp16Show(what); await Gp16Large(true);
                ViewBrainTurn turn = frame.Selected.Brain.LastLook; int slot = Math.Max(0, turn.Slot);
                Gp16View(main.BrainTab.Canvases, turn, faults); Gp16View(main.BrainLarge.Canvases, turn, faults);
                BrainInference neurons = Gp16Canvas<BrainInference>(main.BrainLarge.Canvases);
                int focus = Enumerable.Range(0, 8).MaxBy(i => MathF.Abs((float)(turn.Gp16.After[i] * turn.Gp16.Weights[i * 33 + 25 + slot])));
                if (neurons.Scene!.InferenceFocus != focus) faults.Add($"focused inference neuron: expected N{focus + 1}, found N{neurons.Scene.InferenceFocus + 1}");
                Gp16Neurons(neurons, turn, neurons.Scene.InferenceFocus, faults); Gp16ActionInputs(Gp16Canvas<BrainInputs>(main.BrainLarge.Canvases), turn, slot, faults);
                string clipped = BrainClipped(main); if (clipped.Length > 0) cut.Add($"{size}: {clipped}");
                await Gp16Scrolled(main.BrainLarge.Scroll, $"larger_{name}_{size}"); await Gp16Large(false); await Gp16Scrolled(main.BrainTab.Scroll, $"tab_{name}_{size}");
            }
            Check($"GP16 {what}: tab and larger view show the numbers of the turn", faults.Count == 0, $"{faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);
            Check($"GP16 {what}: no text of the brain view is cut off at any window size", cut.Count == 0, string.Join("; ", cut), false);
        }
        await Gp16InferenceClicks();
        await Gp16Reaches();
        await Gp16Unwatched();
    }

    /// <summary>A capture of every screenful.</summary>
    private async Task Gp16Scrolled(ScrollContainer scroll, string name)
    {
        if (!gpu) return;
        scroll.ScrollVertical = 0; await Frames(3); await Gp16Capture(name);
        for (int page = 2; page < 8 && scroll.ScrollVertical + scroll.Size.Y < scroll.GetVScrollBar().MaxValue - 1; page++) { scroll.ScrollVertical += (int)scroll.Size.Y - 20; await Gp16Capture($"{name}_page{page}"); }
        scroll.ScrollVertical = 0; await Frames(2);
    }

    private async Task Gp16InferenceClicks()
    {
        Main main = viewer!; GetTree().Root.Size = BrainWindow; await Frames(3); ViewFrame frame = await Gp16Show(); await Gp16Large(true);
        ViewBrainTurn turn = frame.Selected.Brain.LastLook; BrainInference canvas = Gp16Canvas<BrainInference>(main.BrainLarge.Canvases); var faults = new List<string>();
        for (int i = 0; i < 8; i++)
        {
            // A click on the neuron already shown would only pin or release it.
            if (canvas.Scene!.InferencePinned && canvas.Scene.InferenceFocus == i) continue;
            float y = canvas.Items.First(item => item.Text == $"N{i + 1}" && item.Align == HorizontalAlignment.Center).Area.GetCenter().Y;
            Reveal(main.BrainLarge.Scroll, canvas, y); await Frames(3); await BrainMouse(canvas.GlobalPosition + new Vector2(14, y)); await Frames(2);
            if (canvas.Scene!.InferenceFocus != i || !canvas.Scene.InferencePinned) faults.Add($"click on N{i + 1}: expected it, found N{canvas.Scene.InferenceFocus + 1}, pinned={canvas.Scene.InferencePinned}");
            else Gp16Neurons(canvas, turn, i, faults);
            string clipped = BrainClipped(main); if (clipped.Length > 0) faults.Add($"N{i + 1} cut off: {clipped}");
        }
        Check("GP16 every inference neuron can be picked and shows its own 21 inputs and four channels", faults.Count == 0, $"{faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);
        await Gp16Large(false);
    }

    private async Task Gp16Reaches()
    {
        Main main = viewer!;
        foreach (Gp16Reach reach in Enum.GetValues<Gp16Reach>())
        {
            GetTree().Root.Size = Gp16Windows[0].Size; await Frames(3); ViewFrame frame = await Gp16Show(Gp16Case.Changed, reach); await Gp16Large(true);
            ViewBrainTurn turn = frame.Selected.Brain.LastLook; var faults = new List<string>(); var offset = Gp16Fixtures.Offset(reach); int distance = Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y));
            foreach (BrainCanvas[] view in new[] { main.BrainTab.Canvases, main.BrainLarge.Canvases })
            {
                Gp16View(view, turn, faults); BrainSources sources = Gp16Canvas<BrainSources>(view);
                Gp16Says(faults, "distance", Gp16Said(sources), $"distance {distance}");
                for (int c = 0; c < 4; c++)
                {
                    string channel = $"C{c + 1} of the distant place", tip = sources.Tips.Select(one => one.Text).First(text => text.StartsWith(channel));
                    string because = turn.Gp16.Sources[ViewGp16Turn.Distant].Delivered(c) ? "" : reach == Gp16Reach.Outside ? "Zero because the place is beyond the edge." : reach == Gp16Reach.Empty ? "Zero because nobody was there." : $"Zero because C{c + 1} does not reach this far.";
                    if (because.Length == 0 ? tip.Contains("Zero because") : !tip.Contains(because)) faults.Add($"{channel}: expected '{(because.Length == 0 ? "no reason for a zero" : because)}', found '{tip}'");
                }
            }
            string clipped = BrainClipped(main); if (clipped.Length > 0) faults.Add("cut off: " + clipped);
            Check($"GP16 distant place {reach}: missing, not reaching and delivered zero are told apart", faults.Count == 0, $"{faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);
            await Gp16Large(false); await Gp16Scrolled(main.BrainTab.Scroll, $"tab_distant_{reach}".ToLowerInvariant());
        }
    }

    private async Task Gp16Unwatched()
    {
        Main main = viewer!; var faults = new List<string>(); var cut = new List<string>();
        foreach (var (size, window) in Gp16Windows)
        {
            GetTree().Root.Size = window; await Frames(3); ViewFrame frame = await Gp16Show(Gp16Case.Unwatched); await Gp16Large(true); ViewGp16State now = frame.Selected.Brain.Gp16;
            foreach (BrainCanvas[] view in new[] { main.BrainTab.Canvases, main.BrainLarge.Canvases })
            {
                BrainSent sent = Gp16Canvas<BrainSent>(view); Gp16Says(faults, "sent heading", Gp16Said(sent), "SIGNALS IT SHOWS NOW");
                for (int c = 0; c < 4; c++) Gp16Has(faults, $"shown now C{c + 1}", Gp16Line(sent, $"C{c + 1}"), Digits(now.Published[c], true));
                if (Gp16Canvas<BrainImpact>(view).IsVisibleInTree()) faults.Add("expected no comparison without a watched turn");
            }
            BrainInference neurons = Gp16Canvas<BrainInference>(main.BrainLarge.Canvases);
            for (int i = 0; i < 8; i++) Gp16Has(faults, $"N{i + 1} now", Gp16Line(neurons, $"N{i + 1}"), Digits(now.Activations[i], true));
            string written = string.Join(" ", BrainTexts(main)); foreach (string word in new[] { "Sum z", "★", "Without the received" }) if (written.Contains(word)) faults.Add($"expected no '{word}' before a watched turn");
            string clipped = BrainClipped(main); if (clipped.Length > 0) cut.Add($"{size}: {clipped}");
            await Gp16Scrolled(main.BrainLarge.Scroll, "larger_unwatched_" + size); await Gp16Large(false); await Gp16Scrolled(main.BrainTab.Scroll, "tab_unwatched_" + size);
        }
        Check("GP16 before the first watched turn only the present numbers are shown", faults.Count == 0, $"{faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);
        Check("GP16 before the first watched turn nothing is cut off", cut.Count == 0, string.Join("; ", cut), false);
    }

    private async Task Gp16WithoutSignalsChecks()
    {
        Main main = viewer!; GetTree().Root.Size = BrainWindow; BrainTabs.CurrentTab = 1; main.SetViewMode(ViewMode.Original2D); await Frames(3);
        // Signals were chosen before: a GP8 world must still show nothing of them.
        await Gp16Show(); main.ShowSignals(SignalMode.Channel1); await Frames(3);
        main.DisplayFrame(Gp16Fixtures.WithoutSignals(gp16Run++), true); await Frames(4); await Gp16Large(true);
        var found = new List<string>();
        foreach (Godot.Control control in new Godot.Control?[] { main.SignalBox, main.LinksToggle, main.BrainTab.SignalsButton, main.FindChild("SignalLegend", true, false) as Godot.Control }.OfType<Godot.Control>())
            if (control.IsVisibleInTree()) found.Add("control " + control.Name);
        found.AddRange(main.BrainTab.Canvases.Concat(main.BrainLarge.Canvases).Where(canvas => canvas is BrainImpact or BrainSources or BrainSent or BrainInference && canvas.IsVisibleInTree()).Select(canvas => "canvas " + canvas.Name));
        // The closed settings window has its own labels, which count as visible inside it.
        bool Shown(Godot.Control control) => control.IsVisibleInTree() && control.GetWindow() == main.GetWindow();
        var labels = main.FindChildren("*", "Label", true, false).OfType<Label>().Where(Shown).Select(label => label.Text)
            .Concat(main.FindChildren("*", "Button", true, false).OfType<Button>().Where(Shown).Select(button => button.Text));
        var neuron = new System.Text.RegularExpressions.Regex(@"(?<![A-Za-z])[NCA][1-8](?![0-9A-Za-z])|GP16|[Ii]nference|[Ss]ignal|[Cc]hannel");
        found.AddRange(labels.Concat(BrainTexts(main)).Where(text => neuron.IsMatch(text)).Select(text => "text '" + text + "'"));
        Check("a GP8 world shows no GP16 control or text", found.Count == 0 && main.BoardView.SignalCellCount == 0 && main.BoardView.Links.Count == 0 && !main.LayerBox.Disabled && BrainTexts(main).Any(),
            $"expected none; signal cells {main.BoardView.SignalCellCount}, links {main.BoardView.Links.Count}, layers disabled={main.LayerBox.Disabled}; {string.Join("; ", found.Take(8))}", false);
        await Gp16Capture("gp8_world"); await Gp16Large(false); main.ShowSignals(SignalMode.Off); await Frames(2);
    }

    // ---- A real world ----

    /// <summary>The same numbers as the turn has them, or what differs. Exact: the rules round to 32 bits after every operation.</summary>
    private static void Gp16Same(List<string> faults, string what, IEnumerable<float> expected, IEnumerable<float>? found)
    {
        if (found == null || !expected.SequenceEqual(found)) faults.Add($"{what}: expected {Gp16List(expected)}, found {(found == null ? "nothing" : Gp16List(found))}");
    }

    private static void Gp16Equal(List<string> faults, string what, object? expected, object? found)
    {
        if (!Equals(expected, found)) faults.Add($"{what}: expected {expected ?? "nothing"}, found {found ?? "nothing"}");
    }

    private static string Gp16List(IEnumerable<float> values) => "[" + string.Join(" ", values.Select(AllDigits)) + "]";

    /// <summary>
    /// The last watched turn against the frame it was made from, which is what was frozen when the season began, and against
    /// the frame after it. Sums and activations are calculated by the fixtures, not by the engine or the presentation.
    /// </summary>
    private static void Gp16LiveTurn(ViewFrame before, ViewFrame after, List<string> faults)
    {
        ViewOrganism organism = after.Selected; ViewBrainTurn turn = organism.Brain.LastTurn; string at = $"#{organism.Id} season {turn.Season}";
        if (turn.Kind == ViewTurnKind.AgeLimit) return;
        if (turn.Gp16 is not { } signals) { faults.Add($"{at}: a {turn.Kind} turn has no inference part"); return; }
        if (before.Gp16 == null || after.Gp16 == null) { faults.Add($"{at}: a frame of a GP16 world has no signals"); return; }
        Gp16Equal(faults, at + " decided where it stood when the season began", organism.Id, before.Cells[turn.Y * 100 + turn.X].OrganismId);
        if (signals.Sources.Count != 9) { faults.Add($"{at}: expected 9 sources, found {signals.Sources.Count}"); return; }

        var expected = new float[8]; var sums = new float[4];
        for (int place = 0, neighbour = 0; place < 9; place++)
        {
            ViewSource source = signals.Sources[place]; bool distant = place == ViewGp16Turn.Distant; int x, y;
            if (distant) { x = turn.X + after.Selected.Brain.Gp16.OffsetX; y = turn.Y + after.Selected.Brain.Gp16.OffsetY; }
            else
            {
                if (neighbour == 4) neighbour++;
                x = turn.X + neighbour % 3 - 1; y = turn.Y + neighbour / 3 - 1; neighbour++;
            }
            string name = $"{at} source {place}";
            Gp16Equal(faults, name + " position", (x, y), (source.X, source.Y));
            bool inside = x >= 0 && y >= 0 && x < 100 && y < 100; long? there = inside ? before.Cells[y * 100 + x].OrganismId : null;
            Gp16Equal(faults, name + " place", !inside ? ViewPlace.Outside : there == null ? ViewPlace.Empty : ViewPlace.Neighbour, source.Place);
            Gp16Equal(faults, name + " organism", there, source.OrganismId);
            int reach = Math.Max(Math.Abs(x - turn.X), Math.Abs(y - turn.Y));
            if (distant && reach is < 2 or > 12) faults.Add($"{name}: expected a distance from 2 to 12, found {reach}");
            int mask = there == null ? 0 : !distant ? 15 : reach <= 4 ? 3 : 1;
            Gp16Equal(faults, name + " delivered channels", mask, source.Mask);
            float[] shown = there == null ? new float[4] : Enumerable.Range(0, 4).Select(c => before.Gp16.Published[(y * 100 + x) * 4 + c]).ToArray();
            Gp16Same(faults, name + " values", shown, source.Values);
            for (int c = 0; c < 4; c++)
                if ((mask >> c & 1) != 0) { if (distant) expected[4 + c] = shown[c]; else sums[c] = (float)(sums[c] + shown[c]); }
        }
        for (int c = 0; c < 4; c++) expected[c] = (float)(sums[c] / 8f);
        Gp16Same(faults, at + " received", expected, signals.Received);

        float[] inferred = Gp16Fixtures.Inference(signals.Weights, turn.Sensors, expected, signals.Before);
        Gp16Same(faults, at + " inference", inferred, signals.After);
        Gp16Same(faults, at + " sent", Gp16Fixtures.Sending(signals.Weights, inferred), signals.Sent);
        Gp16Equal(faults, at + " may act", turn.Kind != ViewTurnKind.Aging, signals.MayAct);
        if (turn.Kind == ViewTurnKind.Decision)
        {
            var acted = Gp16Fixtures.Actions(turn.Weights, turn.Sensors, turn.Before, turn.Learned, signals.Weights, inferred);
            float[] silent = Gp16Fixtures.Inference(signals.Weights, turn.Sensors, new float[8], signals.Before);
            Gp16Same(faults, at + " action activations", acted.After, turn.After);
            Gp16Equal(faults, at + " chosen slot", acted.Slot, turn.Slot);
            Gp16Equal(faults, at + " slot without signals", Gp16Fixtures.Actions(turn.Weights, turn.Sensors, turn.Before, turn.Learned, signals.Weights, silent).Slot, signals.MutedSlot);
        }
        else
        {
            Gp16Equal(faults, at + " chosen slot without a possible action", -1, turn.Slot);
            Gp16Equal(faults, at + " slot without signals", -1, signals.MutedSlot);
            Gp16Same(faults, at + " unchanged action activations", turn.Before, turn.After);
        }

        int present = (organism.Y * 100 + organism.X) * 4;
        if (turn.Survived)
        {
            Gp16Same(faults, at + " published is what it sent", signals.Sent, signals.Published);
            Gp16Same(faults, at + " published in the frame at its present cell", Enumerable.Range(0, 4).Select(c => after.Gp16.Published[present + c]), signals.Published);
        }
        else if (signals.Published != null) faults.Add($"{at}: it died, so expected nothing published, found {Gp16List(signals.Published)}");
    }

    /// <summary>The comparison of the whole board for the season that just ended.</summary>
    private static void Gp16LiveInfluence(ViewFrame before, ViewFrame after, List<string> faults)
    {
        IReadOnlyList<byte>? plane = after.Gp16?.Influence; string at = $"influence of season {after.Season}";
        if (plane == null || plane.Count != 10_000) { faults.Add($"{at}: expected 10000 cells, found {plane?.Count.ToString() ?? "nothing"}"); return; }
        Gp16Equal(faults, "season of the signals", after.Season, after.Gp16!.Season);
        int marks = 0;
        for (int index = 0; index < 10_000; index++)
        {
            if (plane[index] == 0) continue;
            marks++;
            // Nobody can have decided on a cell that was empty when the season began.
            if (plane[index] > 3 || before.Cells[index].OrganismId == null) faults.Add($"{at}: cell {index % 100},{index / 100} has {plane[index]} and organism {before.Cells[index].OrganismId?.ToString() ?? "none"} at the start");
        }
        if (marks == 0 || marks > before.Population) faults.Add($"{at}: expected between 1 and {before.Population} marks, found {marks}");
        if (after.Selected?.Brain?.LastTurn is { Gp16: { } signals } turn && turn.Season == after.Season)
            Gp16Equal(faults, at + $" at the followed origin {turn.X},{turn.Y}", (byte)(turn.Slot < 0 ? ViewInfluence.NoAction : signals.MutedSlot == turn.Slot ? ViewInfluence.Same : ViewInfluence.Changed), plane[turn.Y * 100 + turn.X]);
    }

    private async Task Gp16LiveChecks()
    {
        GetTree().Root.Size = BrainWindow; Main main = await BrainWorld(LearningPolicy.Gp16, 0);
        Check("GP16 live world starts without a comparison", main.DisplayedFrame!.Gp16 is { Influence: null, Season: 0 }, $"signals {(main.DisplayedFrame.Gp16 == null ? "missing" : "present")}, influence {main.DisplayedFrame.Gp16?.Influence?.Count.ToString() ?? "none"}; expected present and none", false);
        var faults = new List<string>(); var influenceFaults = new List<string>();
        await BrainStep(main);
        Check("GP16 a step without the influence mode compares nothing", main.DisplayedFrame.Gp16?.Influence == null, $"found {main.DisplayedFrame.Gp16?.Influence?.Count} cells, expected none", false);
        main.ShowSignals(SignalMode.Influence); await Frames(3);
        Check("GP16 turning the influence mode on shows nothing of an earlier season", main.DisplayedFrame.Gp16?.Influence == null, $"found {main.DisplayedFrame.Gp16?.Influence?.Count} cells, expected none", false);

        ViewFrame frame = main.DisplayedFrame; int Near(ViewCell cell) => Enumerable.Range(-1, 3).Sum(y => Enumerable.Range(-1, 3).Count(x => frame.Cells[(cell.Y + y) * 100 + cell.X + x].OrganismId.HasValue));
        ViewCell[] choice = frame.Cells.Where(cell => cell.OrganismId.HasValue && cell.X is > 12 and < 87 && cell.Y is > 12 and < 87).OrderByDescending(Near).Take(12).ToArray();
        int turns = 0, delivered = 0, changed = 0;
        foreach (ViewCell cell in choice)
        {
            ViewCell now = main.DisplayedFrame.Cells[cell.Y * 100 + cell.X]; if (!now.OrganismId.HasValue) continue;
            string state = SimulationSnapshot.Capture().Sha256;
            await BrainPick(main, now);
            Gp16Equal(faults, $"state of the world after selecting #{now.OrganismId}", state, SimulationSnapshot.Capture().Sha256);
            int first = main.DisplayedFrame.Season;
            for (int i = 0; i < 10 && main.DisplayedFrame.Selected.IsAlive; i++)
            {
                ViewFrame before = main.DisplayedFrame; await BrainStep(main); ViewFrame after = main.DisplayedFrame; ViewBrain brain = after.Selected.Brain; turns++;
                Gp16Same(faults, $"#{after.Selected.Id} seasons of the followed turns", Enumerable.Range(first + 1, after.Season - first).TakeLast(16).Select(season => (float)season), brain.Turns.Select(turn => (float)turn.Season));
                if (brain.Turns.Count == 0) break;
                Gp16LiveTurn(before, after, faults); Gp16LiveInfluence(before, after, influenceFaults);
                if (brain.LastTurn.Gp16 is not { } signals) continue;
                delivered += signals.Received.Count(value => value != 0); if (brain.LastTurn.Slot >= 0 && signals.MutedSlot != brain.LastTurn.Slot) changed++;
            }
            if (turns >= 24) break;
        }
        Check("GP16 live turns: consecutive seasons, sources from the frozen board, received, activations, sent and published all agree", turns >= 16 && faults.Count == 0, $"{turns} turns, {faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);
        Check("GP16 live turns received real signals", delivered > 0, $"{delivered} non-zero inputs in {turns} turns, expected more than none", false);
        Check("GP16 influence appears after steps with the mode on, at decision origins", influenceFaults.Count == 0 && turns > 0, $"{influenceFaults.Count} faults; {string.Join("; ", influenceFaults.Take(6))}", false);
        measurements.Add(new { kind = "gp16_live", seed = 29, turns, nonZeroInputs = delivered, choicesChangedBySignals = changed, season = main.DisplayedFrame.Season, population = main.DisplayedFrame.Population });
        BrainTabs.CurrentTab = 1; await Frames(4); string live = BrainClipped(main);
        Check("GP16 live brain tab is not cut off", live.Length == 0, live, false);
        await Gp16Capture("live_influence_and_tab"); main.ShowSignals(SignalMode.Activity); await Frames(4); await Gp16Capture("live_activity_and_tab");
        await Gp16Large(true); string large = BrainClipped(main); Check("GP16 live larger view is not cut off", large.Length == 0, large, false); await Gp16Capture("live_larger"); await Gp16Large(false);

        main.ShowSignals(SignalMode.Off); await Frames(3); await BrainStep(main);
        Check("GP16 influence stops with the mode off", main.DisplayedFrame.Gp16?.Influence == null, $"found {main.DisplayedFrame.Gp16?.Influence?.Count} cells, expected none", false);

        // What the observed world became, for the unobserved twin.
        ViewFrame observed = main.DisplayedFrame; string observedState = SimulationSnapshot.Capture().Sha256;
        await main.StopSimulationAsync(); main.QueueFree(); await Frames(2);
        main = await BrainWorld(LearningPolicy.Gp16, 0);
        while (main.DisplayedFrame!.Season < observed.Season) await BrainStep(main);
        ViewFrame twin = main.DisplayedFrame;
        int differing = Enumerable.Range(0, 10_000).Count(index => twin.Cells[index] != observed.Cells[index]);
        Check("GP16 observing does not change the world: a twin that was never observed has the same population, cells and signals", twin.Population == observed.Population && differing == 0 && twin.Gp16 != null && observed.Gp16 != null && twin.Gp16.Published.SequenceEqual(observed.Gp16.Published),
            $"season {observed.Season}: population {observed.Population} observed, {twin.Population} unobserved; {differing} cells differ; signals equal={(twin.Gp16 != null && observed.Gp16 != null && twin.Gp16.Published.SequenceEqual(observed.Gp16.Published))}", false);
        string twinState = SimulationSnapshot.Capture().Sha256;
        Check("GP16 observing leaves the whole saved state the same", twinState == observedState, $"observed {observedState}, unobserved {twinState}", false);

        ViewCell pick = twin.Cells.First(cell => cell.OrganismId.HasValue && cell.X > 50); await BrainPick(main, pick);
        main.ShowSignals(SignalMode.Influence); await Frames(3); await BrainStep(main);
        bool compared = main.DisplayedFrame.Gp16?.Influence != null; long run = main.DisplayedFrame.RunId; int season = main.DisplayedFrame.Season;
        Press(main.RunButton); await Delay(2); Press(main.PauseButton);
        await WaitFor(() => main.DisplayedFrame!.Status == "Paused" && main.PendingCommand == 0, "GP16 pause", 30); await Frames(2);
        ViewBrain followed = main.DisplayedFrame.Selected.Brain;
        bool consecutive = followed.Turns.Count > 0 && followed.Turns.Zip(followed.Turns.Skip(1)).All(pair => pair.Second.Season == pair.First.Season + 1);
        Check("GP16 run and pause: seasons pass and the followed turns have no hole", main.DisplayedFrame.Season > season && main.DisplayedFrame.Fault == null && consecutive && (!main.DisplayedFrame.Selected.IsAlive || followed.LastTurn.Season == main.DisplayedFrame.Season),
            $"seasons {season} to {main.DisplayedFrame.Season}; turns {string.Join(",", followed.Turns.Select(turn => turn.Season))}; fault {main.DisplayedFrame.Fault ?? "none"}", false);
        main.RestartButton.EmitSignal(Button.SignalName.Pressed);
        await WaitFor(() => main.DisplayedFrame!.RunId != run && main.DisplayedFrame.Status == "Paused" && main.PendingCommand == 0, "GP16 restart", 30); await Frames(2);
        Check("GP16 influence does not survive a restart", compared && main.DisplayedFrame is { Season: 0, Gp16: { Influence: null } } restarted && restarted.Gp16.Published.All(value => value == 0),
            $"compared before={compared}; season {main.DisplayedFrame.Season}, influence {main.DisplayedFrame.Gp16?.Influence?.Count.ToString() ?? "none"}, non-zero published {main.DisplayedFrame.Gp16?.Published.Count(value => value != 0)}; expected season 0, none, 0", false);
        await main.StopSimulationAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Check("GP16 world closes", !main.HasSimulation, null, false);
        main.QueueFree(); await Frames(2); viewer = null;
    }

    /// <summary>
    /// The way a person gets there: the settings window, one step, a selected cell, another step. In this world the signals changed
    /// a choice when it was found, with seed 29, 60 % and cell 38, 43. Production does not promise that on every machine, so what
    /// happened there is written down as a measurement; that the views show the true numbers of the turn is checked.
    /// </summary>
    private async Task Gp16SettingsWorld()
    {
        const int x = 38, y = 43; const string rule = "GP16 distributed inference (experimental)";
        GetTree().Root.Size = BrainWindow; Main main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>(); viewer = main; AddChild(main); BrainTabs.CurrentTab = 1;
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" }, "GP16 first world", 20); long run = main.DisplayedFrame!.RunId;
        // The settings are a window of their own, which a click made in the main window does not reach: the buttons' own signals.
        main.SettingsButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); SettingsDialog settings = main.Settings;
        int choice = Enumerable.Range(0, settings.Learning.ItemCount).FirstOrDefault(index => settings.Learning.GetItemText(index) == rule, -1);
        Check("GP16 the settings window offers the rule by its name", choice == (int)LearningPolicy.Gp16, $"expected '{rule}' at {(int)LearningPolicy.Gp16}, found it at {choice}", false);
        int rules = Enum.GetValues<LearningPolicy>().Length;
        Check("the settings window offers every learning rule", settings.Learning.ItemCount == rules, $"expected {rules}, found {settings.Learning.ItemCount}", false);
        // The viewer starts with Realism. This world was found with the classic numbers.
        settings.ApplyPreset(1); settings.RandomSeed.ButtonPressed = false; settings.Density.Value = 60; settings.Learning.Select(choice); await Frames(2);
        settings.SeedValue.GetLineEdit().Text = "29"; await Frames(2);
        if (gpu) { await Delay(.6); using Image image = settings.GetTexture().GetImage(); Check("gp16 capture real_settings", image.SavePng(Path.Combine(Path.GetDirectoryName(output)!, "gp16_real_settings.png")) == Error.Ok, "expected a saved PNG", false); }
        settings.CreateButton.EmitSignal(Button.SignalName.Pressed);
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" } frame && frame.RunId != run, "GP16 world from the settings", 30); await Frames(2);
        SimulationRunOptions options = main.DisplayedFrame!.Options;
        Check("GP16 the settings window makes a GP16 world with these numbers", options is { Mode: SimulationMode.Production, Seed: 29, InitialPopulationPercent: 60, Policy.Learning: LearningPolicy.Gp16 } && main.DisplayedFrame.Gp16 != null,
            $"found {options.Mode}, seed {options.Seed}, {options.InitialPopulationPercent} %, {options.Policy.Learning}", false);

        await BrainStep(main); main.ShowSignals(SignalMode.Influence); await Frames(3); ViewFrame before = main.DisplayedFrame; ViewCell cell = before.Cells[y * 100 + x];
        if (!cell.OrganismId.HasValue) { measurements.Add(new { kind = "gp16_settings_world", x, y, found = "no organism in this cell on this machine" }); await Gp16End(main); return; }
        await BrainPick(main, cell); await BrainStep(main); ViewFrame after = main.DisplayedFrame; var faults = new List<string>(); var influence = new List<string>();
        ViewBrainTurn turn = after.Selected.Brain.LastLook; ViewGp16Turn? part = turn?.Gp16;
        if (part != null)
        {
            Gp16LiveTurn(before, after, faults); Gp16LiveInfluence(before, after, influence); await Gp16Large(true); Gp16View(main.BrainTab.Canvases, turn!, faults); Gp16View(main.BrainLarge.Canvases, turn!, faults);
        }
        Check("GP16 a world from the settings: both brain views show the true numbers of the followed turn", part != null && faults.Count == 0, $"{(part == null ? "no watched turn; " : "")}{faults.Count} faults; {string.Join("; ", faults.Take(6))}", false);
        Check("GP16 a world from the settings: the influence marks agree with the followed turn", part != null && influence.Count == 0, $"{influence.Count} faults; {string.Join("; ", influence.Take(6))}", false);
        string clipped = BrainClipped(main); Check("GP16 a world from the settings: nothing of the brain views is cut off", clipped.Length == 0, clipped, false);
        string? Action(int slot) => slot < 0 ? null : $"A{slot + 1} {turn!.Genes[slot].Name} {turn.Genes[slot].Target}";
        measurements.Add(new
        {
            kind = "gp16_settings_world", x, y, organism = cell.OrganismId, season = turn?.Season, decision = turn?.Kind.ToString(), chosen = part == null ? null : Action(turn!.Slot), withoutSignals = part == null ? null : Action(part.MutedSlot),
            turn?.Outcome, neighbours = part?.Sources.Take(ViewGp16Turn.Distant).Count(source => source.OrganismId.HasValue), distant = part?.Sources[ViewGp16Turn.Distant], part?.Received,
            marks = after.Gp16?.Influence?.GroupBy(value => value).OrderBy(group => group.Key).Select(group => $"{(ViewInfluence)group.Key} {group.Count()}")
        });
        await Gp16Scrolled(main.BrainLarge.Scroll, "real_larger"); await Gp16Large(false);
        BoardView2D board = main.BoardView; board.Fit(); await Frames(3); await Gp16Capture("real_influence");
        // As with the button "Zoom to selection".
        foreach (var (size, window) in Gp16Windows)
        {
            GetTree().Root.Size = window; await Frames(4); Press(Control<Button>("FocusButton")); await Frames(3);
            foreach (SignalMode mode in new[] { SignalMode.Influence, SignalMode.Activity, SignalMode.Channel1, SignalMode.Off }) { main.ShowSignals(mode); await Frames(3); await Gp16Capture($"real_links_{mode}_{size}".ToLowerInvariant()); }
        }
        GetTree().Root.Size = BrainWindow; await Frames(4); await Gp16Scrolled(main.BrainTab.Scroll, "real_tab");
        await Gp16End(main);
    }

    private async Task Gp16End(Main main)
    {
        await main.StopSimulationAsync().WaitAsync(TimeSpan.FromSeconds(30)); main.QueueFree(); await Frames(2); viewer = null;
    }
}

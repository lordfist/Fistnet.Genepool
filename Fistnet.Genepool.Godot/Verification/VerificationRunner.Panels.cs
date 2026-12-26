using System.Reflection;
using Fistnet.Genepool.Control;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

public partial class VerificationRunner
{
    private static readonly ViewMode[] AllViews = { ViewMode.HabitatAngled, ViewMode.HabitatTopDown, ViewMode.Original2D, ViewMode.Full3D };
    private Godot.Control BoardOf(ViewMode mode) => mode == ViewMode.Full3D ? viewer!.FullView : mode == ViewMode.Original2D ? viewer!.BoardView : viewer!.DepthView;
    private float ZoomOf(ViewMode mode) => mode == ViewMode.Full3D ? viewer!.FullView.Zoom : mode == ViewMode.Original2D ? viewer!.BoardView.Zoom : viewer!.DepthView.Zoom;
    private bool IsWhole(ViewMode mode) => Math.Abs(ZoomOf(mode) - 1) < .0002f;

    private async Task PanelChecks()
    {
        Main main = viewer!;
        main.DisplayFrame(Full3DFixture(5000, 770) with { Selected = null! }, true); main.MarkersToggle.ButtonPressed = false;
        foreach (Vector2I window in new[] { new Vector2I(1024, 640), new Vector2I(1366, 768), new Vector2I(1920, 1080) })
            foreach (ViewMode mode in AllViews) await PanelRoundTrips(window, mode);
        foreach (ViewMode mode in AllViews) await PanelCameraCheck(mode);
        await PanelNarrowFlatCheck();
        await PanelHiddenViewCheck();
        await PanelHistoryCheck();
        await PanelRightCheck();
        await PanelKeyCheck();
        await PanelErrorCheck();
        if (gpu)
        {
            foreach (ViewMode mode in AllViews) await PanelClickCheck(mode);
            foreach (ViewMode mode in AllViews) await PanelFirstImageCheck(mode);
        }
        await AllPanels(true); main.MarkersToggle.ButtonPressed = true; GetTree().Root.Size = new Vector2I(1920, 1080);
        main.SetViewMode(ViewMode.Full3D); await Frames(4);
    }

    // ---- What a user sees and does ----

    /// <summary>The place in the middle of the board and the width of a cell there, measured from the picture's own projection.</summary>
    private (Vector2 Place, float Cell) Seen(ViewMode mode)
    {
        Main main = viewer!; Vector2 middle = BoardOf(mode).Size / 2;
        if (mode == ViewMode.Full3D)
        {
            Vector2 ground = main.FullView.GroundAt(middle)!.Value; Vector2 At(float side) => main.FullView.Project(new Vector3(ground.X + side, 0, ground.Y))!.Value;
            return (ground, At(.5f).X - At(-.5f).X);
        }
        if (mode != ViewMode.Original2D)
        {
            Vector2 ground = main.DepthView.GroundAt(middle);
            return (ground, main.DepthView.ProjectGround(ground + new Vector2(.5f, 0)).X - main.DepthView.ProjectGround(ground - new Vector2(.5f, 0)).X);
        }
        Vector2 first = main.BoardView.CellCenter(0, 0), last = main.BoardView.CellCenter(99, 99); float cell = (last.X - first.X) / 99;
        return ((middle - first) / cell + new Vector2(.5f, .5f), cell);
    }

    private static bool Same((Vector2 Place, float Cell) a, (Vector2 Place, float Cell) b, float slack = 1) =>
        a.Place.DistanceTo(b.Place) < .02f * slack && Math.Abs(a.Cell / b.Cell - 1) < .002f * slack;

    /// <summary>Moves the camera the way a user can: a zoom, and then a place in the middle.</summary>
    private void LookAt(ViewMode mode, float zoom, Vector2 place)
    {
        Main main = viewer!;
        if (mode == ViewMode.Full3D) { if (zoom <= 0) main.FullView.Fit(); else { main.FullView.Fit(); main.FullView.ZoomBy(zoom); main.FullView.CenterOn(place.X, place.Y); } }
        else if (mode != ViewMode.Original2D) { main.DepthView.Fit(); if (zoom > 0) { main.DepthView.ZoomBy(zoom); main.DepthView.CenterOn(place.X, place.Y); } }
        else { main.BoardView.Fit(); if (zoom > 0) { main.BoardView.ZoomBy(zoom); var seen = Seen(mode); main.BoardView.PanBy((seen.Place - place) * seen.Cell); } }
    }

    private bool PickingAgrees(ViewMode mode)
    {
        // A little beside the middle, which is the border of four cells on a fitted board.
        var seen = Seen(mode); var expected = ((int)MathF.Floor(seen.Place.X + .25f), (int)MathF.Floor(seen.Place.Y + (mode == ViewMode.Original2D ? .25f : 0))); Vector2 middle = BoardOf(mode).Size / 2 + new Vector2(.25f, mode == ViewMode.Original2D ? .25f : 0) * seen.Cell;
        if (mode == ViewMode.HabitatAngled || mode == ViewMode.HabitatTopDown) { Vector2 ground = seen.Place + new Vector2(.25f, .25f); middle = viewer!.DepthView.ProjectGround(ground); expected = ((int)MathF.Floor(ground.X), (int)MathF.Floor(ground.Y)); }
        // Tall tissue may hide the ground, so Full 3D is asked for the ground itself.
        if (mode == ViewMode.Full3D) return viewer!.FullView.GroundAt(viewer.FullView.Project(new Vector3(60.5f, 0, 45.5f))!.Value) is { } hit && hit.DistanceTo(new Vector2(60.5f, 45.5f)) < .01f;
        if (mode == ViewMode.Original2D) return viewer!.BoardView.CellAt(middle) == expected && viewer.BoardView.CellAt(viewer.BoardView.CellCenter(52, 47)) == (52, 47);
        return viewer!.DepthView.CellAt(middle) == expected && viewer.DepthView.CellAt(viewer.DepthView.CellCenter(52, 47)) == (52, 47);
    }

    /// <summary>The panels a user can see, found by what is in them rather than by the program's own state.</summary>
    private (bool Top, bool Right, bool Bottom)? SeenPanels()
    {
        bool[] top = new[] { "PlaybackLabel", "ConfigurationLabel", "RunButton", "CameraBox", "DetailLevel1", "StatisticsLabel" }.Select(name => Control<Godot.Control>(name).IsVisibleInTree()).ToArray();
        bool right = Control<TabContainer>("DetailTabs").IsVisibleInTree(), bottom = FooterLine.IsVisibleInTree();
        var buttons = (viewer!.TopButton.ButtonPressed, viewer.RightButton.ButtonPressed, viewer.BottomButton.ButtonPressed);
        bool sound = top.Distinct().Count() == 1 && buttons == (top[0], right, bottom) && viewer.HistoryToggle.ButtonPressed == viewer.History.Visible && (bottom || !viewer.History.Visible) &&
            viewer.FullViewButton.Text == (top[0] || right || bottom ? "Full view" : "Show panels") && new[] { viewer.TopButton, viewer.RightButton, viewer.BottomButton, viewer.FullViewButton }.All(button => button.IsVisibleInTree());
        return sound ? (top[0], right, bottom) : null;
    }

    private Label FooterLine => viewer!.FindChildren("*", nameof(Label), true, false).OfType<Label>().Single(label => label.Text.StartsWith("Click to inspect"));

    private void ClickAt(Vector2 at, bool pressed) => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at });

    /// <summary>A real click where there is a window, otherwise the button's own signal.</summary>
    private void Press(Button button)
    {
        if (gpu) { Vector2 at = button.GetGlobalRect().GetCenter(); ClickAt(at, true); ClickAt(at, false); Input.FlushBufferedEvents(); }
        else if (button.ToggleMode) button.ButtonPressed = !button.ButtonPressed;
        else button.EmitSignal(Button.SignalName.Pressed);
    }

    private void Key(Key key, int window = 0, bool control = false, bool echo = false)
    {
        foreach (bool pressed in new[] { true, false })
        {
            var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Unicode = pressed && !control ? 'h' : 0, Pressed = pressed, CtrlPressed = control, Echo = echo && pressed, WindowId = window };
            if (gpu) Input.ParseInputEvent(input); else GetViewport().PushInput(input);
        }
        if (gpu) Input.FlushBufferedEvents();
    }

    private async Task AllPanels(bool shown)
    {
        Main main = viewer!;
        foreach (Button button in new[] { main.TopButton, main.RightButton, main.BottomButton }) if (button.ButtonPressed != shown) button.ButtonPressed = shown;
        await Frames(4);
    }

    // ---- The checks ----

    private async Task PanelRoundTrips(Vector2I window, ViewMode mode)
    {
        Main main = viewer!; Godot.Control board = BoardOf(mode); var faults = new List<string>(); var sizes = new List<string>();
        GetTree().Root.Size = window; main.SetViewMode(mode); await AllPanels(true);
        var all = (Top: true, Right: true, Bottom: true); Vector2 whole = board.Size; sizes.Add($"all shown {whole}");
        (string Name, Action Act, (bool, bool, bool) After)[] steps =
        {
            ("Top", () => Press(main.TopButton), (false, true, true)), ("Right", () => Press(main.RightButton), (true, false, true)), ("Bottom", () => Press(main.BottomButton), (true, true, false)),
            ("Full view", () => Press(main.FullViewButton), (false, false, false)), ("H", () => Key(Godot.Key.H), (false, false, false))
        };
        // The 2D view centres a board that is narrower than the window, so it is looked at from closer; see the check for that rule.
        foreach (float zoom in new[] { 0f, mode == ViewMode.Original2D ? 6 : 3 })
            foreach (var (name, act, after) in steps)
            {
                LookAt(mode, zoom, new Vector2(57.3f, 48.6f)); await Frames(2); var before = Seen(mode); string where = $"{name} {(zoom == 0 ? "fitted" : "zoomed")}: ";
                if (SeenPanels() != all) faults.Add(where + "did not start with all panels");
                foreach (bool back in new[] { false, true })
                {
                    act(); Vector2 atOnce = board.Size; await Frames(5); Vector2 later = board.Size; string step = where + (back ? "back " : "there ");
                    if (SeenPanels() != (back ? all : after)) faults.Add(step + "panels " + SeenPanels());
                    if (atOnce != later) faults.Add($"{step}size {atOnce} then {later}");
                    if (back ? later != whole : later.X < whole.X || later.Y < whole.Y || later == whole) faults.Add($"{step}size {later}");
                    if (!back && zoom == 0) sizes.Add($"without {name} {later}");
                    if (!back && after == (false, false, false) && (later.X < window.X - 8 || later.Y < window.Y - 8 || window.X == 1920 && (later.X < .98f * window.X || later.Y < .98f * window.Y))) faults.Add($"{step}covers only {later}");
                    var now = Seen(mode);
                    if (zoom == 0 ? !IsWhole(mode) || back && !Same(before, now) : IsWhole(mode) || !Same(before, now)) faults.Add($"{step}look {before} to {now}, zoom {ZoomOf(mode)}");
                    if (!PickingAgrees(mode)) faults.Add(step + "picking");
                }
            }
        Check($"panels hide and return and the picture stays: {mode} at {window.X}x{window.Y}", faults.Count == 0, faults.Count == 0 ? string.Join("; ", sizes) : string.Join("; ", faults.Take(6)), false);
    }

    /// <summary>A look that was not touched comes back exactly, also when the larger board could not show it. A new look counts.</summary>
    private async Task PanelCameraCheck(ViewMode mode)
    {
        Main main = viewer!; GetTree().Root.Size = new Vector2I(1920, 1080); main.SetViewMode(mode); await AllPanels(true);
        // Barely closer than fitted: with this cell size the large board would be smaller than the window.
        LookAt(mode, 1.1f, new Vector2(48.5f, 51.5f)); await Frames(2); var slight = Seen(mode);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); bool bent = IsWhole(mode);
        main.RightButton.ButtonPressed = true; await Frames(3); main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3);
        main.TopButton.ButtonPressed = main.RightButton.ButtonPressed = main.BottomButton.ButtonPressed = true; await Frames(3); var returned = Seen(mode);
        Check($"an untouched camera returns exactly, also over the fitted limit: {mode}", bent && Same(slight, returned, .1f), $"{slight} to {returned}; fitted in between={bent}", false);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3);
        if (mode == ViewMode.Full3D) main.FullView.Fit(); else if (mode == ViewMode.Original2D) main.BoardView.Fit(); else main.DepthView.Fit();
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3);
        Check($"Fit pressed while the panels are hidden counts afterwards: {mode}", IsWhole(mode), $"zoom={ZoomOf(mode)}", false);
        LookAt(mode, 4, new Vector2(40.5f, 60.5f)); await Frames(2); var old = Seen(mode);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); LookAt(mode, 3, new Vector2(62.5f, 44.5f)); await Frames(2); var chosen = Seen(mode);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); var kept = Seen(mode);
        Check($"a camera moved while the panels are hidden keeps its new place and cell size: {mode}", !Same(old, chosen, 10) && Same(chosen, kept), $"{old}; moved to {chosen}; panels shown {kept}", false);
        // A window that changed its size in between: its own behaviour is as before, and the panels go on from there.
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); GetTree().Root.Size = new Vector2I(1600, 900); await Frames(4); var resized = Seen(mode);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); kept = Seen(mode);
        Check($"after a window resize the panels go on from the present picture: {mode}", Same(resized, kept), $"{resized} to {kept}", false);
        // A new world is shown whole, whatever was remembered from the one before.
        GetTree().Root.Size = new Vector2I(1920, 1080); await Frames(3); LookAt(mode, 1.1f, new Vector2(48.5f, 51.5f)); main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2);
        main.DisplayFrame(main.DisplayedFrame! with { RunId = motionRun++ }, true); await Frames(2); bool hidden = SeenPanels() == (false, false, false);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3);
        Check($"a new world leaves the panels as they are and starts fitted: {mode}", hidden && IsWhole(mode) && SeenPanels() == (true, true, true), $"hidden={hidden}; zoom={ZoomOf(mode)}", false);
    }

    /// <summary>The 2D view never leaves empty space on one side only. Its cells keep their size all the same, and the old look returns.</summary>
    private async Task PanelNarrowFlatCheck()
    {
        Main main = viewer!; GetTree().Root.Size = new Vector2I(1920, 1080); main.SetViewMode(ViewMode.Original2D); await AllPanels(true);
        LookAt(ViewMode.Original2D, 2.9f, new Vector2(55.3f, 48.6f)); await Frames(2); var before = Seen(ViewMode.Original2D);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); var wide = Seen(ViewMode.Original2D);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(3); var after = Seen(ViewMode.Original2D);
        Check("Original 2D centres a board narrower than the window, keeps the cell size and returns to the old look", Math.Abs(before.Place.X - 55.3f) < .01f &&
            Same((new Vector2(50, before.Place.Y), before.Cell), wide) && Same(before, after, .1f), $"{before}; without panels {wide}; back {after}", false);
    }

    /// <summary>Views that are not shown follow the board as well.</summary>
    private async Task PanelHiddenViewCheck()
    {
        Main main = viewer!; GetTree().Root.Size = new Vector2I(1920, 1080); await AllPanels(true); var faults = new List<string>();
        foreach (ViewMode mode in AllViews)
            foreach (float zoom in new[] { 0f, mode == ViewMode.Original2D ? 6 : 3 })
            {
                ViewMode other = mode == ViewMode.Original2D ? ViewMode.Full3D : ViewMode.Original2D;
                main.SetViewMode(mode); LookAt(mode, zoom, new Vector2(57.3f, 48.6f)); await Frames(2); var before = Seen(mode);
                main.SetViewMode(other); await Frames(2); main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2);
                bool resting = mode != ViewMode.Full3D || !main.FullView.Visible && main.FullView.BoardViewport.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled;
                main.SetViewMode(mode); await Frames(2); var now = Seen(mode);
                if (!resting || (zoom == 0 ? !IsWhole(mode) : !Same(before, now))) faults.Add($"{mode} zoom {zoom}: {before} to {now}; rests while hidden={resting}");
                main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2);
            }
        // A fitted Full 3D that missed a window resize while it was hidden is still fitted for the panels.
        main.SetViewMode(ViewMode.Full3D); main.FullView.Fit(); main.SetViewMode(ViewMode.HabitatAngled); GetTree().Root.Size = new Vector2I(1366, 768); await Frames(3);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2); main.SetViewMode(ViewMode.Full3D); await Frames(2); if (!IsWhole(ViewMode.Full3D)) faults.Add("resized while hidden: zoom " + ZoomOf(ViewMode.Full3D));
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2);
        Check("a view that is not shown keeps its picture too", faults.Count == 0, string.Join("; ", faults), false);
    }

    private async Task PanelHistoryCheck()
    {
        Main main = viewer!; var faults = new List<string>(); int tried = 0;
        foreach (Vector2I window in new[] { new Vector2I(1366, 768), new Vector2I(1920, 1080) })
            for (int order = 0; order < 32; order++)
            {
                GetTree().Root.Size = window; await AllPanels(true); string done = $"{window.Y}: ";
                for (int i = 0; i < 5; i++)
                {
                    bool charts = main.History.Visible, wasBottom = main.BottomButton.ButtonPressed, useHistory = (order >> i & 1) == 0;
                    // A hidden bottom hides the charts, so the box is empty and can only be ticked.
                    if (useHistory) main.HistoryToggle.ButtonPressed = !main.HistoryToggle.ButtonPressed; else main.BottomButton.ButtonPressed = !wasBottom;
                    await Frames(1); done += useHistory ? "H" : "B"; tried++;
                    bool right = SeenPanels() is { } seen && seen.Bottom == (useHistory || !wasBottom) && (useHistory ? main.History.Visible == !charts : wasBottom ? !main.History.Visible : main.History.Visible == chartsWanted);
                    if (!right) { faults.Add(done); break; }
                    if (main.BottomButton.ButtonPressed) chartsWanted = main.History.Visible;
                }
                await AllPanels(true); chartsWanted = main.History.Visible;
            }
        main.HistoryToggle.ButtonPressed = true; await Frames(2);
        Check("the History box and Bottom agree in every order", faults.Count == 0 && tried == 320, faults.Count == 0 ? $"{tried} steps" : string.Join("; ", faults.Take(8)), false);
    }
    private bool chartsWanted = true;

    /// <summary>Hiding the right side, also over new snapshots, loses neither tab, scroll positions, highlight nor selection.</summary>
    private async Task PanelRightCheck()
    {
        Main main = viewer!; GetTree().Root.Size = new Vector2I(1024, 640); ViewFrame frame = Full3DFixture(5000, motionRun++); main.DisplayFrame(frame, true); await AllPanels(true);
        TabContainer tabs = Control<TabContainer>("DetailTabs"); var scroll = (ScrollContainer)Control<VBoxContainer>("PatternList").GetParent();
        var faults = new List<string>(); var seen = new List<string>();
        long? selected = main.SelectedId; tabs.CurrentTab = 1; await Frames(3);
        Control<VBoxContainer>("PatternList").FindChildren("*", nameof(Button), true, false).OfType<Button>().First().EmitSignal(Button.SignalName.Pressed); await Frames(3);
        string? pattern = main.FullView.HighlightedPattern;
        foreach (int tab in new[] { 0, 1, 2 })
        {
            tabs.CurrentTab = tab; await Frames(4);
            double Value() => tab == 1 ? scroll.ScrollVertical : Control<RichTextLabel>(tab == 0 ? "InspectorText" : "ActivityText").GetVScrollBar().Value;
            if (tab == 1) scroll.ScrollVertical = 60; else Control<RichTextLabel>(tab == 0 ? "InspectorText" : "ActivityText").GetVScrollBar().Value = 60;
            await Frames(2); double before = Value();
            foreach (bool news in new[] { false, true })
            {
                main.RightButton.ButtonPressed = false; await Frames(3);
                if (news) for (int i = 1; i <= 3; i++) { main.DisplayFrame(main.DisplayedFrame! with { Season = main.DisplayedFrame.Season + 1 }, true); await Frames(2); }
                main.RightButton.ButtonPressed = true; await Frames(5); seen.Add($"tab {tab}: {before} to {Value()}");
                if (tabs.CurrentTab != tab || before < 20 || Math.Abs(Value() - before) > 1 || main.FullView.HighlightedPattern != pattern || main.SelectedId != selected) faults.Add(seen[^1] + $", tab now {tabs.CurrentTab}, news={news}");
            }
        }
        Check("hiding the right side keeps tab, scroll position, highlighted pattern and selection", faults.Count == 0 && pattern != null && selected.HasValue, $"selected={selected}; pattern={pattern}; {string.Join("; ", faults.Count == 0 ? seen : faults)}", false);
        ViewCell chosen = main.DisplayedFrame!.Cells.First(cell => cell.OrganismId.HasValue && cell.X > 60); main.RightButton.ButtonPressed = false; await Frames(2); main.SelectCell(chosen.X, chosen.Y); await Frames(2);
        main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2); main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2); main.RightButton.ButtonPressed = true; await Frames(4);
        Check("an organism selected while the right side is hidden is shown from its beginning", main.SelectedId == chosen.OrganismId && tabs.CurrentTab == 0 && Control<RichTextLabel>("InspectorText").GetVScrollBar().Value == 0, $"selected={main.SelectedId}; tab={tabs.CurrentTab}", false);
        main.FindChildren("Pattern0", nameof(Button), true, false).OfType<Button>().First().EmitSignal(Button.SignalName.Pressed); await Frames(2);
    }

    private async Task PanelKeyCheck()
    {
        Main main = viewer!; GetTree().Root.Size = new Vector2I(1366, 768); await AllPanels(true); main.RightButton.ButtonPressed = false; await Frames(2);
        var some = (true, false, true); Key(Godot.Key.H); await Frames(2); bool hides = SeenPanels() == (false, false, false); Key(Godot.Key.H); await Frames(2);
        Check("H hides all panels and brings back exactly those that were visible", hides && SeenPanels() == some, "after=" + SeenPanels(), false);
        Key(Godot.Key.H, control: true); Key(Godot.Key.H, echo: true); await Frames(2); bool ignored = SeenPanels() == some;
        foreach (Key other in new[] { Godot.Key.W, Godot.Key.A, Godot.Key.S, Godot.Key.D, Godot.Key.F, Godot.Key.Shift, Godot.Key.Home, Godot.Key.Escape, Godot.Key.Space }) Key(other);
        await Frames(2); Check("no other key and no shortcut with H changes the panels", ignored && SeenPanels() == some, "after=" + SeenPanels(), false);
        var field = new LineEdit { Name = "TypedText", Position = new Vector2(300, 300), Size = new Vector2(120, 30) }; main.AddChild(field); field.GrabFocus(); await Frames(2);
        Key(Godot.Key.H); await Frames(2); string typed = field.Text; bool kept = SeenPanels() == some; field.QueueFree(); await Frames(2);
        Check("H in a text field types an h and hides nothing", typed == "h" && kept, $"typed=\"{typed}\"", false);
        main.Settings.Open(main.DisplayedFrame!.Options); main.Settings.RandomSeed.ButtonPressed = false; await Frames(3);
        LineEdit seed = main.Settings.SeedValue.GetLineEdit(); seed.Text = ""; seed.GrabFocus(); await Frames(2);
        if (gpu) Key(Godot.Key.H, main.Settings.GetWindowId()); else main.Settings.PushInput(new InputEventKey { Keycode = Godot.Key.H, Unicode = 'h', Pressed = true });
        await Frames(2); typed = seed.Text; kept = SeenPanels() == some; Key(Godot.Key.H); main._UnhandledKeyInput(new InputEventKey { Keycode = Godot.Key.H, Pressed = true }); await Frames(2);
        Check("H in the settings dialog types an h and hides nothing", typed.Contains('h') && kept && SeenPanels() == some && main.Settings.Visible, $"typed=\"{typed}\"; panels={SeenPanels()}", false);
        main.Settings.Hide(); await Frames(2); Key(Godot.Key.H); await Frames(2); Check("H works again after the dialog", SeenPanels() == (false, false, false), null, false);
        await AllPanels(true);
    }

    private async Task PanelErrorCheck()
    {
        Main main = viewer!; await AllPanels(true); ViewFrame sound = main.DisplayedFrame!; main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2);
        main.DisplayFrame(sound with { Season = sound.Season + 1, Fault = "a season could not be finished" }, false); await Frames(2); Label message = Control<Label>("PlaybackLabel");
        bool shown = SeenPanels() == (true, false, false) && message.IsVisibleInTree() && message.Text.Contains("a season could not be finished");
        main.TopButton.ButtonPressed = false; await Frames(2); main.DisplayFrame(sound with { Season = sound.Season + 1, Fault = "a season could not be finished" }, true); await Frames(2);
        Check("an error brings the top back once, with its message", shown && SeenPanels() == (false, false, false), $"message=\"{message.Text}\"; afterwards {SeenPanels()}", false);
        main.DisplayFrame(sound with { RunId = motionRun++ }, true); await AllPanels(true);
        // A worker that is gone without a last snapshot.
        Main live = NewViewer(false); viewer = live; await WaitFor(() => live.DisplayedFrame is { Season: 0, Status: "Paused" }, "worker for the stop check");
        live.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2); bool hidden = SeenPanels() == (false, false, false);
        FieldInfo field = typeof(Main).GetField("simulation", BindingFlags.Instance | BindingFlags.NonPublic)!; var worker = (SimulationRunner)field.GetValue(live)!;
        await worker.StopAsync(); worker.Dispose(); live.StepButton.EmitSignal(Button.SignalName.Pressed); await Frames(2); message = Control<Label>("PlaybackLabel");
        Check("a simulation that stopped by itself brings the top back", hidden && SeenPanels() == (true, false, false) && message.Text.StartsWith("Simulation stopped"), $"message=\"{message.Text}\"; {SeenPanels()}", false);
        field.SetValue(live, null); live.QueueFree(); viewer = main; await Frames(3);
    }

    private async Task PanelClickCheck(ViewMode mode)
    {
        Main main = viewer!; GetTree().Root.Size = new Vector2I(1366, 768); main.SetViewMode(mode); await AllPanels(true); LookAt(mode, 3, new Vector2(50, 50)); await Frames(3);
        main.SelectCell(50, 50); long? chosen = main.SelectedId; (int, int)? Cell() => main.DepthView.SelectedCell; var faults = new List<string>();
        Rect2 area = Control<PanelContainer>("PanelButtons").GetGlobalRect(); int clicks = 0;
        // Every fourth pixel, so the edges and gaps between the buttons are met too.
        for (float x = area.Position.X + 1; x < area.End.X; x += 4)
        {
            Vector2 at = new(x, area.GetCenter().Y + (clicks++ % 3 - 1) * (area.Size.Y / 2 - 1)); ClickAt(at, true); ClickAt(at, false); Input.FlushBufferedEvents(); await Frames(1);
            if (Cell() != (50, 50) || main.SelectedId != chosen) { faults.Add($"{at} selected {Cell()}"); main.SelectCell(50, 50); }
            await AllPanels(true); area = Control<PanelContainer>("PanelButtons").GetGlobalRect();
        }
        Vector2 beside = new(area.GetCenter().X, area.End.Y + 12); ClickAt(beside, true); ClickAt(beside, false); Input.FlushBufferedEvents(); await Frames(2); bool cellsThere = Cell() != (50, 50);
        Check($"a click on the panel buttons never selects a cell under them: {mode}", faults.Count == 0 && clicks > 40 && cellsThere, $"{clicks} clicks; just below them cell {Cell()}; {string.Join("; ", faults.Take(5))}", false);
    }

    /// <summary>The first image after a panel change is already the settled one, whenever in the frame the change comes.</summary>
    private async Task PanelFirstImageCheck(ViewMode mode)
    {
        Main main = viewer!; GetTree().Root.Size = new Vector2I(1920, 1080); main.SetViewMode(mode); await AllPanels(true); LookAt(mode, 3, new Vector2(57.3f, 48.6f));
        ViewCell cell = main.DisplayedFrame!.Cells.First(item => item.OrganismId.HasValue && item.X > 55 && item.Y > 47); main.SelectCell(cell.X, cell.Y); await Delay(.9); var faults = new List<string>(); var sizes = new List<string>();
        SubViewport picture = mode == ViewMode.Full3D ? main.FullView.BoardViewport : mode == ViewMode.Original2D ? main.BoardView.BoardViewport : main.DepthView.BoardViewport;
        foreach (bool late in new[] { false, true })
            foreach (Button button in new[] { main.FullViewButton, main.TopButton, main.RightButton, main.BottomButton })
                foreach (bool back in new[] { false, true })
                {
                    Vector2I before = picture.Size; void Change() { if (button.ToggleMode) button.ButtonPressed = back; else button.EmitSignal(Button.SignalName.Pressed); }
                    if (late) Callable.From(Change).CallDeferred(); else Change();
                    await Frames(1); using Image first = picture.GetTexture().GetImage(); await Frames(5); using Image settled = picture.GetTexture().GetImage(); sizes.Add($"{settled.GetSize()}");
                    if (before == settled.GetSize() || first.GetSize() != settled.GetSize() || !first.GetData().AsSpan().SequenceEqual(settled.GetData()))
                        faults.Add($"{button.Text} {(back ? "back" : "there")} {(late ? "late" : "early")}: {before} to {settled.GetSize()}, first {first.GetSize()}");
                }
        Check($"the first image after a panel change is already right: {mode}", faults.Count == 0, faults.Count == 0 ? string.Join(" ", sizes.Take(8)) : string.Join("; ", faults), false);
    }

    /// <summary>Panels, keys and buttons only look at a live world; hidden panels also stay hidden through a real restart.</summary>
    private async Task PanelLiveChecks(Main main)
    {
        string state = SimulationSnapshot.Capture().Sha256, random = Fistnet.Genepool.Dna.Common.RandomSource.State; long draws = Fistnet.Genepool.Dna.Common.RandomSource.DrawCount; ViewFrame shown = main.DisplayedFrame!;
        foreach (ViewMode mode in AllViews)
        {
            main.SetViewMode(mode); await Frames(1); Key(Godot.Key.H); await Frames(2); Key(Godot.Key.H); await Frames(1);
            foreach (Button button in new[] { main.TopButton, main.RightButton, main.BottomButton, main.FullViewButton, main.FullViewButton }) { Press(button); await Frames(1); }
            main.HistoryToggle.ButtonPressed = true; await AllPanels(true);
        }
        Check("panels leave state, RNG and draw count of the simulation unchanged", state == SimulationSnapshot.Capture().Sha256 && random == Fistnet.Genepool.Dna.Common.RandomSource.State &&
            draws == Fistnet.Genepool.Dna.Common.RandomSource.DrawCount && main.DisplayedFrame!.Season == shown.Season && main.DisplayedFrame.RunId == shown.RunId, $"season={shown.Season}; draws={draws}", false);
    }

    private async Task PanelRestartCheck(Main main)
    {
        await AllPanels(true); main.SetViewMode(ViewMode.Full3D); main.RightButton.ButtonPressed = false; main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2); long run = main.DisplayedFrame!.RunId;
        main.RestartButton.EmitSignal(Button.SignalName.Pressed); await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" } frame && frame.RunId != run && main.PendingCommand == 0, "restart with hidden panels", 60);
        bool hidden = SeenPanels() == (false, false, false); main.FullViewButton.EmitSignal(Button.SignalName.Pressed); await Frames(2);
        Check("hidden panels stay hidden through Restart and return as they were", hidden && SeenPanels() == (true, false, true) && IsWhole(ViewMode.Full3D), $"hidden={hidden}; then {SeenPanels()}", false);
    }

    private async Task PanelCaptures(Main main)
    {
        ViewFrame frame = main.DisplayedFrame!; ViewCell subject = frame.Cells.Where(cell => cell.OrganismId.HasValue).OrderBy(cell => Math.Abs(cell.X - 50) + Math.Abs(cell.Y - 50)).First();
        foreach (var (name, window, mode, panels) in new[] { ("visible", new Vector2I(1920, 1080), ViewMode.Full3D, (true, true, true)), ("hidden_full3d", new Vector2I(1920, 1080), ViewMode.Full3D, (false, false, false)),
            ("hidden_habitat", new Vector2I(1920, 1080), ViewMode.HabitatAngled, (false, false, false)), ("right_hidden", new Vector2I(1920, 1080), ViewMode.Full3D, (true, false, true)), ("visible_1024x640", new Vector2I(1024, 640), ViewMode.Full3D, (true, true, true)) })
        {
            GetTree().Root.Size = window; main.SetViewMode(mode); await AllPanels(true); main.HistoryToggle.ButtonPressed = window.Y >= 850;
            if (mode == ViewMode.Full3D) { main.FullView.SetPreset(Full3DPreset.Oblique); main.FullView.CenterOn(subject.X + .5f, subject.Y + .5f); } else { main.DepthView.SetDetailLevel(3); main.DepthView.CenterOn(subject.X + .5f, subject.Y + .5f); }
            Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(window.X / 2f, window.Y - 2), GlobalPosition = new Vector2(window.X / 2f, window.Y - 2) }); // no button looks pointed at
            main.TopButton.ButtonPressed = panels.Item1; main.RightButton.ButtonPressed = panels.Item2; main.BottomButton.ButtonPressed = panels.Item3; await Delay(1);
            using Image image = GetViewport().GetTexture().GetImage(); string path = Path.Combine(Path.GetDirectoryName(output)!, $"r04_panels_{name}.png");
            Check("panel capture: " + name, image.GetSize() == window && image.SavePng(path) == Error.Ok, $"{path}; board {BoardOf(mode).Size}", false);
        }
        GetTree().Root.Size = new Vector2I(1920, 1080); await AllPanels(true); main.SetViewMode(ViewMode.Full3D); await Frames(3);
    }
}

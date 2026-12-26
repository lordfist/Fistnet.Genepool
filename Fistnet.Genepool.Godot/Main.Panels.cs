using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The panels around the board: which are shown, and the board's picture staying in place when they come and go.</summary>
public partial class Main
{
    private const string FullViewTooltip = "Hide all panels, so the board fills the window (H).", ShowPanelsTooltip = "Show the panels that were visible before (H).";
    public Button TopButton { get; private set; } = null!;
    public Button RightButton { get; private set; } = null!;
    public Button BottomButton { get; private set; } = null!;
    public Button FullViewButton { get; private set; } = null!;
    /// <summary>The panels that are switched on. The choice lasts as long as the program runs.</summary>
    public (bool Top, bool Right, bool Bottom) Panels { get; private set; } = (true, true, true);
    private (bool Top, bool Right, bool Bottom) panelsBefore = (true, true, true);
    private MarginContainer outerMargin = null!;
    private PanelContainer boardPanel = null!;
    private Godot.Control boardSurface = null!;
    private Godot.Control[] topParts = System.Array.Empty<Godot.Control>(), bottomParts = System.Array.Empty<Godot.Control>();
    private (double Inspector, double Activity, int Patterns)? heldScroll;
    private bool stopShown;

    private static bool AnyShown((bool Top, bool Right, bool Bottom) panels) => panels.Top || panels.Right || panels.Bottom;

    private void BuildPanelButtons()
    {
        // The holder also takes the clicks between the buttons, so none of them reaches a cell.
        var holder = new PanelContainer { Name = "PanelButtons", MouseFilter = MouseFilterEnum.Stop, Position = new Vector2(8, 8) };
        holder.AddThemeStyleboxOverride("panel", Small(new Color(Background, .55f), Colors.Transparent, 3));
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore }; row.AddThemeConstantOverride("separation", 3); holder.AddChild(row);
        TopButton = Add("TopPanelButton", "Top", "Show or hide everything above the board.", value => SetPanels(Panels with { Top = value }));
        RightButton = Add("RightPanelButton", "Right", "Show or hide the tabs Organism, Patterns and Activity.", value => SetPanels(Panels with { Right = value }));
        BottomButton = Add("BottomPanelButton", "Bottom", "Show or hide the history charts and the line below them.", value => SetPanels(Panels with { Bottom = value }));
        FullViewButton = Add("FullViewButton", "Full view", FullViewTooltip, null); FullViewButton.Pressed += ToggleFullView;
        boardSurface.AddChild(holder);

        Button Add(string name, string text, string tooltip, Action<bool>? toggled)
        {
            // Without keyboard focus, so that a key meant for the board never presses one of them.
            var button = new Button { Name = name, Text = text, TooltipText = tooltip, ToggleMode = toggled != null, FocusMode = FocusModeEnum.None };
            button.AddThemeFontSizeOverride("font_size", 11);
            button.AddThemeStyleboxOverride("normal", Small(new Color("1d2a3b", .75f), new Color("35485d"), 7));
            button.AddThemeStyleboxOverride("hover", Small(new Color("2a4054"), Accent, 7));
            button.AddThemeStyleboxOverride("pressed", Small(new Color("23403d", .9f), new Color("466f68"), 7));
            button.AddThemeStyleboxOverride("hover_pressed", Small(new Color("2a4054"), Accent, 7));
            button.AddThemeColorOverride("font_color", toggled == null ? Ink : Muted); button.AddThemeColorOverride("font_pressed_color", Ink);
            if (toggled != null) button.Toggled += value => toggled(value);
            row.AddChild(button); return button;
        }
        static StyleBoxFlat Small(Color background, Color border, int padding)
        { StyleBoxFlat box = Box(background, border, padding); box.ContentMarginTop = box.ContentMarginBottom = 3; return box; }
    }

    private void ToggleFullView() => SetPanels(AnyShown(Panels) ? (false, false, false) : panelsBefore);

    private void SetPanels((bool Top, bool Right, bool Bottom) wanted)
    {
        if (AnyShown(Panels) && !AnyShown(wanted)) panelsBefore = Panels;
        bool rightLeaves = Panels.Right && !wanted.Right, rightReturns = !Panels.Right && wanted.Right;
        // Texts are renewed while they are hidden, and a hidden text has no reliable scroll range.
        if (rightLeaves) heldScroll ??= (InspectorText.GetVScrollBar().Value, ActivityText.GetVScrollBar().Value, PatternScroll.ScrollVertical);
        Panels = wanted;
        KeepView(ApplyPanels);
        if (rightReturns) ReturnScroll();
    }

    private ScrollContainer PatternScroll => (ScrollContainer)patternList.GetParent();

    /// <summary>The scroll ranges are right again only after the returned panel was laid out and drawn once.</summary>
    private async void ReturnScroll()
    {
        if (!IsInsideTree()) return;
        for (int i = 0; i < 2 && heldScroll != null && Panels.Right; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree() || !Panels.Right || heldScroll is not { } held) return;
            InspectorText.GetVScrollBar().Value = held.Inspector; ActivityText.GetVScrollBar().Value = held.Activity; PatternScroll.ScrollVertical = held.Patterns;
        }
        if (Panels.Right) heldScroll = null;
    }

    private void ApplyPanels()
    {
        foreach (Godot.Control part in topParts) part.Visible = Panels.Top;
        DetailTabs.Visible = Panels.Right;
        foreach (Godot.Control part in bottomParts) part.Visible = Panels.Bottom;
        AdaptHistory();
        bool any = AnyShown(Panels);
        foreach (var (side, width) in new[] { ("margin_left", 18), ("margin_right", 18), ("margin_top", 12), ("margin_bottom", 10) })
            outerMargin.AddThemeConstantOverride(side, any ? width : 0);
        if (any) boardPanel.RemoveThemeStyleboxOverride("panel"); else boardPanel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        TopButton.SetPressedNoSignal(Panels.Top); RightButton.SetPressedNoSignal(Panels.Right); BottomButton.SetPressedNoSignal(Panels.Bottom);
        FullViewButton.Text = any ? "Full view" : "Show panels"; FullViewButton.TooltipText = any ? FullViewTooltip : ShowPanelsTooltip;
    }

    /// <summary>The charts are on when the bottom is on and they are wanted. The checkbox always says what can be seen.</summary>
    private void AdaptHistory()
    {
        if (!built) return;
        bool visible = Panels.Bottom && (historyPreference ?? Size.Y >= 850);
        History.Visible = visible; HistoryToggle.SetPressedNoSignal(visible);
    }

    private void ChooseHistory(bool shown)
    {
        historyPreference = shown;
        if (shown && !Panels.Bottom) SetPanels(Panels with { Bottom = true }); else KeepView(ApplyPanels);
    }

    /// <summary>When the simulation stops by itself, its message must be readable. Once per stop, so the top can be hidden again.</summary>
    private void ShowStop(bool stopped)
    {
        if (stopped && !stopShown && !Panels.Top) SetPanels(Panels with { Top = true });
        stopShown = stopped;
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (!built || input is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.H, CtrlPressed: false, AltPressed: false, MetaPressed: false }) return;
        if (Settings.Visible || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        // Not in the middle of a drag, whose starting point belongs to the present board.
        if (Input.IsMouseButtonPressed(MouseButton.Right) || Input.IsMouseButtonPressed(MouseButton.Middle)) return;
        ToggleFullView(); GetViewport().SetInputAsHandled();
    }

    // ---- The picture stays in place ----

    /// <summary>What a view shows: the place in its middle, the pixels of a cell there, and whether it is the fitted whole board.</summary>
    private readonly record struct Look(Vector2 Place, float Cell, bool Fitted);
    // The last look chosen by the user, per view. Limits of a smaller or larger board can bend what is shown, but not this.
    private readonly Look?[] chosenLooks = new Look?[3];
    private Vector2 lookSize;
    private bool keepingView;

    private void WatchViews()
    {
        BoardView.ViewChanged += () => Touched(0); DepthView.ViewChanged += () => Touched(1); FullView.ViewChanged += () => Touched(2);
        void Touched(int view) { if (!keepingView) chosenLooks[view] = null; }
    }

    /// <summary>
    /// Changes the panels, lays the window out at once and gives every view its look again, all before the next picture is drawn.
    /// Cells keep their size on the screen, so a larger board shows more world around the same middle; a fitted board is fitted again.
    /// </summary>
    private void KeepView(Action change)
    {
        if (!IsInsideTree() || keepingView) { change(); return; }
        // Full 3D brings its camera up to date only while it is visible. Nothing is drawn or uploaded in between.
        bool fullShown = FullView.Visible; keepingView = true; FullView.Visible = true;
        try
        {
            for (int view = 0; view < 3; view++)
                if (chosenLooks[view] == null || lookSize != boardSurface.Size) chosenLooks[view] = LookOf(view);
            change(); SettleLayout();
            for (int view = 0; view < 3; view++) ShowLook(view, chosenLooks[view]!.Value);
            lookSize = boardSurface.Size;
        }
        finally
        {
            FullView.Visible = fullShown; FullView.BoardViewport.RenderTargetUpdateMode = RenderWhen(fullShown); keepingView = false;
        }
        UpdateViewStatus();
    }

    /// <summary>Containers normally sort their children late in the frame, after the views. Rows that wrap need a second pass.</summary>
    private void SettleLayout()
    {
        for (int pass = 0; pass < 5; pass++)
        {
            Vector2 before = boardSurface.Size;
            outerMargin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            Sort(outerMargin);
            if (pass > 0 && boardSurface.Size == before) return;
        }
        void Sort(Container container)
        {
            container.Notification((int)Container.NotificationSortChildren);
            foreach (Node child in container.GetChildren())
                if (child is Container { Visible: true } inner && inner != DetailTabs) Sort(inner);
        }
    }

    private float FlatCell => BoardView.CellCenter(1, 0).X - BoardView.CellCenter(0, 0).X;

    private Look LookOf(int view)
    {
        if (view == 1) return new Look(DepthView.GroundAt(DepthView.Size / 2), DepthView.ProjectedCellSize, DepthView.Zoom == 1);
        if (view == 2) return new Look(FullView.Focus, FullView.ProjectedCellSize, FullView.Zoom <= 1.0001f);
        float cell = FlatCell;
        return new Look((BoardView.Size / 2 - BoardView.CellCenter(0, 0)) / cell + new Vector2(.5f, .5f), cell, BoardView.Zoom == 1);
    }

    private void ShowLook(int view, Look look)
    {
        if (view == 1)
        {
            if (look.Fitted) { DepthView.Fit(); return; }
            DepthView.CenterOn(look.Place.X, look.Place.Y); // Also takes over the new size.
            DepthView.ZoomBy(look.Cell / DepthView.ProjectedCellSize); DepthView.CenterOn(look.Place.X, look.Place.Y);
        }
        else if (view == 2)
        {
            if (!look.Fitted) { FullView.ZoomBy(look.Cell / FullView.ProjectedCellSize); FullView.CenterOn(look.Place.X, look.Place.Y); }
            // Its Fit would also change the angle. Zooming out to the limit fits the board at the present one.
            if (look.Fitted || FullView.Zoom <= 1.0001f) { FullView.ZoomBy(1.01f); FullView.ZoomBy(.001f); }
        }
        else
        {
            if (look.Fitted) { BoardView.Fit(); return; }
            BoardView.PanBy(Vector2.Zero); BoardView.ZoomBy(look.Cell / FlatCell);
            BoardView.PanBy(BoardView.Size / 2 - BoardView.CellCenter(0, 0) - (look.Place - new Vector2(.5f, .5f)) * FlatCell);
        }
    }
}

using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The tab "Organism Brain": the short version, 340 pixels wide.</summary>
public sealed partial class BrainPanel : MarginContainer
{
    public Button LargerButton { get; } = Main.MakeButton("LargerBrainButton", "Larger view", () => { });
    /// <summary>Only in a GP16 world.</summary>
    public Button SignalsButton { get; } = Main.MakeButton("BrainSignalsButton", "Show signals on the board", () => { });
    public Label Title { get; } = Main.MakeLabel("", 14, Main.Accent);
    public Label Status { get; } = Main.MakeLabel("", 12);
    public Label Note { get; } = Main.MakeLabel("", 12, Main.Warm);
    public ScrollContainer Scroll { get; } = new() { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.ShowAlways };
    // The parts for signals stand behind the others here, whatever their place on the screen, and stay hidden in a GP8 world.
    public BrainCanvas[] Canvases { get; } = { new BrainSlots { Name = "TabSlots", Strongest = 3 }, new BrainInputs { Name = "TabInputs", Strongest = 5 }, new BrainLights { Name = "TabLights" }, new BrainHistory { Name = "TabHistory" },
        new BrainImpact { Name = "TabImpact", Visible = false }, new BrainSources { Name = "TabSources", Visible = false }, new BrainSent { Name = "TabSent", Visible = false } };

    public override void _Ready()
    {
        foreach (string side in new[] { "left", "right", "top", "bottom" }) AddThemeConstantOverride("margin_" + side, 10);
        var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 4); AddChild(column);
        var head = new HBoxContainer(); column.AddChild(head); Title.SizeFlagsHorizontal = SizeFlags.ExpandFill; Title.ClipText = true; Title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; Title.MouseFilter = MouseFilterEnum.Pass;
        head.AddChild(Title); LargerButton.CustomMinimumSize = new Vector2(0, 26); LargerButton.AddThemeFontSizeOverride("font_size", 12); LargerButton.TooltipText = "All 24 inputs of a neuron, both lights and the history, over the board. The world keeps running."; head.AddChild(LargerButton);
        foreach (Label label in new[] { Status, Note }) { label.AutowrapMode = TextServer.AutowrapMode.WordSmart; column.AddChild(label); }
        SignalsButton.CustomMinimumSize = new Vector2(0, 26); SignalsButton.AddThemeFontSizeOverride("font_size", 12); SignalsButton.Visible = false; SignalsButton.TooltipText = "Goes to Original 2D and shows how strongly every organism is sending."; column.AddChild(SignalsButton);
        column.AddChild(Scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; body.AddThemeConstantOverride("separation", 8); Scroll.AddChild(body);
        foreach (int part in new[] { 4, 5, 0, 1, 6, 2, 3 }) body.AddChild(Canvases[part]);
    }

    // While the larger view is open the tab stands at the lights, until the user scrolls it.
    private bool atLights;
    private int scrolledTo, scrollBefore;

    public void LargerShown(bool shown)
    {
        LargerButton.Text = shown ? "Close larger" : "Larger view";
        if (shown) { if (!atLights) scrollBefore = scrolledTo = Scroll.ScrollVertical; atLights = true; }
        else if (atLights && !ScrolledByUser()) { atLights = false; Scroll.ScrollVertical = scrollBefore; }
        else atLights = false;
    }

    private int LastScroll => (int)Math.Max(0, Scroll.GetVScrollBar().MaxValue - Scroll.GetVScrollBar().Page);
    private bool ScrolledByUser() => Scroll.ScrollVertical != scrolledTo && Scroll.ScrollVertical != Math.Min(scrolledTo, LastScroll);

    public override void _Process(double delta)
    {
        if (!atLights || !Canvases[2].IsVisibleInTree()) return;
        if (ScrolledByUser()) { atLights = false; return; }
        int lights = Math.Min((int)Canvases[2].Position.Y, LastScroll);
        if (Scroll.ScrollVertical != lights) Scroll.ScrollVertical = lights; scrolledTo = lights;
    }

    public void ShowScene(BrainScene scene)
    {
        Title.Text = Title.TooltipText = scene.Title; Status.Text = scene.Status; Note.Text = scene.Note; Note.Visible = scene.Note.Length > 0; LargerButton.Visible = scene.HasBrain; SignalsButton.Visible = scene.IsGp16;
        LargerButton.TooltipText = scene.IsGp16 ? "All inputs of the inference and action neurons, the signals and the history, over the board. The world keeps running." : "All 24 inputs of a neuron, both lights and the history, over the board. The world keeps running.";
        foreach (BrainCanvas canvas in Canvases) canvas.ShowScene(scene);
    }
}

/// <summary>The same brain over the whole board area, with every number. It takes all clicks, so none reaches the board below.</summary>
public sealed partial class BrainLargePanel : PanelContainer
{
    public Button CloseButton { get; } = Main.MakeButton("CloseBrainButton", "Close (Esc)", () => { });
    public Label Title { get; } = Main.MakeLabel("", 14, Main.Accent);
    public Label Status { get; } = Main.MakeLabel("", 12);
    public Label Note { get; } = Main.MakeLabel("", 12, Main.Warm);
    public ScrollContainer Scroll { get; } = new() { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.ShowAlways };
    public BrainCanvas[] Canvases { get; } = { new BrainSlots { Name = "LargeSlots" }, new BrainInputs { Name = "LargeInputs" }, new BrainLights { Name = "LargeLights" }, new BrainHistory { Name = "LargeHistory" },
        new BrainImpact { Name = "LargeImpact", Visible = false }, new BrainSources { Name = "LargeSources", Visible = false }, new BrainSent { Name = "LargeSent", Visible = false }, new BrainInference { Name = "LargeInference", Visible = false } };

    // Slots and lights on the left, inputs and history on the right. In a GP16 world what it received and sent is on the left too,
    // the inference neurons are on the right, and what the signals changed stands above both. These take the widths of the others.
    private readonly HBoxContainer body = new();

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Main.Surface, ContentMarginLeft = 10, ContentMarginRight = 6, ContentMarginTop = 8, ContentMarginBottom = 6 });
        var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 4); AddChild(column);
        var head = new HBoxContainer(); head.AddThemeConstantOverride("separation", 10); column.AddChild(head);
        // The panel buttons stay in the corner above this view.
        head.AddChild(new Godot.Control { CustomMinimumSize = new Vector2(228, 26), MouseFilter = MouseFilterEnum.Ignore });
        Title.SizeFlagsHorizontal = SizeFlags.ExpandFill; Title.ClipText = true; Title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; head.AddChild(Title);
        CloseButton.CustomMinimumSize = new Vector2(0, 26); CloseButton.AddThemeFontSizeOverride("font_size", 12); head.AddChild(CloseButton);
        foreach (Label label in new[] { Status, Note }) { label.AutowrapMode = TextServer.AutowrapMode.WordSmart; column.AddChild(label); }
        column.AddChild(Scroll);
        var all = new VBoxContainer(); all.AddThemeConstantOverride("separation", 10); Scroll.AddChild(all); all.AddChild(Canvases[4]); all.AddChild(body);
        foreach (int[] parts in new[] { new[] { 5, 0, 6, 2 }, new[] { 7, 1, 3 } })
        {
            var part = new VBoxContainer(); part.AddThemeConstantOverride("separation", 10); body.AddChild(part);
            foreach (int index in parts) part.AddChild(Canvases[index]);
        }
        Scroll.Resized += Arrange; Arrange();
    }

    /// <summary>Side by side as far as the board allows it. The neuron stands between its inputs only where both sides fit.</summary>
    private void Arrange()
    {
        float room = Scroll.Size.X - 14; if (room < 200) return;
        bool wide = room >= 280 + 18 + BrainInputs.WideFrom; float gap = wide ? 18 : 10, left = wide ? Math.Clamp(room - gap - 700, 280, 400) : 248, right = Math.Min(room - gap - left, 860);
        body.AddThemeConstantOverride("separation", (int)gap); float[] widths = { left, right, left, right };
        for (int i = 0; i < widths.Length; i++) Canvases[i].CustomMinimumSize = new Vector2(widths[i], Canvases[i].CustomMinimumSize.Y);
    }

    public void ShowScene(BrainScene scene)
    {
        Title.Text = scene.Title; Status.Text = scene.Status; Note.Text = scene.Note; Note.Visible = scene.Note.Length > 0;
        foreach (BrainCanvas canvas in Canvases) canvas.ShowScene(scene);
    }
}

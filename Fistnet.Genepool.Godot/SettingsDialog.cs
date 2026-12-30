using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

public partial class SettingsDialog : Window
{
    public event Action<SimulationRunOptions>? WorldRequested;
    public SimulationSettings Draft { get; private set; } = null!;
    public SpinBox Density { get; private set; } = null!;
    public SpinBox SeedValue { get; private set; } = null!;
    public CheckBox RandomSeed { get; private set; } = null!;
    public SpinBox CellFood { get; private set; } = null!;
    public SpinBox Regrowth { get; private set; } = null!;
    public SpinBox Reserves { get; private set; } = null!;
    public OptionButton Preset { get; private set; } = null!;
    public OptionButton FounderDna { get; private set; } = null!;
    public OptionButton Learning { get; private set; } = null!;
    public OptionButton Vitality { get; private set; } = null!;
    public OptionButton Predation { get; private set; } = null!;
    /// <summary>Both species options need neural brains. Under another learning rule they are disabled and left out of the new world.</summary>
    public CheckBox SameSpeciesOnly { get; private set; } = null!;
    public CheckBox CheckSpecies { get; private set; } = null!;
    /// <summary>The fields of <see cref="SurvivalNumber.All"/> by name, in a section that starts folded.</summary>
    public IReadOnlyDictionary<string, SpinBox> Numbers => numbers;
    public Button NumbersToggle { get; private set; } = null!;
    /// <summary>What the chosen template is, and whether the draft still equals it.</summary>
    public Label TemplateNote { get; private set; } = null!;
    public Button CreateButton { get; private set; } = null!;
    /// <summary>The size of the window on a screen that has room for it.</summary>
    public static readonly Vector2I NormalSize = new(630, 820);
    private static readonly SimulationPolicy Classic = new();
    private readonly Dictionary<string, SpinBox> numbers = new();
    private readonly Dictionary<string, Label> numberLabels = new();
    private GridContainer numberGrid = null!;
    private ScrollContainer scroll = null!;
    private Label error = null!;
    private bool built, loading = true;

    public override void _Ready() => Build();

    public void Open(SimulationRunOptions current)
    {
        Build(); Draft = new SimulationSettings(current); Preset.Select(Draft.Preset); LoadDraft();
        error.Text = "";
        PopupCenteredClamped(NormalSize, .92f);
    }

    public void ApplyPreset(int index)
    {
        Draft.ApplyPreset(index); Preset.Select(index); LoadDraft(); error.Text = "";
    }

    private void Build()
    {
        if (built) return;
        built = true; Title = "New simulation · starting settings"; Visible = false;
        // The longest choice, a learning rule, must still fit beside its label.
        Transient = true; Exclusive = true; MinSize = new Vector2I(620, 370);
        Theme = Main.CreateViewerTheme(); CloseRequested += Hide;
        var background = new ColorRect { Color = Main.Background, MouseFilter = Godot.Control.MouseFilterEnum.Ignore };
        background.SetAnchorsAndOffsetsPreset(Godot.Control.LayoutPreset.FullRect); AddChild(background);
        var margin = new MarginContainer(); margin.SetAnchorsAndOffsetsPreset(Godot.Control.LayoutPreset.FullRect);
        foreach (string side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 20);
        AddChild(margin);
        var shell = new VBoxContainer(); shell.AddThemeConstantOverride("separation", 12); margin.AddChild(shell);
        scroll = new ScrollContainer { Name = "SettingsScroll", SizeFlagsVertical = Godot.Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        shell.AddChild(scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = Godot.Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 12); scroll.AddChild(body);
        body.AddChild(Main.MakeLabel("A new world, your starting point", 23, Main.Accent));
        body.AddChild(Note("Choose a template, then change what you like. The settings are for a new world only. Nothing rescues a population that dies out."));
        var start = Grid("TemplateRow");
        Preset = Main.MakeOptions("Preset", SimulationSettings.PresetNames.ToArray()); Into(start, "Starting template", Preset);
        Preset.ItemSelected += index => ApplyPreset((int)index);
        TemplateNote = Note(""); TemplateNote.Name = "TemplateNote"; body.AddChild(TemplateNote);
        var grid = Grid("StartingValues");
        Density = Number("Density", 0, 100); SeedValue = Number("SeedValue", int.MinValue, int.MaxValue);
        CellFood = Number("CellFood", 0, 10); Regrowth = Number("Regrowth", 0, 10); Reserves = Number("Reserves", 0, 10);
        Row("Initial population (%)", Density);
        var seedRow = new HBoxContainer(); SeedValue.CustomMinimumSize = new Vector2(140, 34); seedRow.AddChild(SeedValue);
        RandomSeed = new CheckBox { Name = "RandomSeed", Text = "Random" }; seedRow.AddChild(RandomSeed);
        RandomSeed.Toggled += value => SeedValue.Editable = !value;
        Row("Seed", seedRow); Row("Food in each cell (0–10)", CellFood); Row("Food regrowth per cycle (0–10)", Regrowth); Row("Founder reserves (0–10)", Reserves);
        FounderDna = Main.MakeOptions("FounderDna", "Unrestricted random (default)", "Gather + reproduce"); Row("Founder DNA", FounderDna);
        FounderDna.TooltipText = "Two distinct random slots contain gather and reproduction. The other six genes and every direction remain random. This does not guarantee feeding, births or survival. Descendants inherit and mutate normally.";
        body.AddChild(Note("ADVANCED · CANDIDATE POLICIES\nOptional comparisons, not recommended or proven balance settings.", Main.Warm));
        var policies = Grid("Policies");
        Learning = Main.MakeOptions("Learning", "Repaired legacy", "Bounded exploration", "GP8 brains (experimental)", "GP16 distributed inference (experimental)");
        Vitality = Main.MakeOptions("Vitality", "Legacy overweight rule", "Capped health");
        Predation = Main.MakeOptions("Predation", "Damage only", "Actual reserve transfer");
        PolicyRow("Learning", Learning); PolicyRow("Vitality", Vitality); PolicyRow("Predation", Predation);
        SameSpeciesOnly = new CheckBox { Name = "SameSpeciesOnly", Text = "Same species only" }; PolicyRow("Communication", SameSpeciesOnly);
        CheckSpecies = new CheckBox { Name = "CheckSpecies", Text = "Check species" }; PolicyRow("Species sensor", CheckSpecies);
        body.AddChild(Note("A species is a pattern: the same eight action types in the same order. Both species options need GP8 or GP16 brains."));
        NumbersToggle = Main.MakeButton("NumbersToggle", "", () => ShowNumbers(!numberGrid.Visible)); NumbersToggle.Alignment = HorizontalAlignment.Left; body.AddChild(NumbersToggle);
        NumbersToggle.TooltipText = "What life costs in the new world: food, wounds, healing and age. The rules themselves stay the same.";
        numberGrid = Grid("SurvivalNumbers"); numberGrid.Visible = false;
        foreach (SurvivalNumber number in SurvivalNumber.All)
        {
            SpinBox box = Number(number.Name, number.Minimum, number.Maximum); if (number.Unit.Length > 0) box.Format = "%d " + number.Unit; numbers.Add(number.Name, box);
            // A label shows its tooltip only when it takes notice of the mouse.
            Label label = Into(numberGrid, $"{number.Label} ({number.Minimum}–{number.Maximum})", box); label.MouseFilter = Godot.Control.MouseFilterEnum.Pass; numberLabels.Add(number.Name, label);
        }
        body.AddChild(Note("A cycle is eight seasons. The board stays 100 × 100. The chosen seed and active settings remain visible in the viewer. Restart repeats the same configuration and seed."));
        error = Note("", Main.Error); error.Name = "SettingsError"; body.AddChild(error);
        var actions = new HBoxContainer(); actions.AddThemeConstantOverride("separation", 10); shell.AddChild(actions);
        var defaults = Main.MakeButton("DefaultsButton", "Restore defaults", () => ApplyPreset(SimulationSettings.RealismPreset)); actions.AddChild(defaults);
        defaults.TooltipText = "Loads Realism, the world this viewer starts with.";
        actions.AddChild(new Godot.Control { SizeFlagsHorizontal = Godot.Control.SizeFlags.ExpandFill });
        actions.AddChild(Main.MakeButton("CancelButton", "Cancel", Hide));
        CreateButton = Main.MakeButton("CreateButton", "Create world", CreateWorld, true); actions.AddChild(CreateButton);
        foreach (SpinBox field in new[] { Density, CellFood, Regrowth, Reserves }.Concat(numbers.Values)) field.ValueChanged += _ => Refresh();
        foreach (OptionButton field in new[] { FounderDna, Learning, Vitality, Predation }) field.ItemSelected += _ => Refresh();
        foreach (CheckBox field in new[] { SameSpeciesOnly, CheckSpecies }) field.Toggled += _ => Refresh();
        GridContainer Grid(string name)
        {
            var made = new GridContainer { Name = name, Columns = 2 }; made.AddThemeConstantOverride("h_separation", 18); made.AddThemeConstantOverride("v_separation", 10);
            body.AddChild(made); return made;
        }
        static Label Into(GridContainer rows, string text, Godot.Control control)
        { Label label = FieldLabel(text); rows.AddChild(label); control.SizeFlagsHorizontal = Godot.Control.SizeFlags.ExpandFill; rows.AddChild(control); return label; }
        void Row(string label, Godot.Control control) => Into(grid, label, control);
        void PolicyRow(string label, Godot.Control control) => Into(policies, label, control);
    }

    /// <summary>Unfolds or folds the survival numbers. Folded numbers keep their values and still count.</summary>
    public void ShowNumbers(bool show) { numberGrid.Visible = show; Refresh(); if (show) ScrollToNumbers(); }

    private async void ScrollToNumbers()
    {
        // The new height reaches the scroll range only after the containers have arranged themselves.
        for (int i = 0; i < 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (IsInstanceValid(this) && numberGrid.Visible) scroll.ScrollVertical = (int)NumbersToggle.Position.Y;
    }

    private void LoadDraft()
    {
        // Every field reports its own change. The draft may take over the fields only when all of them are loaded.
        loading = true;
        Density.Value = Draft.Density; SeedValue.Value = Draft.Seed; CellFood.Value = Draft.CellFood;
        Regrowth.Value = Draft.Regrowth; Reserves.Value = Draft.Reserves;
        FounderDna.Select((int)Draft.FounderDna); Learning.Select((int)Draft.Learning);
        Vitality.Select((int)Draft.Health); Predation.Select((int)Draft.Attack);
        RandomSeed.ButtonPressed = Draft.RandomSeed; SeedValue.Editable = !Draft.RandomSeed;
        SameSpeciesOnly.ButtonPressed = Draft.SameSpeciesOnly; CheckSpecies.ButtonPressed = Draft.CheckSpecies;
        var policy = Draft.LoadedPolicy;
        foreach (SurvivalNumber number in SurvivalNumber.All) numbers[number.Name].Value = number.Read(policy);
        Learning.TooltipText = $"Bounded option: {policy.ExternalContextLimit} external contexts, {policy.ExplorationPercent}% exploration. Unseen contexts are tried first. GP8: every organism has eight neurons that it inherits; it sees its surroundings and the signals of its neighbours. GP16: the same, and eight inference genes that send four signed channels and read those of the neighbours and of one distant place.";
        Vitality.TooltipText = $"Legacy: an organism dies at {Organism.OVERWEIGHT_DEATH} health. Capped: health stops at \"Maximum health\", one of the survival numbers.";
        Predation.TooltipText = "Reserve transfer: an attack costs reserves, and a direct kill takes over actual reserves of the victim within carrying capacity. Both amounts are survival numbers.";
        loading = false; Refresh();
    }

    /// <summary>After every change: what the draft now is, and which fields count.</summary>
    private void Refresh()
    {
        if (loading) return;
        Store(); UpdateSpeciesOptions(); UpdateNumbers();
        TemplateNote.Text = (Draft.IsChanged ? "Edited, so no longer exactly this template. " : "") + Draft.Preset switch
        {
            0 => "The settings of the world that is open now.",
            1 => "Classic numbers and unrestricted random founders.",
            SimulationSettings.RealismPreset => "The world this viewer starts with: the classic rules with its own starting food and survival numbers.",
            _ => "The classic world with this one change."
        };
    }

    private void UpdateNumbers()
    {
        SimulationPolicy realism = Realism.Create(0).Policy; int changed = 0;
        foreach (SurvivalNumber number in SurvivalNumber.All)
        {
            SpinBox box = numbers[number.Name]; bool used = number.Applies(Draft.Health, Draft.Attack); int classic = number.Read(Classic), real = number.Read(realism);
            if (used && (int)box.Value != classic) changed++;
            box.Editable = used; numberLabels[number.Name].Modulate = used ? Colors.White : new Color(1, 1, 1, .5f);
            box.TooltipText = numberLabels[number.Name].TooltipText = (used ? "" : $"Not used now. Choose \"{number.Needs}\" first.\n") + number.Meaning + (classic == real ? $"\nClassic and Realism: {classic}." : $"\nClassic {classic}, Realism {real}.");
        }
        NumbersToggle.Text = (numberGrid.Visible ? "−" : "+") + "  Survival numbers · " + (changed == 0 ? "all classic" : $"{changed} not classic");
    }

    private void UpdateSpeciesOptions()
    {
        bool brains = SimulationSettings.HasBrains((LearningPolicy)Learning.Selected);
        string unused = brains ? "" : "Not used with this learning rule. Choose GP8 or GP16 brains first.\n";
        SameSpeciesOnly.Disabled = CheckSpecies.Disabled = !brains;
        SameSpeciesOnly.TooltipText = unused + "On: lights A and B and the GP16 signals arrive only from organisms of the same species. Off: they arrive from every species. What an organism sees of others and what it can do to them stays the same.";
        CheckSpecies.TooltipText = unused + "On: each of the eight genes checks whether another organism of the same species is in its target direction. This is a sense with an inherited weight, not an action. It replaces the sensor \"Same gene sum\". Off: that sensor stays.";
    }

    public SimulationRunOptions ReadOptions(int generatedSeed)
    {
        foreach (var number in new[] { Density, SeedValue, CellFood, Regrowth, Reserves }) number.Apply();
        // A field writes its value into its text only when it is drawn. A folded one was not, so its text can be an old one.
        if (numberGrid.Visible) foreach (SpinBox number in numbers.Values) number.Apply();
        Store();
        return Draft.CreateOptions(generatedSeed);
    }

    private void Store()
    {
        Draft.Density = (int)Density.Value; Draft.Seed = (int)SeedValue.Value; Draft.RandomSeed = RandomSeed.ButtonPressed;
        Draft.CellFood = (int)CellFood.Value; Draft.Regrowth = (int)Regrowth.Value; Draft.Reserves = (int)Reserves.Value;
        Draft.FounderDna = (FounderRepertoire)FounderDna.Selected; Draft.Learning = (LearningPolicy)Learning.Selected;
        Draft.Health = (HealthPolicy)Vitality.Selected; Draft.Attack = (AttackPolicy)Predation.Selected;
        Draft.SameSpeciesOnly = SameSpeciesOnly.ButtonPressed; Draft.CheckSpecies = CheckSpecies.ButtonPressed;
        foreach (SurvivalNumber number in SurvivalNumber.All) number.Write(Draft, (int)numbers[number.Name].Value);
    }

    private void CreateWorld()
    {
        try
        {
            var options = ReadOptions(RandomSeed.ButtonPressed ? System.Security.Cryptography.RandomNumberGenerator.GetInt32(int.MaxValue) : 0);
            Hide(); WorldRequested?.Invoke(options);
        }
        catch (ArgumentException exception) { error.Text = "Please check the starting settings. " + exception.Message; }
    }

    private static SpinBox Number(string name, double minimum, double maximum) => new()
    // Commit complete input on submission/focus loss or ReadOptions; a lone '-' must remain editable.
    { Name = name, MinValue = minimum, MaxValue = maximum, Step = 1, Rounded = true, CustomMinimumSize = new Vector2(160, 34), UpdateOnTextChanged = false };
    private static Label FieldLabel(string text) => new() { Text = text, CustomMinimumSize = new Vector2(225, 0), VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private static Label Note(string text, Color? color = null)
    {
        var label = Main.MakeLabel(text, 14, color ?? Main.Muted); label.AutowrapMode = TextServer.AutowrapMode.WordSmart; return label;
    }
}

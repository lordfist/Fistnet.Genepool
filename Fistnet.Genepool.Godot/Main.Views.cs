using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

public partial class Main
{
    private Label ViewHint = null!;
    private readonly List<Button> detailButtons = new();
    private readonly List<ColorRect> foodSwatches = new();
    private readonly List<Button> presetButtons = new();
    private const string ActionsTooltip = "Habitat: quiet. Organism: muted outcomes throughout the visible area. Inspect: selected organism only. The latest completed season is shown; fast playback can skip seasons. Original 2D retains its limited event markers.";
    private const string FullActionsTooltip = "Movement and marks of the latest completed season: organisms glide, children grow, and the organ of the acting DNA slot moves and changes brightness. " +
        "Marks: muted for every cell at Organism, the selected organism only at Inspect. Untick for a board without any motion.";
    public ViewMode CurrentView { get; private set; }
    public bool IsDepthView => CurrentView is ViewMode.HabitatAngled or ViewMode.HabitatTopDown;

    /// <summary>Selects a view by its position in the selector.</summary>
    public void SetViewMode(int mode) => SetViewMode((ViewMode)mode);

    public void SetViewMode(ViewMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        bool entersFull3D = CurrentView != ViewMode.Full3D && mode == ViewMode.Full3D, panelTextChanges = entersFull3D || CurrentView == ViewMode.Full3D && mode != ViewMode.Full3D;
        CurrentView = mode;
        CameraBox.Select((int)mode);
        BoardView.Visible = mode == ViewMode.Original2D;
        DepthView.Visible = IsDepthView;
        FullView.Visible = mode == ViewMode.Full3D;
        Minimap.Visible = mode != ViewMode.Original2D;
        foreach (Button button in presetButtons) button.Visible = mode == ViewMode.Full3D;
        DetailBox.Visible = mode == ViewMode.Full3D;
        BoardView.ShowMarkers = DepthView.ShowMarkers = FullView.ShowMarkers = MarkersToggle.ButtonPressed;
        BoardView.ShowTrail = DepthView.ShowTrail = FullView.ShowTrail = TrailToggle.ButtonPressed;
        for (int i = 0; i < foodSwatches.Count; i++)
        {
            float t = i / 10f;
            foodSwatches[i].Color = mode != ViewMode.Original2D ? BoardView3D.FoodColor(i) :
                Color.Color8((byte)(17 + 99 * t), (byte)(28 + 160 * t), (byte)(37 + 99 * t));
        }
        // A hidden view must not consume a second GPU frame every refresh.
        if (BoardView.IsNodeReady()) BoardView.BoardViewport.RenderTargetUpdateMode = RenderWhen(BoardView.Visible);
        if (DepthView.IsNodeReady()) DepthView.BoardViewport.RenderTargetUpdateMode = RenderWhen(DepthView.Visible);
        if (FullView.IsNodeReady()) FullView.BoardViewport.RenderTargetUpdateMode = RenderWhen(FullView.Visible);
        if (IsDepthView) DepthView.Angled = mode == ViewMode.HabitatAngled;
        // Full 3D did not watch while it was hidden, so it starts at rest.
        if (DisplayedFrame is { } frame) { if (entersFull3D) FullView.SetFrame(frame, atRest: true); else ShowFrameInCurrentView(frame); }
        ShowSelectionInViews();
        if (panelTextChanges)
        {
            UpdateInspector();
            MarkersToggle.TooltipText = mode == ViewMode.Full3D ? FullActionsTooltip : ActionsTooltip;
        }
        UpdateSignals();
        UpdateViewStatus();
    }

    /// <summary>The one place that passes the selection and the highlighted pattern to every view, shown or hidden, and to the minimap.</summary>
    private void ShowSelectionInViews()
    {
        BoardView.SelectedCell = selectedCell; BoardView.SelectedOrganismId = selectedId; BoardView.HighlightedPattern = patternKey;
        DepthView.SelectedCell = selectedCell; DepthView.SelectedOrganismId = selectedId; DepthView.HighlightedPattern = patternKey;
        FullView.SelectedCell = selectedCell; FullView.SelectedOrganismId = selectedId; FullView.HighlightedPattern = patternKey;
        Minimap.HighlightedPattern = patternKey;
    }

    private static SubViewport.UpdateMode RenderWhen(bool shown) => shown ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;

    private void ShowFrameInCurrentView(ViewFrame frame)
    {
        if (CurrentView == ViewMode.Full3D) FullView.SetFrame(frame);
        else if (CurrentView == ViewMode.Original2D) BoardView.SetFrame(frame);
        else DepthView.SetFrame(frame);
    }

    private void FitView()
    {
        if (CurrentView == ViewMode.Full3D) FullView.Fit(); else if (IsDepthView) DepthView.Fit(); else BoardView.Fit();
    }
    private void ZoomView(float factor)
    {
        if (CurrentView == ViewMode.Full3D) FullView.ZoomBy(factor); else if (IsDepthView) DepthView.ZoomBy(factor); else BoardView.ZoomBy(factor);
    }
    private void SetDetailLevel(int level)
    {
        if (CurrentView == ViewMode.Full3D) { FullView.SetDetailLevel(level); return; }
        if (CurrentView == ViewMode.Original2D) SetViewMode(ViewMode.HabitatAngled);
        DepthView.SetDetailLevel(level);
    }
    private void FocusView()
    {
        if (CurrentView == ViewMode.Full3D) { FullView.FocusSelection(); return; }
        if (IsDepthView) { DepthView.FocusSelection(); return; }
        (int X, int Y)? position = selectedCell;
        if (DisplayedFrame?.Selected is { } selected && selected.Id == selectedId) position = (selected.X, selected.Y);
        if (position is not { } cell) return;
        BoardView.Fit(); BoardView.ZoomAt(SelectionZoom(cell), BoardView.CellCenter(cell.X, cell.Y));
        BoardView.PanBy(BoardView.Size / 2 - BoardView.CellCenter(cell.X, cell.Y));
    }

    private void UpdateViewStatus()
    {
        if (DepthView == null || FullView == null || ViewHint == null || Minimap == null) return;
        bool full = CurrentView == ViewMode.Full3D;
        ZoomLabel.Text = $"{(full ? FullView.Zoom : IsDepthView ? DepthView.Zoom : BoardView.Zoom) * 100:0}%";
        int detail = full ? FullView.DetailLevel : IsDepthView ? DepthView.DetailLevel : 0;
        for (int i = 0; i < detailButtons.Count; i++) detailButtons[i].SetPressedNoSignal(detail == i + 1);
        if (CurrentView == ViewMode.Original2D)
        {
            ViewHint.Text = SignalPresentation.Status(ChosenSignal, DisplayedFrame?.Gp16) ?? "Original 2D · wheel to zoom · right / middle drag to pan";
            return;
        }
        if (full)
        {
            string shown = detail switch
            {
                _ when !MarkersToggle.ButtonPressed => "quiet view",
                1 or 2 => "glides and births · zoom in for grass, organs and outcomes",
                3 => "acting organs stand out, with muted outcomes · latest displayed season",
                4 when !selectedId.HasValue => "moving organs · select an organism to inspect actions",
                _ => "moving organs and the focused organism's outcomes"
            };
            ViewHint.Text = $"Full 3D · {LevelName(detail)} · {shown}{(FullView.Detail == Full3DDetail.Low ? " · low detail" : "")} · drag to explore";
            Minimap.ViewArea = FullView.VisibleArea; Minimap.ViewFootprint = FullView.VisiblePolygon;
            ShowSelectionOnMinimap(FullView.SelectedCell);
            return;
        }
        string level = LevelName(DepthView.DetailLevel);
        string actions = DepthView.DetailLevel switch
        {
            3 when MarkersToggle.ButtonPressed => "muted outcomes · latest displayed season",
            4 when !selectedId.HasValue => "select an organism to inspect actions",
            4 when MarkersToggle.ButtonPressed => "focused organism's outcomes",
            _ => "quiet view"
        };
        ViewHint.Text = $"{level} · {actions} · drag to explore";
        Minimap.ViewArea = DepthView.VisibleArea;
        Minimap.ViewFootprint = DepthView.VisiblePolygon;
        ShowSelectionOnMinimap(DepthView.SelectedCell);
    }

    private static string LevelName(int level) => level switch { 1 => "World", 2 => "Habitat", 3 => "Organism", _ => "Inspect" };

    private void ShowSelectionOnMinimap((int X, int Y)? cell)
    {
        Minimap.SelectedCell = cell;
        if (DisplayedFrame?.Selected is { } selected && selected.Id == selectedId)
            Minimap.SelectedCell = (selected.X, selected.Y);
    }
}

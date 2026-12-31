#nullable enable
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Observatory;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>Observe only the live viewer. No waiting on the simulation, no extra observations requested from it.</summary>
public partial class Main
{
    private ObservatorySession? observatory;
    private Label? observatoryBadge;
    private string? badgeStatus;
    private bool headless, discardEncoding;
    private long drawRequested;
    private Task<ObsCapture>? encoding;
    // These can refresh independently of the half-second statistics update, e.g. on a click.
    private int? inspectorSeason, patternsSeason;
    private long? inspectorId;

    private void StartObservatory()
    {
        if (Engine.IsEditorHint()) return;
        try { observatory = ObservatorySession.Open(); }
        catch (Exception exception) { ShowObservatoryStatus("Unavailable · " + exception.GetType().Name); return; }
        if (observatory == null) return;
        headless = DisplayServer.GetName() == "headless";
        ShowObservatoryStatus(observatory.Status);
    }

    private void ShowObservatoryStatus(string status)
    {
        if (observatoryBadge == null)
        {
            // Use only the space between title and playback, never cover the board or widen the controls.
            viewerTitle.SizeFlagsHorizontal = SizeFlags.Fill;
            observatoryBadge = MakeLabel("", 13, Warm);
            observatoryBadge.Name = "ObservatoryStatus";
            observatoryBadge.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            observatoryBadge.ClipText = true;
            observatoryBadge.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            observatoryBadge.MouseFilter = MouseFilterEnum.Pass;
            viewerTitle.AddSibling(observatoryBadge);
        }
        badgeStatus = status;
        string caption = observatory == null ? "OBSERVATORY" : "OBSERVATORY · F8 pin";
        observatoryBadge.Text = "   " + caption + "   ·   " + status.ReplaceLineEndings(" ");
        observatoryBadge.TooltipText = caption + "\n" + status + (observatory == null ? "" :
            "\nF8 saves a protected snapshot of the viewer, not your desktop. Hiding panels does not stop recording.");
    }

    private void UpdateObservatory()
    {
        var session = observatory!;
        string status = session.Status;
        if (status != badgeStatus) ShowObservatoryStatus(status);
        if (encoding != null)
        {
            if (!encoding.IsCompleted) return;
            if (!discardEncoding) session.Submit(encoding.Result);
            discardEncoding = false;
            encoding = null;
        }
        if (!session.WantsCapture || DisplayedFrame == null) { CancelDrawRequest(); return; }
        string? note = NoPictureReason();
        if (note == null && drawRequested == 0)
        {
            drawRequested = Stopwatch.GetTimestamp();
            RenderingServer.FramePostDraw += CaptureDrawn;
            return;
        }
        if (note == null && Stopwatch.GetElapsedTime(drawRequested).TotalSeconds < 2) return;
        // The headless backend (or an occluded window) need not draw anything. Never read an old texture.
        CancelDrawRequest();
        session.Submit(Observation(DisplayedFrame, note ?? "No viewport draw within two seconds; data only."));
    }

    private string? NoPictureReason()
    {
        if (headless) return "Headless display; data only.";
        if (!IsVisibleInTree() || hostWindow is not { Visible: true } || hostWindow.Mode == Window.ModeEnum.Minimized)
            return "Viewer hidden or minimized; data only.";
        Vector2 size = GetViewport().GetVisibleRect().Size;
        if (size.X * size.Y > 16_777_216) return "Viewport above the 16 Mi-pixel readback limit; data only.";
        return null;
    }

    private void CancelDrawRequest()
    {
        if (drawRequested == 0) return;
        RenderingServer.FramePostDraw -= CaptureDrawn;
        drawRequested = 0;
    }

    private void CaptureDrawn()
    {
        CancelDrawRequest();
        if (closing || observatory is not { WantsCapture: true } session || DisplayedFrame is not { } frame) return;
        // Read the displayed references here, not LatestFrame or a later UI tick. Full 3D uploads at FramePreDraw.
        var board = CurrentView == ViewMode.Full3D ? FullView.Frame : IsDepthView ? DepthView.Frame : BoardView.Frame;
        var capture = Observation(frame, ReferenceEquals(frame, board) ? NoPictureReason() : "Board frame changed; data only.");
        if (capture.ImageNote != null) { session.Submit(capture); return; }
        long start = Stopwatch.GetTimestamp();
        Image? image;
        try { image = GetViewport().GetTexture().GetImage(); }
        catch (Exception exception)
        {
            session.Submit(capture with { ReadbackMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                ImageNote = "Viewport readback failed: " + exception.GetType().Name });
            return;
        }
        capture = capture with { ReadbackMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds };
        // One private, detached CPU image in flight. No scene tree or rendering server calls from the encoder.
        encoding = Task.Run(() => EncodeObservation(capture, image));
    }

    private static ObsCapture EncodeObservation(ObsCapture capture, Image? image)
    {
        const int maxSide = 4096, maxBytes = 3_750_000;
        try
        {
            using (image)
            {
                if (image == null || image.IsEmpty()) return capture with { ImageNote = "Viewport returned no pixels." };
                int width = image.GetWidth(), height = image.GetHeight();
                double scale = Math.Min(1, (double)maxSide / Math.Max(width, height));
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    if (scale < 1) image.Resize(Math.Max(1, (int)(image.GetWidth() * scale)),
                        Math.Max(1, (int)(image.GetHeight() * scale)), Image.Interpolation.Bilinear);
                    byte[] png = image.SavePngToBuffer();
                    if (png.Length == 0) return capture with { ImageNote = "PNG encoder returned no pixels." };
                    if (png.Length <= maxBytes && image.GetWidth() <= maxSide && image.GetHeight() <= maxSide)
                        return capture with { Png = png, ImageNote = width == image.GetWidth() && height == image.GetHeight() ? null :
                            $"Resized from {width}x{height} to {image.GetWidth()}x{image.GetHeight()} for the image reader." };
                    scale = Math.Min(.8, .9 * Math.Sqrt((double)maxBytes / png.Length));
                }
                return capture with { ImageNote = "PNG too large after resizing; data only." };
            }
        }
        catch (Exception exception) { return capture with { ImageNote = "PNG encoding failed: " + exception.GetType().Name }; }
    }

    private ObsCapture Observation(ViewFrame frame, string? note)
    {
        bool full = CurrentView == ViewMode.Full3D;
        Look look = LookOf(full ? 2 : IsDepthView ? 1 : 0);
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        Rect2 board = boardSurface.GetGlobalRect();
        bool tab = BrainTab.IsVisibleInTree(), large = BrainLarge.IsVisibleInTree();
        BrainScene? brain = large ? BrainLarge.Canvases[0].Scene : tab ? BrainTab.Canvases[0].Scene : null;
        var viewer = new
        {
            schemaVersion = 1, engineRunId = frame.RunId, frame.Season, frame.AcknowledgedCommand,
            frame.Status, frame.IsRunning, pendingCommand, pendingText, speed = SpeedBox.Text,
            selectedId, selectedCell = selectedCell is { } cell ? new { cell.X, cell.Y } : null,
            selectionCommand, selectionPending = selectionCommand > frame.AcknowledgedCommand,
            frameSelectedId = frame.Selected?.Id, highlightedPattern = patternKey,
            detailsSeason = detailedFrame?.Season, detailsHeld = PanelHeld, inspectorSeason, inspectorId, patternsSeason,
            brainFrameRunId = brainShown?.Frame?.RunId, brainFrameSeason = brainShown?.Frame?.Season,
            brainSeason = brain?.Brain?.Season,
            brainTurnSeason = brain?.Turn?.Season, brainState = brain?.State, brainOrganismId = brain?.Organism?.Id,
            brainSlot = brain?.HasBrain == true ? (int?)brain.Focus : null, pinnedSlot = brainSlot,
            brainInference = brain?.Signals != null ? (int?)brain.InferenceFocus : null, pinnedInference = brainInference,
            panels = new { Panels.Top, Panels.Right, Panels.Bottom }, history = History.Visible,
            activeTab = DetailTabs.GetTabTitle(DetailTabs.CurrentTab), brainTab = tab, brainLarge = large,
            settingsVisible = Settings.Visible, viewport = new { width = viewport.X, height = viewport.Y },
            boardRect = new { x = board.Position.X, y = board.Position.Y, width = board.Size.X, height = board.Size.Y },
            view = CurrentView, layer = LayerBox.Text, signalsAvailable = SignalsAvailable, signal = ChosenSignal,
            signalLinks = LinksToggle.ButtonPressed, trail = TrailToggle.ButtonPressed, actions = MarkersToggle.ButtonPressed,
            zoom = full ? FullView.Zoom : IsDepthView ? DepthView.Zoom : BoardView.Zoom,
            detailLevel = full ? FullView.DetailLevel : IsDepthView ? (int?)DepthView.DetailLevel : null,
            camera = new { centerX = Finite(look.Place.X), centerY = Finite(look.Place.Y), pixelsPerCell = Finite(look.Cell), look.Fitted },
            full3D = full ? new { FullView.Preset, FullView.ElevationDegrees, FullView.Distance, FullView.Detail, FullView.IsMoving } : null
        };
        return new ObsCapture(frame, detailedFrame, viewer, null, DateTimeOffset.UtcNow, 0, note);
        static float? Finite(float value) => float.IsFinite(value) ? value : null;
    }

    private async Task StopObservatoryAsync()
    {
        if (observatory is not { } session) return;
        observatory = null;
        CancelDrawRequest();
        try
        {
            if (encoding != null)
            {
                ObsCapture capture = await encoding.WaitAsync(TimeSpan.FromSeconds(2));
                if (!discardEncoding) session.Submit(capture);
            }
        }
        catch (TimeoutException) { GD.PushWarning("Observatory: image encoding did not finish before closing."); }
        finally { session.Dispose(); }
        try { await session.Completion.WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (Exception exception) { GD.PushWarning("Observatory: close not confirmed: " + exception.GetType().Name); }
    }
}

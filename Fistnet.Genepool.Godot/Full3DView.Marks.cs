using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The flat layer over the Full 3D picture: selected trail, marks of the displayed season and the selection.</summary>
public partial class Full3DView : IMarkedBoard
{
    /// <summary>Cells smaller than this carry no mark, whatever the size in the middle of the picture is.</summary>
    private const float MarkedCellPixels = 32;
    /// <summary>
    /// Nor do cells that look flatter than this. Towards the horizon they stay wide for long, and their marks would pile up.
    /// In the Oblique preset every cell of 32 pixels is just high enough.
    /// </summary>
    internal const float MarkedCellHeight = 12;
    private ActionMarks? marks;
    private bool showTrail;

    public bool ShowTrail { get => showTrail; set { if (showTrail == value) return; showTrail = value; overlay?.QueueRedraw(); } }
    /// <summary>Marks drawn for the displayed season. They stay until the next season is shown, also while paused.</summary>
    public int ActionCueCount { get; private set; }

    private static Vector3 GroundCentre(int x, int y) => new(x + .5f, 0, y + .5f);
    private bool InFront(int x, int y) => (GroundCentre(x, y) - cameraPosition).Dot(cameraForward) > .05f;

    /// <summary>Height in pixels of a cell on the ground: its width, squeezed the more the flatter the camera looks at it.</summary>
    private float CellHeightAt(Vector3 ground) { float width = CellPixelsAt(ground); return width * width * cameraPosition.Y / FocalPixels; }

    /// <summary>Whether any ground of this cell is in the picture.</summary>
    private bool CellInPicture(int x, int y)
    {
        Vector3 centre = GroundCentre(x, y);
        foreach (Plane plane in frustum)
            if (plane.DistanceTo(centre) > (MathF.Abs(plane.Normal.X) + MathF.Abs(plane.Normal.Z)) * .5f) return false;
        return true;
    }

    bool IMarkedBoard.InWorld(int x, int y) => BoardPresentation.ContainsCell(x, y, frame!.Width, frame.Height);
    Vector2 IMarkedBoard.MarkPoint(int x, int y) => camera!.UnprojectPosition(GroundCentre(x, y));
    float IMarkedBoard.MarkCellSize(Vector2 ground) => CellPixelsAt(new Vector3(ground.X, 0, ground.Y));

    bool IMarkedBoard.ShowsTrail(ViewAction action) => InFront(action.SourceX, action.SourceY) && InFront(action.DestinationX, action.DestinationY) &&
        (CellInPicture(action.SourceX, action.SourceY) || CellInPicture(action.DestinationX, action.DestinationY));

    /// <summary>A mark belongs to the cell where its actor stands. Everything it points at must be in front of the camera too.</summary>
    bool IMarkedBoard.ShowsMark(ViewAction action)
    {
        var (x, y) = action.Moved ? (action.DestinationX, action.DestinationY) : (action.SourceX, action.SourceY);
        bool Reachable(int column, int row) => !BoardPresentation.ContainsCell(column, row, frame!.Width, frame.Height) || InFront(column, row);
        return InFront(x, y) && CellPixelsAt(GroundCentre(x, y)) >= MarkedCellPixels && CellHeightAt(GroundCentre(x, y)) >= MarkedCellHeight && CellInPicture(x, y) && Reachable(action.SourceX, action.SourceY) &&
            Reachable(action.TargetX, action.TargetY) && (!action.BirthPlaced || Reachable(action.BirthX, action.BirthY));
    }

    private void DrawOverlay()
    {
        ActionCueCount = 0;
        if (overlay == null || frame == null || Size.Y <= 0) return;
        float scale = viewport!.Size.Y / Math.Max(1, Size.Y);
        int detail = DetailLevel;
        // Quieter than in Habitat, because here the acting organs themselves light up.
        marks ??= new ActionMarks(this) { MutedStrength = .6f }; marks.Begin(overlay, viewport.Size, scale);
        if (showTrail && detail >= 3 && frame.Selected != null && frame.Selected.Id == selectedOrganismId) marks.DrawTrail(frame, Math.Max(1, scale));
        if (showMarkers && detail >= 3) ActionCueCount = marks.DrawSeason(frame, detail == 4, selectedOrganismId);
        DrawSelection(scale);
    }

    private void DrawSelection(float scale)
    {
        if (SelectedPosition() is not { } selected || !BoardPresentation.ContainsCell(selected.X, selected.Y, frame!.Width, frame.Height)) return;
        var center = new Vector3(selected.X + .5f, 0, selected.Y + .5f);
        float depth = (center - cameraPosition).Dot(cameraForward);
        if (depth <= .01f) return;
        float cell = FocalPixels / depth;
        if (!selected.Alive)
        {
            Vector2 position = camera!.UnprojectPosition(center);
            float size = Math.Clamp(cell * .25f, 4, 15) * scale;
            marks!.Cross(position + new Vector2(size, -size), size * .5f, new Color(.77f, .72f, .61f, .65f), Math.Max(1, scale));
            return;
        }
        float radius = Math.Max(.50f, 5 / cell);
        var points = new Vector2[41];
        for (int i = 0; i < points.Length; i++)
        {
            float angle = i * Mathf.Tau / (points.Length - 1);
            Vector3 point = center + new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * radius;
            if (camera!.IsPositionBehind(point)) return;
            points[i] = camera.UnprojectPosition(point);
        }
        overlay!.DrawPolyline(points, new Color("ffe59a"), Math.Max(1.5f, 2 * scale), true);
    }
}

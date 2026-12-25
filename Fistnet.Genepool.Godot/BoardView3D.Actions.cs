using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

public partial class BoardView3D : IMarkedBoard
{
    private ActionMarks? marks;
    private Vector2 overlayScale;
    public int VisibleWorldEdgeCount
    {
        get
        {
            if (frame == null) return 0;
            Vector2[] corners = WorldCorners();
            int count = 0;
            for (int i = 0; i < 4; i++)
            {
                Vector2 a = ProjectGround(corners[i]), b = ProjectGround(corners[(i + 1) % 4]);
                if (ClipLineToView(ref a, ref b, Size)) count++;
            }
            return count;
        }
    }

    private (int X, int Y)? SelectedPosition()
    {
        if (frame == null) return null;
        if (selectedOrganismId.HasValue)
        {
            if (frame.Selected != null && frame.Selected.Id == selectedOrganismId)
                return (frame.Selected.X, frame.Selected.Y);
            foreach (ViewCell cell in frame.Cells)
                if (cell.OrganismId == selectedOrganismId) return (cell.X, cell.Y);
        }
        return selectedCell;
    }

    private bool InWorld(int x, int y) => frame != null && BoardPresentation.ContainsCell(x, y, frame.Width, frame.Height);
    private bool VisibleAction(ViewAction action) => IsCellVisible(action.SourceX, action.SourceY) ||
        IsCellVisible(action.DestinationX, action.DestinationY) || IsCellVisible(action.TargetX, action.TargetY) ||
        (action.BirthPlaced && IsCellVisible(action.BirthX, action.BirthY));
    private Vector2 ActionPoint(int x, int y) => ProjectGround(new Vector2(x + .5f, y + .5f)) * overlayScale;
    bool IMarkedBoard.InWorld(int x, int y) => InWorld(x, y);
    Vector2 IMarkedBoard.MarkPoint(int x, int y) => ActionPoint(x, y);
    float IMarkedBoard.MarkCellSize(Vector2 ground) => ProjectedCellSizeAt(ground);
    bool IMarkedBoard.ShowsTrail(ViewAction action) => VisibleAction(action);
    bool IMarkedBoard.ShowsMark(ViewAction action) => VisibleAction(action);
    private Vector2[] WorldCorners() => new[] { Vector2.Zero, new Vector2(frame!.Width, 0),
        new Vector2(frame.Width, frame.Height), new Vector2(0, frame.Height) };

    // Clip projected world edges to the window. Interior viewport crops never acquire a rim.
    private static bool ClipLineToView(ref Vector2 a, ref Vector2 b, Vector2 size)
    {
        Vector2 start = a, delta = b - a;
        float enter = 0, leave = 1;
        bool Clip(float p, float q)
        {
            if (Math.Abs(p) < .00001f) return q >= 0;
            float t = q / p;
            if (p < 0) { if (t > leave) return false; enter = Math.Max(enter, t); }
            else { if (t < enter) return false; leave = Math.Min(leave, t); }
            return true;
        }
        if (!Clip(-delta.X, start.X) || !Clip(delta.X, size.X - start.X) ||
            !Clip(-delta.Y, start.Y) || !Clip(delta.Y, size.Y - start.Y)) return false;
        a = start + delta * enter; b = start + delta * leave;
        return true;
    }

    public static string ClassifyActionCue(ViewAction action) => action.Moved ? "move" : action.BirthPlaced ? "birth" :
        action.Mutations > 0 ? "mutate" :
        action.Damage > 0 ? "attack" : action.FoodGathered > 0 ? "gather" : action.FoodTransferred > 0 ? "transfer" :
        action.FoodSpent > 0 && action.Action.Contains("Eat", StringComparison.OrdinalIgnoreCase) ? "consume" :
        action.Healing > 0 ? "heal" :
        action.Action.Equals("Wait", StringComparison.OrdinalIgnoreCase) ? "wait" : "ineffective";

    private void DrawOverlay()
    {
        ActionCueCount = 0;
        if (overlay == null || frame == null || Size.X <= 0 || Size.Y <= 0) return;
        Vector2 localSize = Size;
        Vector2I viewportSize = viewport!.Size;
        overlayScale = new Vector2(viewportSize.X / localSize.X, viewportSize.Y / localSize.Y);
        int detail = DetailLevel;
        float deviceScale = viewportSize.Y / Math.Max(1, localSize.Y);
        float width = Math.Max(1, deviceScale);
        marks ??= new ActionMarks(this); marks.Begin(overlay, viewportSize, deviceScale);
        Vector2[] corners = WorldCorners();
        for (int i = 0; i < 4; i++)
        {
            Vector2 a = ProjectGround(corners[i]), b = ProjectGround(corners[(i + 1) % 4]);
            if (ClipLineToView(ref a, ref b, localSize))
                overlay.DrawLine(a * overlayScale, b * overlayScale, new Color("c2ac7480"), width, true);
        }

        if (showTrail && detail >= 3 && frame.Selected != null && frame.Selected.Id == selectedOrganismId) marks.DrawTrail(frame, width);
        if (MarkersVisible && detail >= 3) ActionCueCount = marks.DrawSeason(frame, detail == 4, selectedOrganismId);
        if (SelectedPosition() is { } selected && InWorld(selected.X, selected.Y) && IsCellVisible(selected.X, selected.Y))
        {
            Vector2 position = ActionPoint(selected.X, selected.Y);
            if (SelectionIsHistorical)
            {
                // This cell records where a selected life ended; a later occupant does not inherit selection.
                float historicalSize = Math.Clamp(ProjectedCellSizeAt(new Vector2(selected.X + .5f, selected.Y + .5f)) * .25f, 4, 15) * deviceScale;
                marks.Cross(position + new Vector2(historicalSize, -historicalSize), historicalSize * .5f,
                    new Color(.77f, .72f, .61f, .65f), width);
                return;
            }
            Vector2 groundCenter = new(selected.X + .5f, selected.Y + .5f);
            float radius = Math.Max(.45f, 5 / Math.Max(.01f, ProjectedCellSizeAt(groundCenter)));
            const int sides = 36;
            var points = new Vector2[sides + 1];
            for (int i = 0; i <= sides; i++)
            {
                float theta = i * Mathf.Tau / sides;
                points[i] = ProjectGround(groundCenter + new Vector2(MathF.Cos(theta), MathF.Sin(theta)) * radius) * overlayScale;
            }
            overlay.DrawPolyline(points, new Color("ffe59a"), Math.Max(1.5f, 2 * deviceScale), true);
            overlay.DrawCircle(position, Math.Max(1.2f, 1.5f * deviceScale), new Color("fff4ca"));
        }
    }
}

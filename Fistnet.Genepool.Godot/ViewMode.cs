namespace Fistnet.Genepool.GodotViewer;

/// <summary>The selectable board views, in the order the view selector lists them.</summary>
public enum ViewMode
{
    HabitatAngled = 0,
    HabitatTopDown = 1,
    Original2D = 2,
    Full3D = 3
}

/// <summary>Full 3D camera presets. Zoom and pan stay free after choosing one.</summary>
public enum Full3DPreset
{
    Fit = 0,
    Oblique = 1,
    Side = 2
}

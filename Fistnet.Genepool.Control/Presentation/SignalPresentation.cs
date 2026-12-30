#nullable enable
using System;
using System.Collections.Generic;

namespace Fistnet.Genepool.Control.Presentation;

/// <summary>What the Original 2D board shows of a GP16 world instead of food and DNA colours.</summary>
public enum SignalMode { Off, Activity, Channel1, Channel2, Channel3, Channel4, Influence }

/// <summary>One connection of the followed organism's last watched decision: from a place it read to the place where it decided.</summary>
/// <param name="Source">The place that was read, with what was delivered.</param>
/// <param name="X">Where the decision was made, as is Y. The organism can stand elsewhere now.</param>
/// <param name="Width">Delivered channels: 4 for a neighbour, 2 or 1 for the distant place, 0 when nobody was there.</param>
public sealed record SignalLink(ViewSource Source, int X, int Y, int Width, bool Distant);

/// <summary>Engine-independent rules for showing signals over detached observation values.</summary>
public static class SignalPresentation
{
}

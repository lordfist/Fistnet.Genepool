using System;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>
    /// What a GP16 organism has besides its GP8 brain: eight inference genes, their activations, the four signed
    /// channels it sends, and the place it listens to. The genes and the place are inherited; the rest belongs to one life.
    /// </summary>
    public sealed class Gp16Brain
    {
        private readonly float[] weights = new float[8 * 33];
        private readonly float[] activations = new float[8];
        // Others hear only the published channels. The pending ones wait for the end of the season.
        private readonly float[] pending = new float[4], published = new float[4];
        private int offsetX, offsetY;

        public ReadOnlySpan<float> Weights => weights;
        public ReadOnlySpan<float> Activations => activations;
        /// <summary>What this organism has sent since the end of the last season.</summary>
        public ReadOnlySpan<float> Published => published;
        /// <summary>The one distant cell it listens to, relative to its own.</summary>
        public int OffsetX => offsetX;
        public int OffsetY => offsetY;
    }
}

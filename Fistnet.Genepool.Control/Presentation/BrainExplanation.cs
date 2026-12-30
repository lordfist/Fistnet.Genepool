using System;
using System.Collections.Generic;
using System.Linq;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Control.Presentation
{
    /// <summary>One input of a neuron: what came in, the inherited weight, and their product, which is what counts in the sum.</summary>
    public sealed record BrainTerm(string Name, float Value, float Weight, float Product);

    /// <summary>
    /// One neuron of a recorded decision. Values, weights, biases, rate and activation are the recorded ones. The products,
    /// <paramref name="Sum"/> and the light parts are worked out again from them, with the unrounded numbers.
    /// </summary>
    /// <param name="Slot">From 0. The names in <paramref name="Memory"/> are for people and count from 1.</param>
    /// <param name="Sum">z, or null when no action was possible: then the brain calculated nothing.</param>
    /// <param name="Activation">The recorded new activation, or null for the same reason.</param>
    /// <param name="LightA">New activation times the weight for light A, or null for the same reason.</param>
    public sealed record BrainNeuron(int Slot, IReadOnlyList<BrainTerm> Sensors, IReadOnlyList<BrainTerm> Memory, float Bias, float Learned, float Rate,
        float? Sum, float? Activation, float WeightA, float WeightB, float? LightA, float? LightB, bool Eligible, bool Chosen)
    {
        /// <summary>What the eight new inference values N1 to N8 contributed; <see cref="Sum"/> includes them. Empty in a GP8 world.</summary>
        public IReadOnlyList<BrainTerm> Inference { get; init; } = Array.Empty<BrainTerm>();
    }

    /// <summary>Turns a recorded decision into the numbers a viewer shows. It never asks the simulation or the kernel again.</summary>
    public static class BrainExplanation
    {
        /// <summary>The sixteen sensors in the order of their columns (docs/GP8.md, "What a gene sees"), without CheckSpecies. See <see cref="SensorName"/>.</summary>
        public static readonly IReadOnlyList<string> SensorNames = Array.AsReadOnly(new[]
        {
            "Own health", "Own reserves", "Own food in reach", "Own age", "Action possible", "Target on the board", "Someone there", "Target is itself",
            "Same gene sum", "Target health", "Target reserves", "Target food in reach", "Target light A", "Target light B", "Light A around", "Light B around"
        });

        /// <summary>How each sensor value is made; all are limited to 0–1.</summary>
        public static readonly IReadOnlyList<string> SensorScales = Array.AsReadOnly(new[]
        {
            "health / 50", "reserves / 10", "food / 10", "age / 255", "yes = 1", "yes = 1", "yes = 1", "yes = 1",
            "another organism, yes = 1", "health / 50", "reserves / 10", "food / 10", "on = 1", "on = 1", "cells with light A / 8", "cells with light B / 8"
        });

        /// <summary>The name of a sensor in a world with or without CheckSpecies, which replaces the comparison of gene sums.</summary>
        public static string SensorName(int sensor, bool checkSpecies) => checkSpecies && sensor == CheckSpeciesGene.Sensor ? "Same species" : SensorNames[sensor];

        public static string SensorScale(int sensor, bool checkSpecies) =>
            checkSpecies && sensor == CheckSpeciesGene.Sensor ? "another organism of the same species in the target cell, yes = 1" : SensorScales[sensor];

        /// <summary>The same steps in the same order as <see cref="Gp8Kernel.Decide"/>, each rounded to 32 bits, so that the sum is the brain's own.</summary>
        public static BrainNeuron Neuron(ViewBrainTurn turn, int slot)
        {
            if (turn == null || !turn.Looked) throw new ArgumentException("This turn has no inputs.", nameof(turn));
            if (slot < 0 || slot >= Gp8Kernel.Slots) throw new ArgumentOutOfRangeException(nameof(slot));
            float Weight(int column) => turn.Weights[slot * Gp8Kernel.Row + column];
            float bias = Weight(Gp8Kernel.Bias), sum = (float)(bias + turn.Learned[slot]);
            var sensors = new BrainTerm[Gp8Kernel.Sensors];
            var memory = new BrainTerm[Gp8Kernel.Slots];
            for (int k = 0; k < sensors.Length; k++)
            {
                float value = turn.Sensors[slot * Gp8Kernel.Sensors + k], product = (float)(Weight(k) * value);
                sensors[k] = new BrainTerm(SensorName(k, turn.CheckSpecies), value, Weight(k), product);
                sum = (float)(sum + product);
            }
            for (int j = 0; j < memory.Length; j++)
            {
                float value = turn.Before[j], product = (float)(Weight(Gp8Kernel.Recurrent + j) * value);
                memory[j] = new BrainTerm("Slot " + (j + 1) + " before", value, Weight(Gp8Kernel.Recurrent + j), product);
                sum = (float)(sum + product);
            }
            BrainTerm[] inference = turn.Gp16 == null ? Array.Empty<BrainTerm>() : new BrainTerm[Gp16Explanation.Rows];
            for (int i = 0; i < inference.Length; i++)
            {
                inference[i] = Gp16Explanation.Part(turn.Gp16, i, Gp16Explanation.Actions + slot, Gp16Explanation.NeuronNames[i]);
                sum = (float)(sum + inference[i].Product);
            }
            bool made = turn.Kind == ViewTurnKind.Decision;
            float first = Weight(Gp8Kernel.Emit), second = Weight(Gp8Kernel.Emit + 1), activation = turn.After[slot];
            return new BrainNeuron(slot, Array.AsReadOnly(sensors), Array.AsReadOnly(memory), bias, turn.Learned[slot], Weight(Gp8Kernel.Rate),
                made ? sum : null, made ? activation : null, first, second,
                made ? (float)(activation * first) : null, made ? (float)(activation * second) : null,
                turn.Genes[slot].Eligible, turn.Slot == slot) { Inference = Array.AsReadOnly(inference) };
        }

        /// <summary>What the eight activations give together for each light; above zero it is on. Null when the brain calculated nothing.</summary>
        public static (float A, float B)? LightSums(ViewBrainTurn turn)
        {
            if (turn == null || turn.Kind != ViewTurnKind.Decision) return null;
            float first = 0f, second = 0f;
            for (int slot = 0; slot < Gp8Kernel.Slots; slot++)
            {
                int row = slot * Gp8Kernel.Row + Gp8Kernel.Emit;
                first = (float)(first + (float)(turn.After[slot] * turn.Weights[row]));
                second = (float)(second + (float)(turn.After[slot] * turn.Weights[row + 1]));
            }
            return (first, second);
        }

        /// <summary>
        /// The slots from the highest new activation down, equal ones by number: the first possible one is the chosen one.
        /// Empty when the brain calculated nothing.
        /// </summary>
        public static IReadOnlyList<int> Ranking(ViewBrainTurn turn) => turn == null || turn.Kind != ViewTurnKind.Decision ? Array.Empty<int>()
            : Array.AsReadOnly(Enumerable.Range(0, Gp8Kernel.Slots).OrderByDescending(slot => turn.After[slot]).ThenBy(slot => slot).ToArray());
    }
}

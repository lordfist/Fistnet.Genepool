using System;
using System.Collections.Generic;
using System.Linq;

namespace Fistnet.Genepool.Control.Presentation
{
    /// <summary>One inference neuron of a recorded turn. Values, weights and activations are the recorded ones; products and sum are worked out again.</summary>
    /// <param name="Index">From 0. For people it is N1 to N8.</param>
    /// <param name="Inputs">Twenty-one terms in the order of their columns, the bias last with the value 1.</param>
    /// <param name="Sum">The bias first and then the other inputs in order, as the brain adds them.</param>
    /// <param name="After">The recorded new value: Sum / (1 + |Sum|).</param>
    /// <param name="Channels">New value times the weight for each of the four channels.</param>
    /// <param name="Actions">New value times the weight for each of the eight action neurons. They count only in a turn that chose an action.</param>
    public sealed record InferenceNeuron(int Index, IReadOnlyList<BrainTerm> Inputs, float Sum, float Before, float After,
        IReadOnlyList<BrainTerm> Channels, IReadOnlyList<BrainTerm> Actions);

    /// <summary>One channel of a recorded turn: the eight parts, their sum, and the recorded number that the organism wanted to send.</summary>
    public sealed record ChannelSum(int Channel, IReadOnlyList<BrainTerm> Parts, float Sum, float Sent);

    /// <summary>The chosen action against the one that the same decision gives without the received signals.</summary>
    public enum SignalEffect
    {
        /// <summary>No action was chosen, so there is nothing to compare.</summary>
        NotApplicable,
        Same,
        Changed
    }

    /// <summary>Turns the recorded inference part of a turn into the numbers a viewer shows. It never asks the simulation or the kernel again.</summary>
    public static class Gp16Explanation
    {
        // The columns of one inference row. The inputs are everything before the channels.
        public const int Rows = 8, Own = 4, Received = Own, Before = Received + 8, Bias = Before + Rows, Channels = Bias + 1, ChannelCount = 4,
            Actions = Channels + ChannelCount, Row = Actions + 8, Inputs = Channels;

        public static readonly IReadOnlyList<string> NeuronNames = Names(Rows, index => "N" + (index + 1));
        public static readonly IReadOnlyList<string> ChannelNames = Names(ChannelCount, index => "C" + (index + 1));

        /// <summary>The twenty-one inputs in the order of their columns.</summary>
        public static readonly IReadOnlyList<string> InputNames = Names(Inputs, column =>
            column < Received ? BrainExplanation.SensorNames[column]
            : column < Before ? ChannelNames[(column - Received) % ChannelCount] + (column < Received + ChannelCount ? " nearby" : " distant")
            : column < Bias ? NeuronNames[column - Before] + " before" : "Bias");

        /// <summary>How each input is made.</summary>
        public static readonly IReadOnlyList<string> InputScales = Names(Inputs, column =>
            column < Received ? BrainExplanation.SensorScales[column]
            : column < Received + ChannelCount ? "sum over the eight neighbouring cells / 8"
            : column < Before ? "read from the distant place, 0 when it did not arrive"
            : column < Bias ? "its value of the season before" : "always 1, so the weight counts as it is");

        /// <summary>How many of the four channels arrive from a distant place with this offset, if somebody is there.</summary>
        public static int DistantReach(int offsetX, int offsetY) => Distance(offsetX, offsetY) <= 4 ? 2 : 1;

        /// <summary>Diagonal steps count as one.</summary>
        public static int Distance(int offsetX, int offsetY) => Math.Max(Math.Abs(offsetX), Math.Abs(offsetY));

        /// <summary>The same steps in the same order as the brain, each rounded to 32 bits, so that the sum is the brain's own.</summary>
        public static InferenceNeuron Neuron(ViewBrainTurn turn, int index)
        {
            if (turn?.Gp16 is not { } part) throw new ArgumentException("This turn has no inference part.", nameof(turn));
            if (index < 0 || index >= Rows) throw new ArgumentOutOfRangeException(nameof(index));
            var inputs = new BrainTerm[Inputs];
            float bias = part.Weights[index * Row + Bias], sum = bias;
            for (int column = 0; column < Bias; column++)
            {
                float value = column < Received ? turn.Sensors[column] : column < Before ? part.Received[column - Received] : part.Before[column - Before];
                float weight = part.Weights[index * Row + column], product = (float)(weight * value);
                inputs[column] = new BrainTerm(InputNames[column], value, weight, product);
                sum = (float)(sum + product);
            }
            inputs[Bias] = new BrainTerm(InputNames[Bias], 1f, bias, bias);
            var channels = new BrainTerm[ChannelCount];
            for (int c = 0; c < channels.Length; c++) channels[c] = Part(part, index, Channels + c, ChannelNames[c]);
            var actions = new BrainTerm[Row - Actions];
            for (int slot = 0; slot < actions.Length; slot++) actions[slot] = Part(part, index, Actions + slot, "A" + (slot + 1));
            return new InferenceNeuron(index, Array.AsReadOnly(inputs), sum, part.Before[index], part.After[index], Array.AsReadOnly(channels), Array.AsReadOnly(actions));
        }

        /// <summary>What the eight new inference values give together for one channel.</summary>
        public static ChannelSum Channel(ViewBrainTurn turn, int channel)
        {
            if (turn?.Gp16 is not { } part) throw new ArgumentException("This turn has no inference part.", nameof(turn));
            if (channel < 0 || channel >= ChannelCount) throw new ArgumentOutOfRangeException(nameof(channel));
            var parts = new BrainTerm[Rows];
            float sum = 0f;
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = Part(part, i, Channels + channel, NeuronNames[i]);
                sum = (float)(sum + parts[i].Product);
            }
            return new ChannelSum(channel, Array.AsReadOnly(parts), sum, part.Sent[channel]);
        }

        /// <summary>What one new inference value adds to the sum of this column: a channel or an action.</summary>
        internal static BrainTerm Part(ViewGp16Turn part, int index, int column, string name)
        {
            float value = part.After[index], weight = part.Weights[index * Row + column];
            return new BrainTerm(name, value, weight, (float)(value * weight));
        }

        public static SignalEffect Compare(ViewBrainTurn turn) => turn?.Gp16 == null || turn.Slot < 0 || turn.Gp16.MutedSlot < 0 ? SignalEffect.NotApplicable
            : turn.Slot == turn.Gp16.MutedSlot ? SignalEffect.Same : SignalEffect.Changed;

        /// <param name="action">How the viewer writes the action of a slot, counted from 0.</param>
        public static string ComparisonText(ViewBrainTurn turn, Func<int, string> action) => Compare(turn) switch
        {
            SignalEffect.Changed => $"Chose {action(turn.Slot)}. Without the received signals: {action(turn.Gp16.MutedSlot)}",
            SignalEffect.Same => $"Chose {action(turn.Slot)}. Without the received signals: the same action",
            _ => "No action to compare"
        };

        private static IReadOnlyList<string> Names(int count, Func<int, string> name) => Array.AsReadOnly(Enumerable.Range(0, count).Select(name).ToArray());
    }
}

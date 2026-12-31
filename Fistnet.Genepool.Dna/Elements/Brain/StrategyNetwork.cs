using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    public class StrategyNetwork
    {
        private readonly Organism me;
        private readonly Dictionary<string, Dictionary<byte, float>> mesh = new(StringComparer.Ordinal);
        private readonly Dictionary<byte, GeneIdentity> identities = new();
        private readonly Dictionary<byte, long> versions = new();
        private readonly Dictionary<string, long> recency = new(StringComparer.Ordinal);
        private long clock;
        private ActionDecision pending;
        private long pendingVersion;
        private SimulationPolicy policy;
        private readonly Gp8Brain gp8;
        private readonly Gp16Brain gp16;

        /// <summary>The GP8 brain that chooses instead of the scores below; null under the other learning rules.</summary>
        public Gp8Brain Gp8 => gp8;
        /// <summary>The inference genes that join the GP8 brain under GP16; null under the other learning rules.</summary>
        public Gp16Brain Gp16 => gp16;

        // Read diagnostics at quiescent boundaries. No caller receives mutable history.
        public int LearningContextCount => mesh.Count;
        public int LearningEntryCount => mesh.Sum(item => item.Value.Count);
        public int ExternalLearningContextCount => mesh.Keys.Count(IsExternal);

        public StrategyNetwork(Organism organism) : this(organism, null) { }

        internal StrategyNetwork(Organism organism, Organism[] sources)
        {
            me = organism ?? throw new ArgumentNullException(nameof(organism));
            SynchronizeGenes();
            if (Common.Policy.Learning is not (LearningPolicy.Gp8 or LearningPolicy.Gp16)) return;
            // A parent's rows must belong to its present genes before they are copied.
            if (sources != null) foreach (Organism parent in sources.Distinct()) parent?.Brain.SynchronizeGenes();
            gp8 = new Gp8Brain(me.DnaSequence, sources);
            if (Common.Policy.Learning == LearningPolicy.Gp16) gp16 = new Gp16Brain(sources);
        }

        private static bool IsExternal(string key) => key.StartsWith("E:", StringComparison.Ordinal);
        private long Version(byte slot) => versions.TryGetValue(slot, out long value) ? value : 0;

        // Synchronizing a replaced gene can draw a new neural row. Such an organism
        // must stay in the ordered pass. A direction change alone draws nothing.
        internal bool HasCurrentRows()
        {
            if (gp8 == null) return true;
            if (me.DnaSequence.Count != Gp8Kernel.Slots) return false;
            for (int i = 0; i < Gp8Kernel.Slots; i++)
                if (!gp8.Holds(i, me.DnaSequence[i])) return false;
            return true;
        }

        // Reconcile direct gene replacement as well as explicit mutation notifications.
        public void SynchronizeGenes()
        {
            for (byte slot = 0; slot < me.DnaSequence.Count; slot++)
            {
                if (identities.TryGetValue(slot, out var identity))
                {
                    if (!identity.Matches(me.DnaSequence[slot]) || gp8 != null && !gp8.Holds(slot, me.DnaSequence[slot])) InvalidateGene(slot);
                }
                else identities[slot] = new GeneIdentity(me.DnaSequence[slot]);
            }
            // The ordinary fixed eight-slot genome needs no temporary key array.
            if (identities.Count > me.DnaSequence.Count)
            {
                var removed = new List<byte>();
                foreach (byte slot in identities.Keys)
                    if (slot >= me.DnaSequence.Count) removed.Add(slot);
                foreach (byte slot in removed) InvalidateGene(slot);
            }
        }

        public void InvalidateGene(byte slot)
        {
            foreach (var context in mesh.ToArray())
            {
                context.Value.Remove(slot);
                if (context.Value.Count == 0) { mesh.Remove(context.Key); recency.Remove(context.Key); }
            }
            versions[slot] = checked(Version(slot) + 1);
            if (slot < me.DnaSequence.Count)
            {
                identities[slot] = new GeneIdentity(me.DnaSequence[slot]);
                gp8?.GeneChanged(slot, me.DnaSequence[slot]);
            }
            else identities.Remove(slot);
            SimulationDiagnostics.Current?.Count("learning.invalidated_slots");
        }

        private bool IsCurrent(ActionCandidate candidate) => candidate != null
            && candidate.Slot < me.DnaSequence.Count
            && ReferenceEquals(candidate.Gene.Me, me)
            && ReferenceEquals(me.DnaSequence[candidate.Slot], candidate.Gene)
            && candidate.GeneUnchanged;

        private void UsePolicy(SimulationPolicy settings)
        {
            settings ??= Common.Policy;
            if (!ReferenceEquals(policy, settings))
            {
                settings.Validate();
                if ((settings.Learning is LearningPolicy.Gp8 or LearningPolicy.Gp16) != (gp8 != null)
                    || (settings.Learning == LearningPolicy.Gp16) != (gp16 != null))
                    throw new InvalidOperationException("GP8 or GP16 must be chosen before the organisms are created, and stays for their life.");
                policy = settings;
            }
            EnforceLimit();
        }

        // The crowd is only seen by GP8 brains, the received signals only by GP16 inference genes.
        public ActionDecision Choose(IReadOnlyList<ActionCandidate> candidates, SimulationPolicy settings, Gp8Crowd crowd = default,
            ReadOnlySpan<float> received = default, Span<byte> influence = default)
        {
            if (pending != null) throw new InvalidOperationException("Complete the selected action before choosing again.");
            if (candidates == null) throw new ArgumentNullException(nameof(candidates));
            var diagnostics = SimulationDiagnostics.Current;
            long started = diagnostics == null ? 0 : Stopwatch.GetTimestamp();
            try
            {
                SynchronizeGenes();
                UsePolicy(settings);
                // Slots are bytes, so bounded stack indices cover even narrow direct
                // callers. Preserve the old slot sort and each random-choice list's
                // order without allocating several lists for every organism/season.
                Span<bool> slots = stackalloc bool[256];
                slots.Clear();
                int capacity = Math.Min(candidates.Count, 256);
                Span<int> eligible = stackalloc int[capacity];
                Span<int> unseen = stackalloc int[capacity];
                Span<int> tied = stackalloc int[capacity];
                int eligibleCount = 0, unseenCount = 0, knownCount = 0, tiedCount = 0;
                float best = float.NegativeInfinity;
                for (int index = 0; index < candidates.Count; index++)
                {
                    ActionCandidate candidate = candidates[index];
                    if (!IsCurrent(candidate) || slots[candidate.Slot])
                        throw new ArgumentException("Candidates must contain distinct current genes owned by this actor.", nameof(candidates));
                    slots[candidate.Slot] = true;
                    if (!candidate.Eligible) continue;
                    int position = eligibleCount;
                    while (position > 0 && candidates[eligible[position - 1]].Slot > candidate.Slot)
                    { eligible[position] = eligible[position - 1]; position--; }
                    eligible[position] = index;
                    eligibleCount++;
                }
                if (gp8 != null) return ChooseGp8(candidates, crowd, received, influence);
                if (eligibleCount == 0) return null;
                for (int index = 0; index < eligibleCount; index++)
                {
                    var candidate = candidates[eligible[index]];
                    if (mesh.TryGetValue(candidate.Context, out var scores) && scores.TryGetValue(candidate.Slot, out float score))
                    {
                        if (!float.IsFinite(score)) throw new InvalidOperationException("Stored learning score must be finite.");
                        knownCount++;
                        if (score > best) { best = score; tiedCount = 0; }
                        if (score == best) tied[tiedCount++] = eligible[index];
                    }
                    else unseen[unseenCount++] = eligible[index];
                }

                ActionCandidate selected;
                string choiceLabel;
                if (policy.Learning == LearningPolicy.BoundedExploratory && unseenCount > 0)
                {
                    selected = RandomChoice(candidates, unseen, unseenCount);
                    choiceLabel = "Unseen exploration";
                    diagnostics?.Count("choices.random.unseen");
                }
                else if (policy.Learning == LearningPolicy.BoundedExploratory
                    && policy.ExplorationPercent > 0 && Common.RandomSource.Next(100) < policy.ExplorationPercent)
                {
                    selected = RandomChoice(candidates, eligible, eligibleCount);
                    choiceLabel = "Random exploration";
                    diagnostics?.Count("choices.random.exploration");
                }
                else if (knownCount == 0 || (policy.Learning == LearningPolicy.RepairedLegacy && best < 0))
                {
                    selected = RandomChoice(candidates, eligible, eligibleCount);
                    choiceLabel = knownCount == 0 ? "Random no history" : "Random all negative";
                    diagnostics?.Count(knownCount == 0 ? "choices.random.no_history" : "choices.random.all_negative");
                }
                else
                {
                    selected = policy.Learning == LearningPolicy.BoundedExploratory
                        ? RandomChoice(candidates, tied, tiedCount) : candidates[tied[0]];
                    choiceLabel = policy.Learning == LearningPolicy.BoundedExploratory && tiedCount > 1
                        ? "Learned best (random tie)" : "Learned best";
                    diagnostics?.Count("choices.greedy");
                }
                // Probing candidates does not create contexts or refresh their LRU age.
                if (mesh.ContainsKey(selected.Context)) Touch(selected.Context);
                pending = new ActionDecision(selected) { ChoiceLabel = choiceLabel };
                pendingVersion = Version(selected.Slot);
                return pending;
            }
            finally { diagnostics?.Timing("dna.decision", Stopwatch.GetTimestamp() - started); }
        }

        // The caller has checked the candidates. Without an action that can be done, nothing is remembered or shown.
        private ActionDecision ChooseGp8(IReadOnlyList<ActionCandidate> candidates, Gp8Crowd crowd, ReadOnlySpan<float> received, Span<byte> influence)
        {
            Gp8Watch watch = Gp8Watch.Current;
            int slot = gp16 != null ? gp8.Decide(candidates, crowd, gp16, received, true, WatchedInference, influence)
                : gp8.Decide(candidates, crowd, watch != null && watch.OrganismId == me.Id ? watch.Decided : null);
            if (slot < 0) return null;
            int index = 0;
            while (candidates[index].Slot != slot) index++;
            pending = new ActionDecision(candidates[index]) { ChoiceLabel = gp16 != null ? "GP16" : "GP8" };
            pendingVersion = Version((byte)slot);
            SimulationDiagnostics.Current?.Count(gp16 != null ? "choices.gp16" : "choices.gp8");
            return pending;
        }

        private Gp16Decided WatchedInference => Gp16Watch.Current is { } watch && watch.OrganismId == me.Id ? watch.Decided : null;

        /// <summary>The aging turn: inference genes still hear, remember and send, but nothing is chosen. Other rules do nothing.</summary>
        internal void Infer(IReadOnlyList<ActionCandidate> candidates, Gp8Crowd crowd, ReadOnlySpan<float> received, Span<byte> influence)
        {
            if (gp16 != null) gp8.Decide(candidates, crowd, gp16, received, false, WatchedInference, influence);
        }

        private static ActionCandidate RandomChoice(IReadOnlyList<ActionCandidate> candidates, ReadOnlySpan<int> indices, int count) =>
            candidates[indices[count == 1 ? 0 : Common.RandomSource.Next(count)]];

        public void Complete(ActionDecision decision, ActionOutcome outcome)
        {
            if (decision == null || !ReferenceEquals(decision, pending) || decision.Completed)
                throw new InvalidOperationException("Only the current decision may be completed, exactly once.");
            if (outcome == null) throw new ArgumentNullException(nameof(outcome));
            float reward = OrganismEvaluation.EvaluateCompleted(decision, outcome);
            SynchronizeGenes();
            var candidate = decision.Candidate;
            outcome.Reward = reward;
            if (!IsCurrent(candidate) || pendingVersion != Version(candidate.Identity.Slot))
            {
                outcome.StaleCreditDiscarded = true;
                SimulationDiagnostics.Current?.Count("learning.stale_credit_discarded");
            }
            else if (gp8 != null)
            {
                if (outcome.ActorPresent && !outcome.ActorAfter.IsDead)
                    gp8.Learn(candidate.Slot, Gp8Brain.WentThrough(candidate.Identity.Type, outcome));
            }
            else
            {
                if (!mesh.TryGetValue(candidate.Context, out var scores))
                    mesh[candidate.Context] = scores = new Dictionary<byte, float>();
                scores.TryGetValue(candidate.Identity.Slot, out float previous);
                scores[candidate.Identity.Slot] = OrganismEvaluation.FiniteScore((double)previous + reward);
                Touch(candidate.Context);
                EnforceLimit();
            }
            decision.Completed = true;
            pending = null;
        }

        private void Touch(string context)
        {
            if (IsExternal(context)) recency[context] = checked(++clock);
        }

        private void EnforceLimit()
        {
            if (policy?.Learning != LearningPolicy.BoundedExploratory) return;
            if (mesh.Count <= policy.ExternalContextLimit) return; // cannot hold too many external ones
            while (ExternalLearningContextCount > policy.ExternalContextLimit)
            {
                string oldest = mesh.Keys.Where(IsExternal)
                    .OrderBy(key => recency.TryGetValue(key, out long age) ? age : 0)
                    .ThenBy(key => key, StringComparer.Ordinal).First();
                mesh.Remove(oldest);
                recency.Remove(oldest);
                SimulationDiagnostics.Current?.Count("learning.contexts_evicted");
            }
        }

        private bool MatchesParent(Organism parent, byte slot) => slot < me.DnaSequence.Count
            && slot < parent.DnaSequence.Count && new GeneIdentity(parent.DnaSequence[slot]).Matches(me.DnaSequence[slot]);

        // Newborn initialization: each matching parent contributes once with equal
        // weight; dictionaries are independent. For bounded inheritance, parent
        // clocks are incomparable, so alternate their newest compatible contexts.
        public void LearnFromParents(Organism first, Organism second)
        {
            if (pending != null) throw new InvalidOperationException("Cannot replace history with a pending decision.");
            if (gp8 != null) throw new InvalidOperationException("GP8 brains inherit rows at birth, not scores.");
            SynchronizeGenes();
            UsePolicy(Common.Policy);
            var diagnostics = SimulationDiagnostics.Current;
            long started = diagnostics == null ? 0 : Stopwatch.GetTimestamp();
            long contextsVisited = 0, entriesVisited = 0, matchingEntries = 0;
            try
            {
                // There are exactly two sources. Each has at most one score per (context, slot),
                // so a collision is the complete pair. No per-context sum or count tables needed.
                int size = Math.Max(first?.Brain.mesh.Count ?? 0, second?.Brain.mesh.Count ?? 0);
                var inherited = new Dictionary<string, Dictionary<byte, float>>(size, StringComparer.Ordinal);
                List<(string Key, long Age)> Copy(Organism parent)
                {
                    var order = new List<(string Key, long Age)>(parent?.Brain.recency.Count ?? 0);
                    if (parent == null) return order;
                    parent.Brain.SynchronizeGenes();
                    Span<bool> matches = stackalloc bool[256];
                    matches.Clear();
                    for (int slot = 0; slot < Math.Min(me.DnaSequence.Count, parent.DnaSequence.Count); slot++)
                        matches[slot] = MatchesParent(parent, (byte)slot);
                    foreach (var (key, history) in parent.Brain.mesh)
                    {
                        contextsVisited++;
                        Dictionary<byte, float> values = null;
                        foreach (var (slot, score) in history)
                        {
                            entriesVisited++;
                            if (!matches[slot]) continue;
                            if (!float.IsFinite(score)) throw new InvalidOperationException("Inherited score must be finite.");
                            matchingEntries++;
                            if (values == null && !inherited.TryGetValue(key, out values))
                                inherited.Add(key, values = new Dictionary<byte, float>(history.Count));
                            // Start the sum at +0 as before, including for a lone -0 score.
                            values[slot] = values.TryGetValue(slot, out float previous)
                                ? OrganismEvaluation.FiniteScore(((double)previous + score) / 2) : 0f + score;
                        }
                        if (values != null && IsExternal(key)) order.Add((key, parent.Brain.recency.GetValueOrDefault(key)));
                    }
                    order.Sort(static (a, b) => a.Age != b.Age ? b.Age.CompareTo(a.Age) : string.CompareOrdinal(a.Key, b.Key));
                    return order;
                }

                var left = Copy(first);
                var right = Copy(second);
                int capacity = policy.Learning == LearningPolicy.BoundedExploratory ? policy.ExternalContextLimit : int.MaxValue;
                var newest = new List<string>(Math.Min(inherited.Count, capacity));
                // Both copies are complete, even if a direct caller supplied itself as a parent.
                // Use the child's own recency keys to suppress duplicates while interleaving.
                mesh.Clear(); recency.Clear(); clock = 0;
                recency.EnsureCapacity(newest.Capacity);
                void Include(string key)
                {
                    if (newest.Count < capacity && recency.TryAdd(key, 0)) newest.Add(key);
                }
                for (int i = 0; i < Math.Max(left.Count, right.Count) && newest.Count < capacity; i++)
                {
                    if (i < left.Count) Include(left[i].Key);
                    if (i < right.Count) Include(right[i].Key);
                }
                mesh.EnsureCapacity(Math.Min(inherited.Count, newest.Count + 3));
                foreach (var (key, values) in inherited)
                    if (capacity == int.MaxValue || !IsExternal(key) || recency.ContainsKey(key)) mesh.Add(key, values);
                recency.Clear(); // Preserve oldest-first insertion order as well as the clock values.
                for (int index = newest.Count - 1; index >= 0; index--) Touch(newest[index]);
            }
            finally
            {
                diagnostics?.Timing("dna.parent_history_copy", Stopwatch.GetTimestamp() - started);
                diagnostics?.Count("learning.copy.contexts_visited", contextsVisited);
                diagnostics?.Count("learning.copy.entries_visited", entriesVisited);
                diagnostics?.Count("learning.copy.matching_entries", matchingEntries);
            }
        }

        // Compatibility for narrow direct callers. Real births use LearnFromParents,
        // so two-parent bounded union selection never depends on incremental pruning.
        public void LearnFromParent(Organism parent)
        {
            if (parent == null) return;
            if (pending != null) throw new InvalidOperationException("Cannot import history with a pending decision.");
            if (gp8 != null) throw new InvalidOperationException("GP8 brains inherit rows at birth, not scores.");
            SynchronizeGenes(); parent.Brain.SynchronizeGenes(); UsePolicy(Common.Policy);
            foreach (var context in parent.Brain.mesh)
                foreach (var entry in context.Value)
                {
                    if (!MatchesParent(parent, entry.Key)) continue;
                    if (!mesh.TryGetValue(context.Key, out var values))
                        mesh[context.Key] = values = new Dictionary<byte, float>();
                    values[entry.Key] = OrganismEvaluation.FiniteScore(values.TryGetValue(entry.Key, out float old)
                        ? ((double)old + entry.Value) / 2 : entry.Value);
                    Touch(context.Key);
                }
            EnforceLimit();
        }

        // Compatibility fixtures cannot resolve a board target. The production
        // board supplies one separately resolved context per candidate through Choose.
        public IDnaElement ChooseOutput(Organism target, out byte chosenItem)
        {
            var decision = Choose(me.DnaSequence.Select(gene => new ActionCandidate(gene, target)).ToList(), Common.Policy);
            chosenItem = decision.Candidate.Identity.Slot;
            return decision.Candidate.Gene;
        }

        public void EvaluateResult(byte chosenDnaElement, Organism target)
        {
            if (pending == null || pending.Candidate.Identity.Slot != chosenDnaElement
                || !ReferenceEquals(pending.Candidate.Target, target))
                throw new InvalidOperationException("Direct evaluation must match its selected gene and target.");
            Complete(pending, new ActionOutcome
            {
                Status = "legacy_direct_fixture", Attempted = true, ActorPresent = !me.IsDead,
                TargetPresent = target != null && !target.IsDead, ActorAfter = me.CreateSnapshot(), TargetAfter = target?.CreateSnapshot()
            });
        }
    }
}

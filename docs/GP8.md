# GP8 brains (experimental)

See the [illustrated brain chapter](index.html#brain-gp8) for worked examples.

GP8 is a neural learning rule alongside Repaired legacy, Bounded exploration and the [GP16 extension](GP16.md). It is off by default.
In a new simulation choose **GP8 brains (experimental)** under Learning, or set `SimulationPolicy.Learning`
to `LearningPolicy.Gp8`. The rule is chosen before the organisms are created and stays for the whole
simulation; the engine refuses to change a living organism from one rule to another.

With the two non-neural rules nothing changes: no brain is made, no additional random number is drawn, and the
recorded states and draws are the ones of before.

The rule follows the contract GP8-v1 of Other (2026-12-26). The numbers below are choices of that contract.
They are not measured to be good for survival, and nothing here claims that organisms communicate.

## One brain

An organism has eight genes, and its brain has eight neurons: one for each gene, not one for each kind of action.
A neuron adds up what its gene sees, what all eight neurons did in the last decision, a fixed bias and a
learned bias. The sum `z` becomes the activation `z / (1 + |z|)`. Among the genes whose action is possible, the
one with the highest activation acts; the lowest slot wins a tie. There is no random choice.

All eight activations together also switch two lights, A and B, on or off. Neighbours see them in the next season.

Everything is calculated in `Gp8Kernel.Decide` with 32-bit numbers, rounded after every operation, in a fixed
order. So the same state gives the same decision on every run.

Each neuron owns one row of 28 numbers:

| Columns | Meaning |
|---|---|
| 0–15 | weights of the 16 sensors |
| 16–23 | weights of the eight activations of the last decision |
| 24, 25 | part in light A and light B |
| 26 | bias |
| 27 | learning rate |

## What a gene sees

All values are taken before anyone acts. Numbers are limited to 0–1; yes is 1 and no is 0.

| Sensor | Meaning |
|---|---|
| 0–3 | own health / 50, reserves / 10, food in reach / 10, age / 255 |
| 4 | the action is possible |
| 5 | the target cell is on the board |
| 6 | someone is there (also the organism itself) |
| 7 | the target is the organism itself |
| 8 | the target is another organism with the same sum of gene codes (default), or the same species when `CheckSpecies` is on |
| 9–11 | health / 50, reserves / 10 and food in reach / 10 of the target |
| 12, 13 | light A and light B of the target, if it is another organism |
| 14, 15 | how many of the eight adjacent cells show light A and light B, divided by 8 |

## Recognition and communication (GP8 and GP16)

A species is exactly the ordered list of eight action types shown by **Patterns**. The [species ID](index.html#viewer-dna) spells out that list, not a lineage, the sum of gene codes or a match of directions. The colour is only a visual aid. Compare the patterns at decision time.

- `SimulationPolicy.CheckSpecies`: switch the ninth sensory gene (offset 8) from gene sum to **Check species**. It uses the inherited direction and sensor weight of each slot. Another matching organism gives 1; a different pattern, self, empty or off-board gives 0. This needs neither a turn nor an extra action slot. It does not change the Heal condition or other non-neural rules.
- `SimulationPolicy.SameSpeciesOnly`: ignore the lights of other species, both on direct targets and in the two surrounding fractions. Still divide by eight. The GP16 channels follow the same filter. Other sensor values, including occupancy, remain available.

The options are independent and both default to false. [Worked example](index.html#signals-species).

## During a season

1. Every organism decides from the same frozen board. Its new activations replace the old ones; its new lights wait.
2. The actions, deaths and movements happen as with the other rules.
3. The chosen gene learns. If its action went through, its learned bias moves towards +0.25, otherwise towards −0.25:
   `p += rate * (goal - p)`. "Went through" means: a move moved, a birth was placed, gathering got food, an attack did damage,
   an infection changed a gene, and any other action was carried out. It does not mean that the action was wise.
4. All survivors show their new lights at the same moment, in the cell where they stand now.

An organism without a possible action, or in its aging turn, keeps its activations and learned biases and shows no light.
An organism that is gone learns nothing and shows no light. The score of the other rules (`Reward`) is still calculated
for comparison, but GP8 does not use it.

## Inheritance and changed genes

- A new gene (a founder's, a birth defect's, or one made by Evolve or Infect) gets a new row: 27 numbers from −16/64 to 16/64
  and the rate 1/16.
- A child copies each row from the parent that gave the gene in this slot. With a chance of 1 in 8 one number of the copy changes
  by one step: 1/16 for columns 0–26, limited to −1…1, or 1/64 for the rate, limited to 0…1/8.
- Activations, learned biases and lights are never inherited. A newborn starts at zero.
- When a gene is replaced during life, its activation and learned bias are cleared and it gets a new row, even if the new gene has the same values.
  When only its direction changes, it keeps the row, but activation and learned bias are cleared. In both cases a decision that is
  still open earns nothing. The rows of the other genes stay as they are, with their weights for this one.

## Random numbers

GP8 has its own source, `Common.NeuralRandom`; GP16 uses it too, and it is null with the non-neural rules. The main source of the simulation is not touched,
so the same seed gives the same founders with every rule.

- Algorithm `splitmix64-gp8-v1`: SplitMix64 with the start state `0x4750382D76310000 XOR (uint)seed`, where `seed` is the seed of the board.
- A number below a bound is the upper half of the output times the bound, shifted right by 32 bits. The few outputs that would make some
  numbers more likely are drawn again.
- A new row takes 27 draws in the order of its columns. A copied row takes one draw (below 8; 0 means that it changes), and only then
  one for the column (below 28) and one for the sign (below 2; 0 is minus). Rows are made in the order of the slots, organisms in the order in which they are
  created. All of this happens in the serial phases of a season.

## Recorded state

The reference snapshot contains all rows, activations, learned biases, lights and waiting lights, and under `neuralRandom` the algorithm,
state and number of draws. With the non-neural rules neither appears, so their recorded states keep their old form.

## Tests

`Fistnet.Genepool.Tests --group gp8`. See the README of the test project.

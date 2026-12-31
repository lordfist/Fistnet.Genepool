# Genepool field notes · v1

[Start here](README.md) · [File and field reference](SCHEMA.md)

## World and clocks

- **Run** — one world from its start to a restart or exit. A viewer can host successive runs. A **capture** is one observation of it. A **pin** is a capture kept separately from ordinary history. Neither restores the world.
- **Cell** — one square, at most one living organism. The board is 100 × 100, with hard edges. Coordinates are zero-based: `(0,0)` at top left, `x` right, `y` down. The eight neighbors include diagonals. A position alone is not an identity: occupants move, die and are replaced.
- **Season** — one simulation step. Season 0 is the starting board. Each turn uses the board as seen before actions. Choices can interfere when resolved; the published board shows where survivors ended up, not necessarily where they decided.
- **Cycle** — eight seasons. Ground food grows at the start of seasons 8, 16, 24, … up to 10 units per cell. Board age counts these cycles.
- **Round** — eight opportunities to act, then one aging turn with upkeep. This nine-season clock starts separately for each organism. A turn still counts if no gene was eligible. Biological age grows in aging turns and can be reduced by actions. It is not elapsed time. `lifetimeSeasons` counts the organism's own turns.
- **Local food** — food on the ground, 0–10 units per cell. **Reserves** or **stored food** — food carried inside an organism, 0–10 units each. A world total sums across cells or living bodies respectively. Ground food must be gathered; standing on it is not enough. Each missing unit of upkeep costs `starvationDamage` health points.
- **Health** — life points. Losing all health kills; under `LegacyOverweight`, reaching 50 also kills. `Capped` instead caps at `maximumHealth`. An organism starting a season at age 255 dies before looking. Check actual run settings, not the viewer's new-world defaults.

## Identity and DNA

A **species** or **pattern** is the ordered list of eight action types. For example `0,1,1,2,4,0,6,7` has two Move slots, not one. A gene's **slot** is its position (0–7 in the data, often shown as 1–8 on screen). Its **type** is what it does; its **target** is a direction, including `Self`. A type can repeat, and two genes of one type can point different ways. A species does not encode directions, weights, memory, ancestry or intent. Gene replacement can change an individual's species. Neither similar colors nor equal sums of gene codes prove a species match.

| Type digit | Action | Interpretation |
| --- | --- | --- |
| 0 | Eat reserves | Turn one of the actor's reserves into one health point. |
| 1 | Move | Try to occupy the target cell. Choosing Move need not cause movement. |
| 2 | Gather local food | Move food from **under the target** into **the target's** reserves. |
| 3 | Attack | Damage a target; reserve transfer depends on the attack policy. |
| 4 | Reproduce | Try to place a child next to the actor. Birth placement, not the mate's location, gives the child's cell. |
| 5 | Mutate | Change one's own genes. The run can also grant health or reduce age. |
| 6 | Heal | Spend reserves to help a target with matching gene-code sum. |
| 7 | Infect | Try to change the target's genes. |

**Wait** is not a ninth gene. It means no DNA choice. **Eligible** means possible when seen. **Chosen** means it won. **Committed** records execution, not necessarily the intended effect. Check the actual outcome (movement, placement, food, damage, etc.). A season's net health change may include other actors' effects. A positive learning signal is not proof of greater fitness.

## How to read a brain

`RepairedLegacy` and `BoundedExploratory` are non-neural policies: no neural weights to inspect. `Gp8` has one neuron per action slot. `Gp16` adds eight inference neurons. The numbers below are dimensionless, not probabilities. Row and column indices start at zero. For flat arrays, index = `row × columns + column`.

**GP8 sensors** — 16 values per slot, all clipped to 0–1. Yes = 1. Targets and eligibility can differ by row.

| Column | Before the action |
| --- | --- |
| 0–3 | Own health / 50, reserves / 10, food in reach / 10, biological age / 255 |
| 4–7 | Eligible, target in bounds, target occupied, target self |
| 8 | Another organism matches the gene-code sum, or matches species if `checkSpecies` is true |
| 9–11 | Target health / 50, reserves / 10, food in reach / 10 |
| 12–13 | Other target's lights A and B |
| 14–15 | Neighbor counts showing A and B respectively, each divided by 8 |

**GP8 weights** — eight rows of 28. Columns 0–15 multiply sensors, 16–23 multiply the eight remembered activations, 24–25 contribute to outgoing lights A and B, 26 is fixed bias and 27 is learning rate. Sum the sensor and memory contributions, fixed bias, learned bias and any GP16 push to get `z`. Activation is `z / (1 + |z|)`. Highest activation **among eligible slots** wins, lower slot breaks ties. The engine rounds in single precision; use the recorded winner near a tie.

**Learning** — the winning gene's learned bias `p` moves by `rate × (goal − p)`. Goal is +0.25 if the action went through, −0.25 otherwise. This is not the trace's `reward` score. A changed or turned gene loses stale credit; dead organisms do not learn. Even when applied, the update can be zero. Current DNA, weights and memory may differ from those in the recorded turn.

**GP16 weights** — eight rows of 33. Columns 0–3 multiply own-state sensors, 4–7 near signals, 8–11 far signals, 12–19 previous inference activations. Column 20 is bias; 21–24 contribute to outgoing channels and 25–32 push the eight action sums. These weights are inherited, not learned during life. Inference can still update on aging or no-choice turns. A no-choice turn makes no new GP8 activation decision and sends no lights.

**Signals** — four signed channels C1–C4, each in [−1, 1]. Neighbors see a survivor's published signals and lights next season, at its final cell. Near inputs are sums over eight adjacent cells divided by **8**, even at edges. A far input comes from one inherited offset, not a particular partner. Distance is `max(|dx|,|dy|)` in cells: 2–4 delivers C1 and C2, 5–12 only C1. `sameSpeciesOnly` filters other species' incoming lights and channels independently of `checkSpecies`. Empty, outside, filtered, out of range and actually zero can all contribute zero. Check the source's place, species flag and delivery mask.

**Influence** — compare the observed winner with the winner when received near and far channels alone are zeroed. Lights and memory stay as observed. A different slot shows an effect on this decision, not a message's meaning, an improved outcome or a prediction about future seasons. Two different slots can even name the same action.

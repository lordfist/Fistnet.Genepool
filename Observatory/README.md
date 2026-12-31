# Genepool Observatory · start here (v1)

This folder is a local, file-based window into Genepool, a simulated world of creatures on a grid. You can read it with a text editor, an image viewer or a local model. No server, network, database, plug-in or checkout needed to inspect it. It is not a save game. Observing cannot steer the population or change the viewer's selection.

## Read the world in a few small files

1. Open `index.json` at this folder's root. Look for `format: "genepool-observatory"`, `schemaVersion: 1` and a `storeId`. If the index is missing you may be looking at the **templates**, not an installed store. Don't create your own index.
2. List `live/`. Open `live/<viewerId>/status.json` for each candidate. Check the UTC heartbeat (older than **30 seconds** is stale), status and `lastError`. Use a fresh running or paused viewer. With several, ask which to use; never assume the last name sorted is newest. No live viewer? Browse `runs/<runId>/run.json` by `startedUtc`, then `summary.json`, or open a saved `pinned/<captureId>/manifest.json`.
3. Use the `runId` from **that viewer**. Read `runs/<runId>/summary.json` for season and population. Read `settings.json` there for the rules. See `history/` for change over time. One season means one simulation step, **not** one second. A restart is a new run, even with the same seed.
4. Open the directory named by `latestCapture` relative to the **store root**, if available. If null, there is no reported capture for this run yet. In a snapshot, read `manifest.json` first. Use its `files` list, relative to the manifest's directory. Start with `summary.json`, `viewer.json` and, when listed, `screenshot.png` (the game view only). Try `species.json` for population structure or `selected/organism.json` then `selected/brain.json` for a creature. A selected brain requires GP8 or GP16. A screenshot records the viewer at capture time; the viewer may have closed since. Read board chunks only as needed. Keep the manifest's IDs and seasons with your answer.
5. Compare like with like. The displayed board, selected creature details and displayed decision can refer to **different seasons**. A missing file, null or gap means unavailable, not zero. Live files change separately. If a viewer restarts, a path disappears or IDs disagree, refresh from step 2 instead of mixing runs.

## Ask for a fresh observation

With permission, create **one empty file** called `capture.request` inside the chosen live viewer's folder, beside `status.json`. No text, options, IDs or arguments inside it. If already present, let it stand. Alternatively use the launcher command below. Note the previous capture first. Check `status.json` again after a few seconds. Look for a changed `latestCapture` and verify the new manifest's viewer ID, run ID and `reason` (normally `request`; an owner `pin` can take priority). The file disappearing only means it was taken, not that a capture succeeded. Check status and errors; stop waiting if stale or closed. Concurrent requests can share one observation. Don't poll in a tight loop or submit a stream of requests. This is the only file a reader should create. Never write into a run, pin, lock or staging area.

For example, to answer **“Which species is most common now?”**, request a capture, find the largest count in its `species.json` and compare it with the population in the **same snapshot**, not the newer live summary. Report the season and counts. A population of zero has no dominant species. To ask **“Why did this creature act?”** have the viewer operator pause, select it, advance one season and let the inspector catch up first. Check the selected ID, availability of its decision and the decision's season before explaining the choice.

## Owner setup and retention

From the Genepool project root, choose a **new, dedicated local folder**. Example in PowerShell (replace `VIEWER_ID` with the actual directory name):

```powershell
dotnet .\bin\Genepool.dll --observatory setup .\MyObservations
dotnet .\bin\Genepool.dll --observatory status
# Start Genepool normally, then, while a viewer is running:
dotnet .\bin\Genepool.dll --observatory capture VIEWER_ID
# Detach for subsequent launches without deleting existing observations:
dotnet .\bin\Genepool.dll --observatory off
```

Setup opts in future game launches from this installation. The local binding is not part of this store. After moving the project, repeat setup with the desired folder. Reattaching an existing store requires matching v1 guides and schemas; if they differ, keep that archive and set up a new folder instead. Don't use a linked directory, mix unrelated data into the store, or grant access to someone who shouldn't see the game view. Use **F8** in the viewer to request a protected snapshot (a pin). Check for success before relying on it. If space is exhausted, a new observation can fail rather than removing pins. To keep evidence independently, copy the **whole** capture directory elsewhere before pruning; don't retain only the screenshot.

Default `policy.json`: 256 MiB total including a 64 MiB pin allocation, up to 32 regular snapshots per run, 10 completed runs and 7 days. These are limits, not guarantees. Space pressure can remove older data sooner. Timed and event-triggered snapshots are off (`0`) by default. Change policy only between sessions; see [SCHEMA.md](SCHEMA.md). **1 MiB = 1,048,576 bytes**.

## Go deeper

- [SCHEMA.md](SCHEMA.md) — files, fields, units, timing and coverage limits.
- [GLOSSARY.md](GLOSSARY.md) — world, actions, signals and learning in plain language.
- [schemas/v1/](schemas/v1/) — offline JSON Schemas for readers and validation.

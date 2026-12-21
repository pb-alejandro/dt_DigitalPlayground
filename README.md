# Digital Playground: box creator → conveyor → crane warehouse

A small Emulate3D 2026 playground, built step by step with Claude Code through the Emulate3D MCP server. A box creator puts cardboard boxes on a conveyor, and a stacker crane stores each box in a small rack.

Everything is a standard catalog item except the crane's movement, which is one C# script (`CraneController`).

> **Status (2026-12-21): working.** In a 400 s test run at 20× speed, all 15 rack cells were filled correctly. The next 9 boxes queued on the conveyor, the box creator paused because the belt was full, and no boxes fell off.

---

## Process flow

```
BoxCreator ──▶ Infeed ──(stop blade, crane picks)──▶ Crane ──▶ StorageRack (5 bays × 3 levels)
```

1. **BoxCreator** (Cardboard Box Creator) puts a 0.4 m box on the start of the infeed every `ReleaseRate` seconds (10 s). It pauses while the belt in front of it is full.
2. **Infeed** (Transport Belt Conveyor, 4 m) carries the boxes to its end. Its stop blade is up, so boxes wait there and queue behind each other.
3. **Crane** (`CraneController` script) puts its forks under the waiting box, lifts it over the stop blade, drives along the aisle while lifting to the target level, puts the box on the shelf and goes back.
4. **StorageRack** holds 15 boxes. Fill order: bottom level first, nearest bay first. When it is full, the crane stops (`Status = Rack full`) and boxes queue on the infeed.

---

## Layout

World coordinates in metres; Y is up. Seen from above:

```
        z
        ▲
  4.2   │            ┌─────────┐  bay 5   z = 3.9
        │   aisle    │ Storage │   ...
        │   x = 0    │  Rack   │  bay 1   z = 1.5
  1.2   │            └─────────┘  (x 0.5 → 1.1, shelves at 0.83 / 1.43 / 2.03 m)
    0   │ Infeed ──▶ ▌ [Crane home / pick-up]
        │ x −4.6 → −0.6
        └──────────────────────────────────▶ x
```

| Object | Catalog item | Position / settings |
|---|---|---|
| `Infeed` | SmartConveyors / Transport Belt Conveyor | from (−4.6, 0.83, 0) to x −0.6, runs in +X, `Length = 4` |
| `BoxCreator` | Loads / Cardboard Box Creator | child of `Infeed`, at x −4.3; `ReleaseRate = 10` |
| `StopBlade1` | (part of the conveyor) | moved to the belt end, x −0.74; `InitialBladeState = Up` |
| `Crane` | Vehicles / E3D ASRS Crane | (0, 0.045, 0), yaw 90; used as a 3D model only, moved by the script |
| `StorageRack` | _e3d_Basics / BoxVisual | floor plate with `Shelf1`–`Shelf3` and `Post1`–`Post4` as children; physics off |
| `CraneLogic` | _e3d_Basics / BoxVisual | (−3, 0.25, −2); holds the `CraneController` script and its settings |

---

## The crane script: `CraneController` (on `CraneLogic`)

Copy for reference and version control: [scripts/Playground/CraneController.cs](scripts/Playground/CraneController.cs).

- The crane model has a `Lift` (moves up and down) with an `Extend` child (the forks, which reach sideways to −X for the conveyor and +X for the rack). The script moves these with `MoveTo` and waits for each move.
- **Pick-up:** it looks for a box in a small zone at the infeed end (`document.FindLoads`), switches the box's physics off, slides the forks under it, lifts it 10 cm and makes it a child of the forks.
- **Store:** it drives to the bay and lifts to the level at the same time, reaches into the rack, puts the box on the shelf (the box becomes a child of `StorageRack`) and pulls the forks back.
- **Run start:** it switches the infeed's `ReleaseEnabled` off (after 0.1 s, because the conveyor switches it on itself when the run starts).
- **Reset:** the crane, lift and forks go back home and the counter goes back to 0. Stored boxes are loads, so Emulate3D deletes them on reset.

Settings on `CraneLogic` (property grid, category **Crane**):

| Property | Default | Meaning |
|---|---|---|
| `CraneName` | `Crane` | Crane visual to drive |
| `RackName` | `StorageRack` | Rack visual; stored boxes become its children |
| `ConveyorName` | `Infeed` | Conveyor the crane picks from |
| `TravelSpeed` | 1.5 m/s | Speed along the aisle |
| `TravelAcceleration` | 0.8 m/s² | Acceleration and deceleration along the aisle |
| `LiftSpeed` | 0.6 m/s | Lift speed |
| `ForkSpeed` | 0.5 m/s | Fork speed |
| `LoadsStored` | counter | Boxes stored since reset |
| `Status` | – | What the crane is doing |

**Changing the layout:** the crane home, the pick-up zone, the rack position, the bay pitch and the shelf heights are constants at the top of the script (`CraneHome`, `PickupZoneMin/Max`, `CellX`, `FirstBayZ`, `BayPitch`, `Bays`, `ShelfTopY`). If you move the conveyor or the rack, update those to match.

---

## How to run

1. Open `Playground.demo3dx\Model.demo3dx` in Emulate3D 2026.
2. Press **Reset**, then **Run**.
3. Watch `CraneLogic` → `Status` and `LoadsStored`.

---

## Design decisions

| Decision | Why |
|---|---|
| Crane moved by a script, not by the Vehicles library | We tried the library's **E3D ASRS Crane** on a TrackSystem aisle: the controller came on but `NumVehiclesEnabled` stayed 0, and the crane never moved. Nothing was logged. This is the same failure as the AGV in the previous two versions. The crane's 3D model is kept, and a short script moves it. |
| No `SRM` item | The Vehicles `SRM` is a flat controller plate, not a crane, and it needs rack items the catalogs don't have. It threw a NullReferenceException on every run start. |
| Rack from basic boxes | No rack catalog item fits a single-aisle crane. Plain BoxVisuals with physics off are enough, because stored boxes have physics off too. |
| Conveyor's own stop blade holds the boxes | Switching `ReleaseEnabled` off alone did **not** stop boxes at the end of this unconnected conveyor. The built-in `StopBlade1` stayed at its position for the default 1.8 m length when the conveyor was made 4 m long. Moving it to the end and setting `InitialBladeState = Up` makes the boxes queue. |

---

## Ideas / next steps

- [ ] Retrieval: take boxes back out of the rack to an outfeed conveyor.
- [ ] A second rack on the −X side of the aisle, or more bays and levels.
- [ ] PLC/IO signals (box at pick-up, crane busy, rack full).
- [ ] Scripted NUnit tests for the store cycle.

---

## Working with the MCP server

- The server runs inside Emulate3D on port 9080. It is the **Web Server** switch in the status bar, and it is off after every Emulate3D restart. To turn it on, click it, or run:

  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\Start-Emulate3D-MCP.ps1
  ```

  If Emulate3D isn't running yet, the script opens `Playground.demo3dx` (this model).
- Folder-form models: open the `Model.demo3dx` **inside** the `.demo3dx` folder. Opening the folder itself gives "Access … denied".
- The MCP can't save the model. Save from Emulate3D (Ctrl+S) after changes made over MCP.
- `modify_source_within_project` recompiles all scripts and reports compile errors in its result.
- The server listens on all network interfaces (`0.0.0.0:9080`). Turn **Web Server** off when you're done.
- Working rules for Claude: [.claude/skills/emulate3d-modelling/SKILL.md](.claude/skills/emulate3d-modelling/SKILL.md).

*Parts of this project (scripts, layout and this document) were generated with AI assistance. Check them before using or sharing.*

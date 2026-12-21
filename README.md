# Digital Playground: box creator → crane warehouse → machine

A small Emulate3D 2026 playground, built step by step with Claude Code through the Emulate3D MCP server. A box creator puts cardboard boxes on a conveyor, a stacker crane stores them in a small rack and takes them out again onto a second conveyor, and a black-box machine at its end consumes them.

Everything is a standard catalog item except the crane's movement, which is one C# script (`CraneController`).

> **Status (2026-12-21): working.** In a 600 s test run at 20× speed the crane stored 27 boxes and retrieved 27, and the machine deleted all 27. The box creator made 37 boxes: 27 deleted, 1 on the crane's forks, 9 queued on the infeed. No box was lost. The crane is the bottleneck: alternating store and retrieve, it handles one box about every 22 s, while the creator releases one every 10 s, so the infeed fills and the creator pauses.

---

## Process flow

```
BoxCreator ──▶ Infeed ──(stop blade)──▶ Crane ──▶ StorageRack (5 bays × 3 levels)
                                          │
Machine (deletes) ◀── Outfeed ◀───────────┘  (oldest box first)
```

1. **BoxCreator** (Cardboard Box Creator) puts a 0.4 m box on the start of the infeed every `ReleaseRate` seconds (10 s). It pauses while the belt in front of it is full.
2. **Infeed** (Transport Belt Conveyor, 4 m) carries the boxes to its end. Its stop blade is up, so boxes wait there and queue behind each other.
3. **Crane** (`CraneController` script) does two jobs:
   - **Store:** takes the front box off the infeed and puts it in the first free rack cell (bottom level first, nearest bay first).
   - **Retrieve:** takes the oldest box out of the rack (first in, first out) and sets it on the outfeed, when the start of the outfeed is clear.
   - When both are possible it alternates. If the rack is full it only retrieves; if the rack is empty it only stores.
4. **StorageRack** holds up to 15 boxes.
5. **Outfeed** (Transport Belt Conveyor, 6 m) runs back through the wall into the machine.
6. **Machine** (black box) has a library **Load Deleter** inside at the outfeed end; it deletes every box that arrives and counts them (`MachineDeleter` → `LoadsDeleted`). No processing time yet.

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
    1   │ ◀── Outfeed  [drop point]   x −0.6 → −6.6, into the Machine at x −6.6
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
| `Outfeed` | SmartConveyors / Transport Belt Conveyor | from (−0.6, 0.83, 1) to x −6.6, runs in −X (yaw 180), `Length = 6`; its own `StopBlade1` stays down |
| `Machine` | _e3d_Basics / BoxVisual | black box 1.5 × 1.6 × 1.5 m at (−6.6, 0.8, 1), physics off; the outfeed ends inside it |
| `MachineDeleter` | Loads / Load Deleter | child of `Machine`, at (−6.45, 0.93, 1) on the outfeed end (attached to `Outfeed`); `LoadsDeleted` counts consumed boxes |
| `CraneLogic` | _e3d_Basics / BoxVisual | (−3, 0.005, −2); holds the `CraneController` script and its settings. The box itself is hidden (`Visible = false`); what you see is its child `Plate`, a rounded orange BoxTube (1.35 × 0.01 × 0.35 m, top cap on, styled like a FlowControl block) with `Icon` (white rounded square, placeholder for a real icon) on the −X end and `Label` (text "Crane Controller") beside it. Host and children are on layer `_E3D_Scripts` (script host standard, see `.claude/skills/emulate3d-modelling/SKILL.md` § 5b). Click the plate to select `CraneLogic` |

### Factory building

A simple hall with three rooms, built from plain boxes so it is easy to change. Every piece is a child of `Floor_Hall`, so moving `Floor_Hall` moves the whole building. Floors and walls have physics off; they are scenery only.

```
 z=+8 ┌──────────────────────┬────────────┬──────────────┐
      │                    door (3 m)   door (3 m)       │
      │  ┌ machine area ┐    │  ┌──────┐  │  ┌ staging ┐ door 2   YARD
      │  │ (future)     │ BoxCreator─Infeed→crane│ ...  │  (asphalt,
      │  └──────────────┘    │  └ rack ┘  │  ┌ staging ┐ door 1   trucks)
 z=-4 └──────────────────────┴────────────┴──────────────┘
    x=-12      PRODUCTION   -1.5 WAREHOUSE +3.5  TRUCK DOCK  +10 ....... +26
```
(In Emulate3D's default view this is mirrored: +X points left.)

| Room / item | Extent (x, z) | Notes |
|---|---|---|
| Hall (`Floor_Hall`) | −12 → 10, −4 → 8 (22 × 12 m) | light grey concrete, top at y 0.002 |
| Production | x −12 → −1.5 | BoxCreator, Infeed, Outfeed, Crane Controller plate; `Machine` inside `Line_MachineArea` (x −11 → −5.5, z −2.5 → 2.5) |
| Warehouse | x −1.5 → 3.5 | Crane and StorageRack inside `Line_CraneArea`; strip x 1.4 → 3.5 kept free for a future outfeed to the dock |
| Truck dock | x 3.5 → 10 | 2 truck doors in `Wall_Dock_*` (3.5 m wide × 3.5 m high, centred z −0.5 and 4.5); `Line_Staging1/2` in front of them |
| Yard (`Floor_Yard`) | x 10 → 26, z −6 → 10 | dark asphalt for the trucks |
| Walls (`Wall_*`) | — | white, 0.2 m thick, **1.2 m high for now** (low cut-away so you can see in; designed for 4 m). Gaps: 2 m conveyor opening for infeed and outfeed (z −0.5 → 1.5) and 3 m forklift door (z 4.5 → 7.5) in the Production↔Warehouse wall, a matching 3 m door in the Warehouse↔Dock wall, 3.5 m truck doors in the dock wall. The pieces above the openings (`*Lintel*`) are hidden (`Visible = false`); to go back to 4 m walls, set `Height` 4 / y 2 on the wall pieces and make the lintels visible again |
| Zone lines (`Line_*`) | — | yellow, 0.08 m wide BoxTube outlines (no corners, no cap) |

Layers: `Floor_*` and `Line_*` on `_E3D_Floors`; `Wall_*` on `_E3D_Walls` (hide this layer when walls block the view).

---

## The crane script: `CraneController` (on `CraneLogic`)

Copy for reference and version control: [scripts/Playground/CraneController.cs](scripts/Playground/CraneController.cs).

- The crane model has a `Lift` (moves up and down) with an `Extend` child (the forks, which reach sideways to −X for the conveyor and +X for the rack). The script moves these with `MoveTo` and waits for each move.
- **Choosing the job:** it loops; each time it checks whether a box is waiting at the infeed (and a cell is free) and whether a box is in stock (and the outfeed start is clear). Both possible → it alternates; one possible → it does that one; none → it returns to the pick-up point and waits.
- **Pick-up:** it takes the **front** box in a small zone at the infeed end (`document.FindLoads`, the one furthest along +X, only once it rests at the stop blade), switches its physics off, slides the forks under it, lifts it 10 cm and makes it a child of the forks.
- **Store:** it drives to the first free cell and lifts to the level at the same time, reaches into the rack (+X), puts the box on the shelf (the box becomes a child of `StorageRack`) and pulls the forks back. It remembers which box is in which cell and in which order they came in.
- **Retrieve:** it takes the oldest stored box, drives to the outfeed (z 1) while lowering to belt height, reaches out (−X), sets the box on the belt (child of the scene again, physics back on) and pulls the forks back.
- **Run start:** it switches the infeed's `ReleaseEnabled` off (after 0.1 s, because the conveyor switches it on itself when the run starts).
- **Reset:** the crane, lift and forks go back home and the counters go back to 0. Boxes are loads, so Emulate3D deletes them on reset.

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
| `LoadsRetrieved` | counter | Boxes put on the outfeed since reset |
| `InStock` | counter | Boxes in the rack now |
| `Status` | – | What the crane is doing |

**Changing the layout:** the crane home, the pick-up zone, the outfeed drop point, the rack position, the bay pitch and the shelf heights are constants at the top of the script (`CraneHome`, `PickupZoneMin/Max`, `PickupMinCentreX`, `OutfeedZ`, `DropX`, `DropZoneMin/Max`, `CellX`, `FirstBayZ`, `BayPitch`, `Bays`, `ShelfTopY`). If you move a conveyor or the rack, update those to match.

---

## How to run

1. Open `Playground.demo3dx\Model.demo3dx` in Emulate3D 2026.
2. Press **Reset**, then **Run**.
3. Watch `CraneLogic` → `Status`, `LoadsStored`, `LoadsRetrieved`, `InStock`, and `MachineDeleter` → `LoadsDeleted`.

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

- [x] Retrieval: take boxes back out of the rack to an outfeed conveyor (done: outfeed into the machine).
- [ ] Machine processing time (e.g. a **Controlled Load Deleter** that only deletes after N seconds) and a machine icon/label.
- [ ] Truck dock for 1–2 trucks (no truck in the loaded catalogs: build a simple box truck or use a supplied model).
- [ ] Balance the flow: the crane (~22 s per box for store + retrieve) is slower than the box creator (10 s).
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

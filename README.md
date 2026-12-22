# Digital Playground: truck dock → forklift → crane warehouse → forklift → machine

A small Emulate3D 2026 playground, built step by step with Claude Code through the Emulate3D MCP server. Boxes arrive at the truck dock, a forklift brings them to the warehouse, a stacker crane stores them in a small rack and takes them out again, a second forklift brings them into production, and a black-box machine processes each box for a set time and then consumes it.

Everything is a standard catalog item except three small C# scripts: `CraneController` (moves the crane), `ForkliftController` (moves the forklifts, one script host per forklift) and `MachineController` (the machine's processing time). The crane and forklifts come from the Vehicles library but are used as 3D models only, moved by our scripts (the library's own vehicle control never worked here).

![The playground in Emulate3D: truck dock with Forklift 1 (front left), crane and rack in the warehouse (middle), Forklift 2 and the black machine in production (right)](docs/images/playground-forklifts.png)

*The model on 2026-12-22. Emulate3D's default view is mirrored, so the truck dock (+X) is on the left.*

**Picking this up?** Start with [HANDOVER.md](HANDOVER.md): current state, what's done, next steps and open decisions.

> **Status (2026-12-22): working with forklifts.** In a 300 s test run at 20× speed Forklift 1 moved 9 boxes, the crane stored and retrieved 8, Forklift 2 moved 7 and the machine processed 7. Every box was accounted for: 7 deleted, 1 on Forklift 2, 1 on the crane, 5 queued on `DockQueue`. No box was lost. The forklifts are now the bottleneck: about 33 s per box, against one new box every 20 s, so `DockQueue` fills and the creator pauses.

---

## Process flow

```
Truck dock                      Warehouse                        Production
BoxCreator ▶ DockQueue ─FL1─▶ InQueue ▶ Crane ▶ StorageRack (5 bays × 3 levels)
                                          │
                                          └──▶ OutQueue ─FL2─▶ MachineQueue ▶ Machine (ProcessTime, then deletes)
                                               (oldest box first)
```

1. **BoxCreator** (Cardboard Box Creator) stands in for a truck unloading at door 2. It puts a 0.4 m box on the start of `DockQueue` every `ReleaseRate` seconds (20 s), and pauses while the belt in front of it is full.
2. **DockQueue** (Transport Belt Conveyor, 2.5 m) starts in the yard, comes in through truck door 2 and holds the boxes at its stop blade.
3. **Forklift 1** (`ForkliftController` on `ForkliftDockLogic`) works in the truck dock: it takes the front box off the end of `DockQueue` and sets it on the start of `InQueue`.
4. **InQueue** (2.5 m) runs through the dock wall opening to the crane's pick-up point; boxes queue at its stop blade.
5. **Crane** (`CraneController` script) does two jobs:
   - **Store:** takes the front box off `InQueue` and puts it in the first free rack cell (bottom level first, nearest bay first).
   - **Retrieve:** takes the oldest box out of the rack (first in, first out) and sets it on `OutQueue`, when its start is clear.
   - When both are possible it alternates. If the rack is full it only retrieves; if the rack is empty it only stores.
6. **StorageRack** holds up to 15 boxes. It stays in the warehouse, on the production side of the crane aisle.
7. **OutQueue** (4 m) runs from the crane through the production wall; boxes queue at its stop blade.
8. **Forklift 2** (`ForkliftController` on `ForkliftProdLogic`) works in production: `OutQueue` → `MachineQueue`.
9. **MachineQueue** (3 m) runs into the machine; its stop blade holds the box inside the machine.
10. **Machine** (black box, `MachineController` script on `MachineLogic`) holds each box for `ProcessTime` seconds (20 s), then a library **Controlled Load Deleter** inside it deletes the box (`MachineDeleter` → `LoadsDeleted`, `MachineLogic` → `BoxesProcessed`).

---

## Layout

World coordinates in metres; Y is up. Seen from above:

```
        z
  4.5   │                                                             FL1 ◀─ DockQueue ◀ BoxCreator (door 2)
        │        StorageRack (x 0.9 → 1.5, shelves at 0.83 / 1.43 / 2.03 m)       x 8.5 → 11
  3     │ Machine ◀ MachineQueue ◀─ FL2   ┌─────────┐  bay 1..5  z = 1.5 .. 3.9
        │ x −9.75…−8.25  x −6 → −9        │  Rack   │            aisle x = 2
        │                                  └─────────┘
    0   │       FL2 ─▶ OutQueue ◀── [drop]  Crane home  [pick-up] ◀── InQueue ◀── FL1
        │              x −2.6 ← 1.4                                   x 2.6 ← 5.1
        └──────────────────────────────────────────────────────────────────────────────▶ x
```

The crane picks up and drops off at the same aisle position (z 0): it reaches +X for `InQueue`, −X for the rack and `OutQueue`. All conveyors run in −X (yaw 180) at belt height 0.83 m, and every queue conveyor has its own `StopBlade1` moved to the belt end (x = end + 0.14) with `InitialBladeState = Up` (a resized belt leaves its stop blade where it was, so move it after any length change).

| Object | Catalog item | Position / settings |
|---|---|---|
| `DockQueue` | SmartConveyors / Transport Belt Conveyor | from (11, 0.83, 4.5) in the yard, through truck door 2, to x 8.5; `Length = 2.5` |
| `BoxCreator` | Loads / Cardboard Box Creator | child of `DockQueue`, at x 10.7; `ReleaseRate = 20` |
| `InQueue` | SmartConveyors / Transport Belt Conveyor | from (5.1, 0.83, 0) through the dock wall opening to x 2.6 (crane pick-up); `Length = 2.5`; the crane switches its `ReleaseEnabled` off |
| `Crane` | Vehicles / E3D ASRS Crane | (2, 0.045, 0), yaw 90; used as a 3D model only, moved by the script |
| `StorageRack` | _e3d_Basics / BoxVisual | at (1.2, 0.01, 2.7): floor plate with `Shelf1`–`Shelf3` and `Post1`–`Post4` as children; physics off |
| `OutQueue` | SmartConveyors / Transport Belt Conveyor | from (1.4, 0.83, 0) (crane drop point) through the production wall to x −2.6; `Length = 4` |
| `MachineQueue` | SmartConveyors / Transport Belt Conveyor | from (−6, 0.83, 3) to x −9, into the machine; `Length = 3` |
| `Forklift1`, `Forklift2` | Vehicles / AGV E3D Forklift | used as 3D models only, moved by `ForkliftController`; `AttachToConveyor = false`, `InitialPositionOnReset = false` (the script parks them on reset). Parts the script uses: `ForkLHD` (fork carriage base), `LiftV` (moves up/down), `LoadPlaceV` (where the box sits, 1.45 m in front of the truck origin) |
| `Machine` | _e3d_Basics / BoxVisual | black box 1.5 × 1.6 × 1.5 m at (−9, 0.8, 3), physics off; `MachineQueue` ends inside it |
| `MachineDeleter` | Loads / Controlled Load Deleter | child of `Machine`, at (−8.85, 0.93, 3) on the belt end (attached to `MachineQueue`); deletes when `DeleteLoads` goes true; `LoadsDeleted` counts consumed boxes |
| `ForkliftDockLogic`, `ForkliftProdLogic` | _e3d_Basics / BoxVisual | (6.75, 0.005, −3.2) and (−5.5, 0.005, −3.2): script host plates "Forklift Dock" / "Forklift Production", each holding a `ForkliftController` and its settings |
| `MachineDeleter_Old` | Loads / Load Deleter | the previous deleter, switched off (`LoadDeleterEnabled = false`); can be deleted |
| `MachineLogic` | _e3d_Basics / BoxVisual | (−8.25, 0.005, −3.2), script host plate "Machine Controller" (same standard as `CraneLogic`); holds the `MachineController` script and its settings |
| `CraneLogic` | _e3d_Basics / BoxVisual | (−3, 0.005, −2); holds the `CraneController` script and its settings. The box itself is hidden (`Visible = false`); what you see is its child `Plate`, a rounded orange BoxTube (1.35 × 0.01 × 0.35 m, top cap on, styled like a FlowControl block) with `Icon` (white rounded square, placeholder for a real icon) on the −X end and `Label` (text "Crane Controller") beside it. Host and children are on layer `_E3D_Scripts` (script host standard, see `.claude/skills/emulate3d-modelling/SKILL.md` § 5b). Click the plate to select `CraneLogic` |

### Factory building

A simple hall with three rooms, built from plain boxes so it is easy to change. Every piece is a child of `Floor_Hall`, so moving `Floor_Hall` moves the whole building. Floors and walls have physics off; they are scenery only.

```
 z=+8 ┌──────────────────────┬────────────┬──────────────┐
      │                    door (3 m)   door (3 m)       │
      │  ┌ machine area ┐    │  ┌──────┐  │  ┌ staging 2┐ FL1 ◀ DockQueue ◀ BoxCreator  YARD
      │  │ Machine ◀ FL2 ◀ OutQueue ◀ crane ◀ InQueue ◀ FL1      door 2                  (asphalt,
      │  └──────────────┘    │  └ rack ┘  │  └ staging 1┘      door 1                   trucks)
 z=-4 └──────────────────────┴────────────┴──────────────┘
    x=-12      PRODUCTION   -1.5 WAREHOUSE +3.5  TRUCK DOCK  +10 ....... +26
```
(In Emulate3D's default view this is mirrored: +X points left.)

| Room / item | Extent (x, z) | Notes |
|---|---|---|
| Hall (`Floor_Hall`) | −12 → 10, −4 → 8 (22 × 12 m) | light grey concrete, top at y 0.002 |
| Production | x −12 → −1.5 | `OutQueue` end, Forklift 2, `MachineQueue`, the Crane / Machine / Forklift Production controller plates; `Machine` inside `Line_MachineArea` (centred (−8.25, 3)) |
| Warehouse | x −1.5 → 3.5 | Crane (aisle x 2) and StorageRack inside `Line_CraneArea` (x 0.6 → 2.9); the end of `InQueue` at z 0 |
| Truck dock | x 3.5 → 10 | 2 truck doors in `Wall_Dock_*` (3.5 m wide × 3.5 m high, centred z −0.5 and 4.5); `Line_Staging1/2` in front of them; `DockQueue` comes in through door 2, Forklift 1 works between it and `InQueue`; Forklift Dock plate |
| Yard (`Floor_Yard`) | x 10 → 26, z −6 → 10 | dark asphalt for the trucks |
| Walls (`Wall_*`) | — | white, 0.2 m thick, **1.2 m high for now** (low cut-away so you can see in; designed for 4 m). Gaps: 2 m conveyor opening (z −0.5 → 1.5) and 3 m forklift door (z 4.5 → 7.5) in both the Production↔Warehouse wall (outfeed) and the Warehouse↔Dock wall (infeed; pieces `Wall_WhDock_1/3`), 3.5 m truck doors in the dock wall. The pieces above the openings (`*Lintel*`) are hidden (`Visible = false`); to go back to 4 m walls, set `Height` 4 / y 2 on the wall pieces and make the lintels visible again |
| Zone lines (`Line_*`) | — | yellow, 0.08 m wide BoxTube outlines (no corners, no cap) |

Layers: `Floor_*` and `Line_*` on `_E3D_Floors`; `Wall_*` on `_E3D_Walls` (hide this layer when walls block the view).

---

## The crane script: `CraneController` (on `CraneLogic`)

Copy for reference and version control: [scripts/Playground/CraneController.cs](scripts/Playground/CraneController.cs).

- The crane model has a `Lift` (moves up and down) with an `Extend` child (the forks, which reach sideways to +X for the infeed and −X for the rack and the outfeed). The script moves these with `MoveTo` and waits for each move.
- **Choosing the job:** it loops; each time it checks whether a box is waiting at the infeed (and a cell is free) and whether a box is in stock (and the outfeed start is clear). Both possible → it alternates; one possible → it does that one; none → it returns to the pick-up point and waits.
- **Pick-up:** it takes the **front** box in a small zone at the infeed end (`document.FindLoads`, the one furthest along the belt, i.e. the lowest x because the infeed runs in −X, only once it rests at the stop blade), switches its physics off, slides the forks under it, lifts it 10 cm and makes it a child of the forks.
- **Store:** it drives to the first free cell and lifts to the level at the same time, reaches into the rack (−X), puts the box on the shelf (the box becomes a child of `StorageRack`) and pulls the forks back. It remembers which box is in which cell and in which order they came in.
- **Retrieve:** it takes the oldest stored box, drives back to z 0 while lowering to belt height, reaches out (−X), sets the box on the outfeed (child of the scene again, physics back on) and pulls the forks back.
- **Run start:** it switches the infeed's `ReleaseEnabled` off (after 0.1 s, because the conveyor switches it on itself when the run starts).
- **Reset:** the crane, lift and forks go back home and the counters go back to 0. Boxes are loads, so Emulate3D deletes them on reset.

Settings on `CraneLogic` (property grid, category **Crane**):

| Property | Default | Meaning |
|---|---|---|
| `CraneName` | `Crane` | Crane visual to drive |
| `RackName` | `StorageRack` | Rack visual; stored boxes become its children |
| `ConveyorName` | `InQueue` | Conveyor the crane picks from |
| `TravelSpeed` | 1.5 m/s | Speed along the aisle |
| `TravelAcceleration` | 0.8 m/s² | Acceleration and deceleration along the aisle |
| `LiftSpeed` | 0.6 m/s | Lift speed |
| `ForkSpeed` | 0.5 m/s | Fork speed |
| `LoadsStored` | counter | Boxes stored since reset |
| `LoadsRetrieved` | counter | Boxes put on the outfeed since reset |
| `InStock` | counter | Boxes in the rack now |
| `Status` | – | What the crane is doing |

**Changing the layout:** the crane home, the pick-up zone, the outfeed drop point, the rack position, the bay pitch and the shelf heights are constants at the top of the script (`CraneHome`, `PickupZoneMin/Max`, `PickupMaxCentreX`, `OutfeedZ`, `DropX`, `DropZoneMin/Max`, `CellX`, `FirstBayZ`, `BayPitch`, `Bays`, `ShelfTopY`). If you move a conveyor or the rack, update those to match. If the infeed direction changes, also flip the "front box" comparison in `BoxAtPickup`.

---

## The machine script: `MachineController` (on `MachineLogic`)

Copy for reference and version control: [scripts/Playground/MachineController.cs](scripts/Playground/MachineController.cs).

- `MachineQueue`'s stop blade holds the front box inside the machine, on top of `MachineDeleter` (a Controlled Load Deleter).
- When a box blocks the deleter (`OnBlocked` event), the machine waits `ProcessTime` seconds, then switches the deleter's `DeleteLoads` from false to true. That deletes the box, and the next box moves up to the blade.
- **Reset:** `BoxesProcessed` goes back to 0 and `DeleteLoads` to false.

Settings on `MachineLogic` (property grid, category **Machine**):

| Property | Default | Meaning |
|---|---|---|
| `ProcessTime` | 20 s | How long each box stays in the machine |
| `DeleterName` | `MachineDeleter` | Controlled Load Deleter inside the machine |
| `BoxesProcessed` | counter | Boxes processed since reset |
| `Status` | – | What the machine is doing |

---

## The forklift script: `ForkliftController` (on `ForkliftDockLogic` and `ForkliftProdLogic`)

Copy for reference and version control: [scripts/Playground/ForkliftController.cs](scripts/Playground/ForkliftController.cs). The same script runs twice, once on each host plate; only the settings differ.

- **No fixed coordinates.** At run start the script reads the pick and drop conveyors (position, belt direction, `Length`) and works out where to stop. If you move or turn a conveyor, the forklift follows on the next reset, so the factory layout can change without editing the script.
- **Cycle:** wait until a box rests at the end of the pick conveyor → drive to an approach point `Standoff` in front of it → turn to face the belt → lower the forks just under the belt → creep in at `DockingSpeed` under the box → lift it 10 cm (the box becomes a child of `LoadPlaceV`) → back out → drive to the drop conveyor → wait until its start is clear → creep in and set the box on the belt start (physics back on) → back out. Then it goes back to the pick conveyor.
- **Moving:** straight lines with `MoveTo` (acceleration and deceleration), turns on the spot in small steps. It does not avoid obstacles; the paths are clear in this layout.
- **Reset:** the forklift is parked at the pick approach point facing the pick conveyor, the forks go down and `BoxesMoved` goes to 0.

Settings on each host (property grid, category **Forklift**):

| Property | Dock / Production | Meaning |
|---|---|---|
| `ForkliftName` | `Forklift1` / `Forklift2` | Forklift visual to drive |
| `PickConveyor` | `DockQueue` / `OutQueue` | Takes the front box from the end of this conveyor |
| `DropConveyor` | `InQueue` / `MachineQueue` | Sets the box on the start of this conveyor |
| `TravelSpeed` | 1.2 m/s | Driving speed between stations |
| `DockingSpeed` | 0.5 m/s | Speed for the last metre in and out at a conveyor |
| `Acceleration` | 0.8 m/s² | Acceleration and deceleration |
| `TurnSpeed` | 60 °/s | Turning speed on the spot |
| `LiftSpeed` | 0.3 m/s | Fork up/down speed |
| `Standoff` | 1.5 m | How far in front of a conveyor the forklift lines up before docking |
| `BoxesMoved` | counter | Boxes moved since reset |
| `Status` | – | What the forklift is doing |

**Adding a forklift:** copy a host plate with its forklift (copying the host copies its script), rename both, and set `ForkliftName`, `PickConveyor` and `DropConveyor` on the new host.

---

## How to run

1. Open `Playground.demo3dx\Model.demo3dx` in Emulate3D 2026.
2. Press **Reset**, then **Run**.
3. Watch `ForkliftDockLogic` / `ForkliftProdLogic` → `Status`, `BoxesMoved`; `CraneLogic` → `Status`, `LoadsStored`, `LoadsRetrieved`, `InStock`; `MachineLogic` → `Status`, `BoxesProcessed`.

---

## Design decisions

| Decision | Why |
|---|---|
| Crane moved by a script, not by the Vehicles library | We tried the library's **E3D ASRS Crane** on a TrackSystem aisle: the controller came on but `NumVehiclesEnabled` stayed 0, and the crane never moved. Nothing was logged. This is the same failure as the AGV in the previous two versions. The crane's 3D model is kept, and a short script moves it. |
| No `SRM` item | The Vehicles `SRM` is a flat controller plate, not a crane, and it needs rack items the catalogs don't have. It threw a NullReferenceException on every run start. |
| Rack from basic boxes | No rack catalog item fits a single-aisle crane. Plain BoxVisuals with physics off are enough, because stored boxes have physics off too. |
| Forklifts moved by a script, short queue conveyors at each handover | The library's AGV control failed in earlier versions (same TrackSystem problem as the crane). The **AGV E3D Forklift** model is kept for the look and moved by `ForkliftController`. Short conveyors at the handover points act as small buffers, so the forklift, crane and machine don't have to wait for each other box by box. |
| Conveyor's own stop blade holds the boxes | Switching `ReleaseEnabled` off alone did **not** stop boxes at the end of this unconnected conveyor. The built-in `StopBlade1` stayed at its position for the default 1.8 m length when the conveyor was made 4 m long. Moving it to the end and setting `InitialBladeState = Up` makes the boxes queue. |

---

## Ideas / next steps

- [x] Retrieval: take boxes back out of the rack to an outfeed conveyor (done: outfeed into the machine).
- [x] Machine processing time (done: `ProcessTime` on `MachineLogic`, 20 s, with a Controlled Load Deleter).
- [x] Warehouse turned so the infeed comes from the truck dock (done).
- [x] Balance the flow (done: creator at 20 s per box).
- [x] Long conveyors replaced by forklifts with short queue conveyors (done: one forklift in the dock, one in production).
- [ ] Forklift throughput: about 33 s per box, slower than the creator's 20 s; raise the speed settings or add a forklift.
- [ ] Rearrange the factory layout now that the forklifts follow the conveyors.
- [ ] Truck dock for 1–2 trucks: trucks deliver boxes first, later also collect them (no truck in the loaded catalogs: build a simple box truck or use a supplied model).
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

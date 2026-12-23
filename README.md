# Digital Playground: truck with pallets → depalletizer → crane warehouse → forklift → two production lines

A small Emulate3D 2026 playground, built step by step with Claude Code through the Emulate3D MCP server. A truck brings pallets to a dock door; a forklift puts them on a short pallet conveyor, a robot takes the boxes off the pallets and a belt carries them into the storage room, where a stacker crane stores them in racks and takes them out again. A forklift then brings them through a corridor to two identical production lines, where a black-box machine processes each box for a set time. Each line ends in a palletizer robot that stacks the finished boxes on a pallet.

Everything is a standard catalog item except a few C# scripts: `CraneController`, `ForkliftController` (one script host per forklift), `MachineController`, `PalletizerController`, `DepalletizerController` and `TruckController`. The crane, forklifts and truck come from the Vehicles library but are used as 3D models only, moved by our scripts (the library's own vehicle control never worked here).

![The playground in Emulate3D: warehouse with crane and rack, truck inbound bay, and the production hall with two lines](docs/images/playground-forklifts.png)

*The model on 2026-12-22 (new layout): the warehouse with the crane and rack is top right of the picture, the truck inbound bay (asphalt) next to it, and the production hall with its two lines is below. The view is Emulate3D's default and is mirrored.*

**Picking this up?** Start with [HANDOVER.md](HANDOVER.md): current state, what's done, next steps and open decisions.

> **Status (2026-12-23): inbound pallets, depalletizer and new warehouse layout, working.** The warehouse is split into a receiving room (dock door, pallet line, depalletizer) and a storage room (long infeed and outfeed belts, crane, four racks). In a 500 s test at 10× speed the depalletizer unloaded 36 boxes (3 pallets), the crane stored 18 and retrieved 18, and the log was clean. **Next:** floor markings, door frame, fence and other decorations; the crane is the limit for sustained throughput (about 3 boxes per minute). See [HANDOVER.md](HANDOVER.md) and [next steps.md](next%20steps.md).

---

## Process flow

```
Truck (6 pallets) ▶ Dock forklift ▶ Pallet line (4 places) ▶ Depalletizer robot ▶ InQueue ▶ CraneInfeed ▶ Crane ▶ Racks
                          │                                                                                  │
                          └▶ empty pallets to a stack                         OutQueue ◀─────────────────────┘
                                                                                │
                                                       Forklift Production (via the corridor) ──┬▶ MachineQueue  ▶ Machine
                                                                                                  └▶ MachineQueue2 ▶ Machine2
```

Details of the inbound part (added 2026-12-23): [HANDOVER.md](HANDOVER.md) and [warehouse layout design.md](warehouse%20layout%20design.md).

1. **Truck** (`TruckController` on `TruckLogic`) drives in and parks with the trailer rear at the dock door; its 6 pallets (2 × 2 × 3 boxes each) slide to the rear of the trailer. The old `BoxCreator` is switched off.
2. **Dock forklift** (`ForkliftController` on `ForkliftDockLogic`, `BoxJob` off) takes the rear pallet and puts it only on the **far end** of the pallet line (the end next to the trucks). It also takes empty pallets from the spot to a stack.
3. **Pallet line** (`PalletLine`, 4 places, moved by `DepalletizerController`): every pallet moves one place forward when the place in front of it is free, so pallets queue up at the unload spot.
4. **Depalletizer robot** takes the boxes off the pallet at the spot, top layer first, and sets them on the start of `InQueue`. The empty pallet is taken away by the dock forklift.
5. **InQueue → CraneInfeed** carry the boxes straight to the crane pick-up point (no forklift in between); boxes queue at the infeed stop blade.
6. **Crane** (`CraneController` script) does two jobs:
   - **Store:** takes the front box off `CraneInfeed` and puts it in the first free rack cell (bottom level first, nearest bay first).
   - **Retrieve:** takes the oldest box out of the rack (first in, first out) and sets it on `OutQueue`, when its start is clear.
   - When both are possible it alternates. If the racks are full it only retrieves; if they are empty it only stores.
7. **Racks** (`StorageRack` to `StorageRack4`) hold up to 60 boxes (4 racks of 5 bays × 3 levels).
8. **OutQueue** (5.4 m) takes the boxes to the end where Forklift Production waits; boxes queue at its stop blade.
9. **Forklift Production** (`ForkliftController` on `ForkliftProdLogic`) takes the front box, drives through the warehouse door into the corridor and on to the two production lines, serving them in turn (`MachineQueue`, `MachineQueue2`), and skips a line whose belt start is full.
10. **MachineQueue / MachineQueue2** (4 m) run into the machines; the stop blade holds the box inside the machine.
11. **Machine / Machine2** (black boxes, `MachineController` on `MachineLogic` / `MachineLogic2`) hold each box for `ProcessTime` seconds (20 s). Then the box is turned **green** ("processed") and set onto the start of the outfeed belt (`OutfeedName`); if that spot is occupied, it waits in the machine.
12. **MachineOutfeed / MachineOutfeed2** (3 m belts leaving the far side of each machine, flowing +Z) carry the green boxes to their end, where the stop blade holds them for the palletizer.
13. **Palletizer1 / Palletizer2** (E3D 6-Axis Articulated robots, `PalletizerController` on `PalletizerLogic` / `PalletizerLogic2`) pick the front green box and stack it on `Pallet1` / `Pallet2` (1.2 × 0.8 m): 2 × 2 boxes per layer, 3 layers = 12 boxes. Boxes become children of the pallet. When the pallet is full the palletizer raises `PalletReady`; **Forklift Production** (job priority over boxes) carries the full pallet to a free slot in the warehouse pallet area, and the palletizer then puts a fresh empty pallet (`Pallet1_1`, `Pallet1_2`, …) at the same spot and carries on.

**Palletizer script:** [scripts/Playground/PalletizerController.cs](scripts/Playground/PalletizerController.cs). `MoveIKImmediate` does not work on this robot (it expects a physics object), so the script solves the arm itself: yaw `J1`, shoulder `J2`, elbow `J3`, and `J5` keeps the tool pointing down, set as joint `RotationDegrees` (link lengths 1.39 m, 1.76 m, wrist 0.28 m; signs measured on the robot). The carried box is moved with the tool point. Settings on the host: `RobotName`, `PickConveyor`, `PalletName`, `BoxesX`, `BoxesZ`, `Layers`, `ToolSpeed`, `ToolDrop`. Counters: `BoxesOnPallet`, `PalletsDone`. On reset the pallet is emptied (boxes left from the last run are deleted).

**Pallet collection (Forklift Production):** `ForkliftController` has a second job. Settings on `ForkliftProdLogic`, category **Pallets**: `PalletHosts = PalletizerLogic,PalletizerLogic2`; `PalletWaypoints = 1.5,16.4;1.5,-1.2;1.8,-4.3` (palletizers → green corridor → warehouse door; driven in reverse on the way back); `PalletSlots = 2.3,-8.5;3.7,-8.5;2.3,-7.1;3.7,-7.1` (the designated pallet area, filled in this order, 4 pallets, farthest row first); `PalletFacing = 0,-1` (forks point to −Z at pick-up and set-down); counter `PalletsMoved`. The forklift approaches each pallet from the +Z side, slides the forks into the pockets (fork top 0.06 m → 0.09 m), lifts to 0.30 m and carries it. A slot counts as free when no load is in its 1.5 × 1.0 m zone. The palletizer reads/writes `PalletReady`, `CurrentPallet` and `PalletHome` (where the pallet stands, `x,z`); after a collection it clones an empty copy of the first pallet (taken at run start). On reset the original pallet goes back to `PalletHome`, empty; the extra pallets are runtime objects and disappear.

**Positions:** robot 1 at (−4.0, 0, 13.6), pallet 1 at (−6.3, 0.072, 13.5); robot 2 at (−14.3, 0, 13.6), pallet 2 at (−16.6, 0.072, 13.5); hosts at (−5.7 / −16, 0.005, 20.5), out of the forklift's way. The pallets have `DeleteOnReset = false`, `Kinematic = true`, and stay where they are on reset. The outfeed end deleters are switched off (`Out*_Deleter`), the stop blades are up.

### Layout

Planned from a sketch (black = truck inbound, red = warehouse, green and blue = corridors, orange = production with 2 lines). Seen in Emulate3D's default view, which is mirrored (+X is left, +Z is down on the screen):

```
 z=-11 ┌───────────────────────┐ ┌──────┐
       │  WAREHOUSE            │ │TRUCK │   (x 6 → -5 / x -5 → -9)
       │  rack, crane          │▶│INBOUND│  InQueue comes through the wall at z -5.4
       │  OutQueue  FL2        │ │      │
 z=-3  └───────┐ door ┌────────┴─┴──────┴──────────────────────┐
               │ (x 0..3)       BLUE corridor  (z -3 → 0)      │
       GREEN   │               ───────────────────────────────│
       corridor│   ┌ line 1 ┐                  ┌ line 2 ┐      │
       (x 0→3) │   │MachineQ│                  │MachineQ2│     │
               │   │ Machine│   PRODUCTION     │ Machine2│     │
 z=15          └──────────────────────────────────────────────┘
              x=3                                            x=-23
```

| Area | Extent (x, z) | Notes |
|---|---|---|
| Receiving room | x −8.8 → 2.6, z −14 → −3 | dock door in the west wall, pallet line (x −5.3 → 0, z −8.2), depalletizer robot, empty-pallet stack, dock forklift |
| Storage room | x 2.6 → 13, z −14 → −3 | `CraneInfeed`, `OutQueue`, crane aisle at x 9.5, four racks; opening in the dividing wall at z −6.2 → −3.6 |
| Truck yard | x −48 → −8.8, z −11 → −3 | asphalt `Floor_Yard`; the trailer rear stops at x −9 in front of the dock door |
| Green corridor | x 0 → 3, z −3 → 22 | left of production; `Line_CorridorGreen` |
| Blue corridor | x −23 → 0, z −3 → 0 | above production; `Line_CorridorBlue` |
| Production | x −23 → 3, z −3 → 22 | `Floor_Hall` (lengthened by 7 m so AGVs have room to collect the pallets at z 13 → 22); line 1 at x −5.7, line 2 at x −16, each in its own yellow zone (`Line_MachineArea`, `Line_Staging2`, 4.7 × 7.5 m, z 3.5 → 11) |

All conveyors are at belt height 0.83 m. Each queue conveyor has its own `StopBlade1`, moved to the belt end (end − 0.14 m) with `InitialBladeState = Up` (a resized belt leaves its stop blade where it was, so move it after any length change).

| Object | Catalog item | Position / settings |
|---|---|---|
| `Truck`, `Trailer`, `InPallet1`–`InPallet6` | Vehicles / truck models, pallets cloned by `TruckController` | the truck parks with the trailer rear at x −9 (door row z −5.4); `BoxCreator` stays off (`PalletMode`) |
| `PalletLine`, `PalletLine_RailA/B` | _e3d_Basics / BoxVisual | pallet conveyor deck 5.4 × 0.9 m, 0.15 m high, centre (−2.62, 0.075, −8.2), yellow side rails; pallets are moved by the depalletizer script |
| `Depalletizer` | Robots / E3D 6-Axis Articulated (copy of `Palletizer1`) | (1.6, 0, −7.2), yaw 90 (the arm solver assumes it) |
| `InQueue` | SmartConveyors / Transport Belt Conveyor | from (0.6, 0.83, −5.4), runs in +X, `Length = 2.3`, ends at x 2.9 where `CraneInfeed` starts; its stop blade is off |
| `CraneInfeed`, `OutQueue` | SmartConveyors / Transport Belt Conveyor | `CraneInfeed` from (2.9, 0.83, −5.4), 6 m, ends at x 8.9; `OutQueue` from (8.9, 0.83, −4.4) running in −X, 5.4 m, ends at x 3.5 where Forklift Production picks up |
| `Crane` | Vehicles / E3D ASRS Crane | home (9.5, 0.045, −5.4) set by the script on every reset; used as a 3D model only |
| `StorageRack` … `StorageRack4` | _e3d_Basics / BoxVisual | x 8.7 and 10.4, z −8.1 and −11.1; floor plate with `Shelf1`–`Shelf3` and `Post1`–`Post4`; physics off |
| `ForkliftProduction` | Vehicles / AGV E3D Forklift | used as a 3D model only, moved by `ForkliftController`; `AttachToConveyor = false`, `InitialPositionOnReset = false` (the script parks it at (3.7, 0, −5.4) facing −X). Parts the script uses: `ForkLHD`, `LiftV`, `LoadPlaceV` (1.45 m in front of the truck origin) |
| `MachineQueue`, `MachineQueue2` | SmartConveyors / Transport Belt Conveyor | from (−5.7, 0.83, 4.2) and (−16, 0.83, 4.2), run in +Z (yaw 270), `Length = 4` |
| `Machine`, `Machine2` | _e3d_Basics / BoxVisual | black boxes 1.5 × 1.6 × 1.5 m at (−5.7, 0.8, 8.2) and (−16, 0.8, 8.2), physics off |
| `MachineDeleter`, `MachineDeleter2` | Loads / Controlled Load Deleter | children of the machine queues, at the belt end (z 8.05); used as the "box is inside the machine" sensor (`IsBlocked`); if no outfeed is set they delete the box when `DeleteLoads` goes true |
| `MachineOutfeed`, `MachineOutfeed2` | SmartConveyors / Transport Belt Conveyor | from (−5.7, 0.83, 8.95) and (−16, 0.83, 8.95), run in +Z, `Length = 3`, ending at z 11.95. Children renamed `Out1_*` / `Out2_*`: `Out1_Deleter` / `Out2_Deleter` (plain Load Deleter at z 11.8, enabled) remove the boxes; `Out*_StopBlade` is set Down and `Out*_UnusedDeleter` is disabled (leftovers of the copy) |
| `CraneLogic` | _e3d_Basics / BoxVisual | (3.5, 0.005, −10.2), script host plate "Crane Controller"; `ConveyorName = CraneInfeed`, the crane frame `Origin` is x 7.5 in the script |
| `ForkliftProdLogic` | _e3d_Basics / BoxVisual | (3.5, 0.005, −9.3), script host plate "Forklift Production"; `PickConveyor = OutQueue`, `DropConveyor = MachineQueue,MachineQueue2`, `Waypoints = 1.8,-4.3;1.5,-1.2` |
| `DepalletizerLogic` | _e3d_Basics / BoxVisual | (1.6, 0.005, −9.4), plate "Depalletizer"; `PalletSpot = -0.6,-8.2`, `DropConveyor = InQueue`, `DropOffset = 0.6`, pallet line settings (`LineSlots 4`, `LinePitch 1.35`, `LineHeight 0.15`) |
| `ForkliftDockLogic` | _e3d_Basics / BoxVisual | plate for `ForkliftDock`: `BoxJob = false`, `InboundTrailer = Trailer`, `StackSpot = -0.6,-9.9`, `ParkPoint = -6.5,-5.7,0` |
| `TruckLogic` | _e3d_Basics / BoxVisual | `TruckController` on `Truck` / `Trailer`: drives in from x −38 to −20.94 (trailer rear at x −9), 6 pallets of 12 boxes |
| `MachineLogic`, `MachineLogic2` | _e3d_Basics / BoxVisual | (−5.7, 0.005, 13.5) and (−16, 0.005, 13.5): script host plates "Machine Controller"; `MachineLogic2` has `DeleterName = MachineDeleter2`; `OutfeedName = MachineOutfeed` / `MachineOutfeed2` |

Script host plates are orange rounded plates on layer `_E3D_Scripts` (script host standard, see `.claude/skills/emulate3d-modelling/SKILL.md` § 5b). Click the plate to select the host.

### Factory building

Built from plain boxes so it is easy to change. Floors and walls have physics off; they are scenery only. Walls are white, 0.2 m thick, **1.2 m high for now** (a low cut-away so you can see in).

| Piece | What it is |
|---|---|
| `Floor_Warehouse`, `Floor_Hall` | light grey concrete: warehouse (x −8.8 → 13, z −14 → −3) and production + corridors (x −23 → 3, z −3 → 22) |
| `Floor_Yard` | dark asphalt for the trucks (x −48 → −8.8, z −11 → −3) |
| `Wall_Back`, `Wall_Front`, `Wall_WhDock_1`, `Wall_Dock_2` | warehouse back wall (z −14, x −8.9 → 13.1), east wall (x 13) and the bottom wall right of the corridor mouth (x 3 → 13.1) |
| `Wall_WhDock_2` | long wall at z −3 from x 0 to −23: receiving room bottom and the top of the blue corridor; the corridor mouth for the production forklift is x 0.1 → 3 |
| `Wall_Recv_West_N`, `Wall_Recv_West_S` | west wall of the receiving room (x −8.8) with the 3.4 m dock door at z −7.1 → −3.7 |
| `Wall_Divide_N`, `Wall_Divide_S` | dividing wall at x 2.6 between the receiving room and the storage room, with a 2.6 m opening (z −6.2 → −3.6) for the belts and the production forklift |
| `Wall_ProdWh_1`, `_2`, `_3` | production hall left (x 3), bottom (z 22) and right (x −23) walls |
| `Line_*` | yellow zone outlines (0.08 m wide BoxTube): `Line_CraneArea`, `Line_Staging1` (truck bay), `Line_MachineArea` / `Line_Staging2` (production lines 1 and 2), `Line_CorridorBlue`, `Line_CorridorGreen` |

Layers: `Floor_*` and `Line_*` on `_E3D_Floors`; `Wall_*` on `_E3D_Walls` (hide this layer when walls block the view). Some pieces keep their old names from the previous layout.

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

**Changing the layout:** the whole warehouse is placed relative to `Origin` (world position of the crane-aisle start) and `DirX` / `DirZ` (±1, mirror/turn); move or turn the warehouse by changing those. Inside that frame the crane home, the pick-up zone, the outfeed drop point, the rack position, the bay pitch and the shelf heights are constants at the top of the script (`CraneHome`, `PickupZoneMin/Max`, `PickupMaxCentreX`, `OutfeedZ`, `DropX`, `DropZoneMin/Max`, `CellX`, `FirstBayZ`, `BayPitch`, `Bays`, `ShelfTopY`). If you move a conveyor or the rack, update those to match. If the infeed direction changes, also flip the "front box" comparison in `BoxAtPickup`.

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

## The forklift script: `ForkliftController` (on `ForkliftProdLogic`)

Copy for reference and version control: [scripts/Playground/ForkliftController.cs](scripts/Playground/ForkliftController.cs). The same script runs twice, once on each host plate; only the settings differ.

- **No fixed coordinates.** At run start the script reads the pick and drop conveyors (position, belt direction, `Length`) and works out where to stop. If you move or turn a conveyor, the forklift follows on the next reset, so the factory layout can change without editing the script.
- **Cycle:** wait until a box rests at the end of the pick conveyor → drive to an approach point `Standoff` in front of it → turn to face the belt → lower the forks just under the belt → creep in at `DockingSpeed` under the box → lift it 10 cm (the box becomes a child of `LoadPlaceV`) → back out → drive to the drop conveyor → wait until its start is clear → creep in and set the box on the belt start (physics back on) → back out. Then it goes back to the pick conveyor.
- **Moving:** straight lines with `MoveTo` (acceleration and deceleration), turns on the spot in small steps. It does not avoid obstacles; the paths are clear in this layout.
- **Reset:** the forklift is parked at the pick approach point facing the pick conveyor, the forks go down and `BoxesMoved` goes to 0.

Settings on each host (property grid, category **Forklift**):

| Property | Value (Forklift Production) | Meaning |
|---|---|---|
| `ForkliftName` | `ForkliftProduction` | Forklift visual to drive |
| `PickConveyor` | `OutQueue` | Takes the front box from the end of this conveyor |
| `DropConveyor` | `MachineQueue,MachineQueue2` | Sets the box on the start of this conveyor. A comma list serves several: the next one in turn, or the first free one if that is full |
| `Waypoints` | `1.8,-4.3;1.5,-1.2` | Optional route as `x,z;x,z` (world metres). Driven in order after the pick, and in reverse after the drop, so the forklift goes through the door and corridor and not through walls |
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
3. Watch `ForkliftProdLogic` → `Status`, `BoxesMoved`; `CraneLogic` → `Status`, `LoadsStored`, `LoadsRetrieved`, `InStock`; `MachineLogic` → `Status`, `BoxesProcessed`.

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

- [x] Pallet AGV to a designated pallet area in the warehouse (done: extra job of Forklift Production, 4 slots; tested with 4-box pallets).
- [ ] Forklift Production now has three kinds of trips; throughput will drop further, a second forklift may be needed.
- [ ] Pallet area is full after 4 pallets (the forklift then leaves further full pallets at the palletizers): decide what happens next (outbound truck, shelves).

- [x] Retrieval: take boxes back out of the rack to an outfeed conveyor (done: outfeed into the machine).
- [x] Machine processing time (done: `ProcessTime` on `MachineLogic`, 20 s, with a Controlled Load Deleter).
- [x] Warehouse turned so the infeed comes from the truck dock (done).
- [x] Balance the flow (done: creator at 20 s per box).
- [x] Long conveyors replaced by forklifts with short queue conveyors (done: now one forklift, warehouse → production).
- [x] Rearrange the factory layout (done 2026-12-22: truck inbound, warehouse, corridors, two production lines).
- [ ] Forklift throughput: about 70 s per box over the longer route, against 20 s from the creator; raise the speed settings or add a second forklift (needs a box-claim so two forklifts don't take the same box).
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

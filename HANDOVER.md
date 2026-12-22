# Handover: Digital Playground

Short "where are we, what's next" page. The full description of the model (layout, objects, scripts, settings) is in [README.md](README.md); this page links to it instead of repeating it.

**Last updated:** 2026-12-22

## Current state

- **Working with forklifts.** Box creator at truck door 2 → `DockQueue` → **Forklift 1** → `InQueue` → scripted crane → rack → crane → `OutQueue` → **Forklift 2** → `MachineQueue` → machine that holds each box for `ProcessTime` (20 s) and then deletes it. A 300 s test at 20× lost no boxes (numbers in the README status box).
- **Bottleneck:** each forklift needs about 33 s per box, the creator makes one every 20 s, so `DockQueue` fills and the creator pauses. See next step 1.
- **Save the model.** The forklift changes were made over the MCP, which can't save: press **Ctrl+S** in Emulate3D, then commit.
- The repo copies of the scripts, [CraneController.cs](scripts/Playground/CraneController.cs), [MachineController.cs](scripts/Playground/MachineController.cs) and [ForkliftController.cs](scripts/Playground/ForkliftController.cs), are the versions sent to the model.

## What is done

| Step | Result | Details in README |
|---|---|---|
| Restart from scratch | Old robot/AMR demo removed, new model saved over `Playground.demo3dx` | — |
| Box creator + infeed | Library Cardboard Box Creator on a Transport Belt; boxes queue at the conveyor's own stop blade | Process flow, Design decisions |
| Crane warehouse | E3D ASRS Crane used as a 3D model only, moved by the `CraneController` script; 15-cell rack made of basic boxes | The crane script |
| Script host standard | Every script sits on an orange rounded "FlowControl-style" plate on layer `_E3D_Scripts` (`CraneLogic`, `MachineLogic`) | Layout table; rule in [SKILL.md](.claude/skills/emulate3d-modelling/SKILL.md) § 5b |
| Factory building | 22 × 12 m hall: Production / Warehouse / Truck dock rooms, yard outside, yellow zone lines | Factory building |
| Machine | Crane also retrieves (oldest first) onto an outfeed into a black `Machine` | Process flow, Layout |
| **Warehouse turned (2026-12-22)** | Infeed now comes from staging area 1 in the dock (6 m, through a new 2 m opening in the dock wall). Crane aisle at x 2; rack stays in the warehouse on the production side of the aisle. Crane picks (+X) and drops (−X) at the same spot, z 0. Outfeed 8 m to the machine, which moved to z 0 | Layout, The crane script |
| **Machine processing time (2026-12-22)** | `ProcessTime` property on `MachineLogic` (default 20 s); Controlled Load Deleter + outfeed stop blade inside the machine | The machine script |
| **Flow balanced (2026-12-22)** | `BoxCreator` → `ReleaseRate` 20 s | Process flow |
| **Forklifts (2026-12-22)** | Long infeed/outfeed replaced by short queue conveyors (`DockQueue`, `InQueue`, `OutQueue`, `MachineQueue`) and two **AGV E3D Forklift** models moved by the `ForkliftController` script (one per area). The script reads the conveyors' positions at run start, so moving a conveyor needs no script change. Machine moved to (−9, 0.8, 3). The other 12 vehicle showroom models were deleted | The forklift script, Layout |

## Next steps

In rough priority order. Items marked **(decide)** need a decision from you before building.

1. **Forklift throughput** **(decide)**: about 33 s per box against 20 s from the creator. Options: raise `TravelSpeed` / `DockingSpeed` / `TurnSpeed` / `LiftSpeed` on the two forklift hosts, shorten the drive by moving conveyors closer, or slow the creator down.
2. **Rearrange the factory layout.** This was the reason for the forklifts: conveyors can now be moved freely, the forklifts follow on the next reset. After moving or resizing a conveyor, move its `StopBlade1` back to the belt end.
3. **Truck dock for 1–2 trucks** **(decide: truck model)**
   - Decided: trucks **deliver** boxes first (they replace the box creator at door 2); later they will also **collect** boxes.
   - Still open: a simple truck made of boxes (cab + trailer), or a truck model you supply. No truck exists in the loaded catalogs.
   - For "collect" later: a second forklift job (rack outfeed → dock queue) with the same script and a new host.
4. **Walls.** They are 1.2 m high for now so you can see inside; the README says how to go back to 4 m.
5. **Later ideas.** PLC/IO signals, scripted NUnit tests, a second rack. Listed in the README under "Ideas / next steps".

## Small clean-ups (any time)

- **`MachineDeleter_Old`** (the previous plain Load Deleter, inside `Machine`) is switched off and unused. Delete it when you're happy (Claude asks before deleting visuals).
- **Old script projects** are still inside the model and unused: `AGVShuttle`, `AMRShuttle`, `ConveyorQueue`, `RobotCell`, `RobotFramework`, `ParametricRobot`, `ShowGuiAspect`, `XamlAnimatedGif`, `AMRFramework`, `FlowControlFramework`. The MCP can't delete scripts, so remove them by hand in Emulate3D's Scripts panel, then save.
- **Old script files** in the repo's `scripts/` folder (`AGVShuttle.cs`, `AMRShuttle.cs`, `ConveyorQueue.cs`, `RobotCell.cs`, `scripts/Playground/AGVShuttle.cs`) belong to the old demo. Delete them or keep them as reference.
- `Icon` on the script host plates is a white placeholder until a real icon image is added. The MCP can't import images.
- `CraneLogic`'s plate is still in production at (−3, −2); move it into the warehouse if you prefer it next to the crane.

## How to pick this up

1. Start Emulate3D 2026 and open `Playground.demo3dx\Model.demo3dx` (the file **inside** the folder).
2. Turn on the **Web Server** switch in the status bar, or run `scripts\Start-Emulate3D-MCP.ps1`, so Claude can reach the model. The script now picks the Emulate3D window that's actually open, even if an old windowless Demo3D process is still running.
3. Reset, then Run, and check `ForkliftDockLogic` / `ForkliftProdLogic` → `BoxesMoved`, `CraneLogic` → `Status` and `MachineLogic` → `BoxesProcessed`.
4. Working rules for Claude are in [.claude/skills/emulate3d-modelling/SKILL.md](.claude/skills/emulate3d-modelling/SKILL.md). The two most important ones:
   - The MCP can't save: press **Ctrl+S** after every change.
   - Send reset and run on their own, and check the model has finished before the next call.

## Things that didn't work (don't retry)

- **Vehicles library** (TrackSystem with AGV or ASRS crane): vehicles never register (`NumVehiclesEnabled` stays 0) and nothing is logged. That's why the crane and the forklifts are scripted.
- **SRM item:** it's a controller plate, not a crane, and it throws a NullReferenceException without matching rack items.
- **`ReleaseEnabled = false` alone** doesn't hold boxes at the end of an unconnected conveyor. Use the conveyor's own stop blade, moved to the belt end (a resized belt leaves its stop blade where it was).

## Good to know

- **Copying a script host copies its script.** `copy_visual` of `ForkliftDockLogic` gave `ForkliftProdLogic` with a working `ForkliftController`; only its settings needed changing. Use that for a second instance of the same controller. For a host with a *different* script, add a fresh BoxVisual and copy only `Plate`, `Icon`, `Label` under it.

# Handover: Digital Playground

Short "where are we, what's next" page for a new session. The full description of the model (layout, objects, scripts, settings) is in [README.md](README.md); this page links to it instead of repeating it.

**Last updated:** 2026-12-22 (end of the session that built the new layout, outfeeds, palletizers and pallet collection)

## Current state

The factory flow, end to end (all scripted; library vehicle controllers don't work here):

```
BoxCreator → InQueue → Crane (CraneController) → StorageRack → Crane → OutQueue
  → Forklift2 (ForkliftController, box job) → MachineQueue / MachineQueue2 (alternating)
  → Machine / Machine2 (MachineController, 20 s, box turns green)
  → MachineOutfeed / MachineOutfeed2 → Palletizer1 / Palletizer2 (robot, PalletizerController)
  → Pallet1 / Pallet2 (2 × 2 × 3 = 12 boxes) → Forklift2 (pallet job) → warehouse pallet area (4 slots)
```

- **Last tests (all passed, no log errors):** 300 s: crane stored 15, retrieved 12; 700 s: 5 boxes processed and stacked per line; 1000 s with 4-box pallets: both pallets delivered to warehouse slots 1 and 2, fresh pallets filling.
- **Not tested yet:** a full 12-box pallet (about 1700 s model time per line at the current rate); all 4 slots full; Forklift 2 under long runs with all three trip types.
- **Save the model.** Everything was changed over the MCP, which can't save: press **Ctrl+S** in Emulate3D, then commit (the user does git by hand). The model was left **reset**, pallets at their palletizer spots, `Layers = 3`.
- The repo copies of the scripts in [scripts/Playground/](scripts/Playground/) (`CraneController.cs`, `ForkliftController.cs`, `MachineController.cs`, `PalletizerController.cs`) are the versions sent to the model.

## Known problems / open questions

1. **Forklift 2 is the bottleneck** **(decide)**: about 70 s per box over the long route, against one new box every 20 s, and it now also does pallet trips. Options: raise the speed properties on `ForkliftProdLogic`, shorten the route, slow `BoxCreator` (`ReleaseRate`), or add a second forklift (needs a box-claim so two forklifts don't take the same box from `OutQueue`).
2. **Pallet area is limited to 4 slots** (`PalletSlots` on `ForkliftProdLogic`). When full, further full pallets wait at the palletizers and the robots stop. **(decide)** what happens to stored pallets: an outbound truck/collect flow, shelves, or more slots.
3. **Truck inbound** **(decide: truck model).** The `BoxCreator` stands in for trucks. Trucks should deliver first and collect later; no truck exists in the loaded catalogs (build one from boxes or supply a model).
4. **Docs/outputs that are out of date:**
   - `docs/images/playground-forklifts.png` (README screenshot) shows the layout before the outfeeds, palletizers and the longer hall. Take a new one.
   - The Confluence page "Digital Playground – Emulate3D model built with Claude Code" (id 252968961, space DT) still has the old text and screenshot.
   - The ASCII layout in the README has the old hall length (z 15; now z 22) and no palletizers.
5. **Cosmetic:** `PalletizerLogic/2` are plain hidden boxes, not yet the orange plate style (standard in the SKILL, § 5b). Zone line names `Wall_WhDock_*` / `Line_Staging*` are leftovers of the old layout. Walls are 1.2 m high for now.

## What changed in this session (for orientation)

| Area | What |
|---|---|
| Layout | Rebuilt from a sketch: truck inbound bay, warehouse (11 × 8 m), blue corridor (top of production), green corridor (left), production hall x −23 → 3, z −3 → **22** (lengthened by 7 m for the pallet AGV). Two identical lines at x −5.7 and −16 |
| `CraneController` | Whole warehouse placed in a movable frame (`Origin`, `DirX`, `DirZ`); zone corners sorted with `Lo()/Hi()` (a swapped min/max once made the crane pick up the box it had just put down) |
| `ForkliftController` | Comma list of drop conveyors (round robin), `Waypoints` route (through the door), and the **pallet job** (`PalletHosts`, `PalletWaypoints`, `PalletSlots`, `PalletFacing`, `PalletsMoved`) |
| `MachineController` | `OutfeedName`: the box is turned green and handed to an outfeed belt instead of being deleted (empty = old delete behaviour) |
| `PalletizerController` (new) | Own arm solver for the E3D 6-axis robot (J1 yaw, J2/J3 pitch, J5 keeps the tool down; the library `MoveIKImmediate` crashes on it), stacks boxes, `PalletReady` / `CurrentPallet` / `PalletHome`, clones a fresh empty pallet after a collection, empties the pallet on reset |
| Deleted (with OK) | Old walls, `Forklift1`, `DockQueue`, `ForkliftDockLogic`, `MachineDeleter_Old` / `_Old2` |

Details for all of this are in the README (Process flow, Layout tables, script sections).

## Next steps (suggested order)

1. Ctrl+S, commit, and take a new README screenshot.
2. Run a long test (set `Speed` 20, run to about 2000 s) to see a full 12-box pallet delivered, and read `PalletsMoved`, `PalletsDone`, `BoxesProcessed` on all hosts.
3. Decide the forklift bottleneck and the fate of stored pallets (questions 1 and 2 above).
4. Truck inbound (question 3).
5. Cosmetics: plates for the palletizer hosts, rename old zone lines, new Confluence page text.
6. Later ideas: PLC/IO signals, scripted NUnit tests, second rack. Listed in the README under "Ideas / next steps".

## Small clean-ups (any time)

- **Copy leftovers** on the outfeeds: `Out1_UnusedDeleter` / `Out2_UnusedDeleter` (disabled controlled deleters), `Out1_Deleter` / `Out2_Deleter` (plain deleters, now disabled because the palletizers take the boxes), and `Out*_EndSupport`, `Out*_PE1`. Harmless; delete them if you like (ask first).
- **Old script projects** inside the model, unused: `AGVShuttle`, `AMRShuttle`, `ConveyorQueue`, `RobotCell`, `RobotFramework`, `ShowGuiAspect`, `XamlAnimatedGif`, `AMRFramework`, `FlowControlFramework`. (`ParametricRobot` is **used** by the palletizer robots, keep it.) The MCP can't delete scripts: remove them by hand in Emulate3D's Scripts panel, then save.
- **Old script files** in the repo's `scripts/` folder (`AGVShuttle.cs`, `AMRShuttle.cs`, `ConveyorQueue.cs`, `RobotCell.cs`, `scripts/Playground/AGVShuttle.cs`) belong to the old demo. Delete them or keep them as reference.
- `Icon` on the script host plates is a white placeholder until a real icon image is added. The MCP can't import images.

## How to pick this up

1. Start Emulate3D 2026 and open `Playground.demo3dx\Model.demo3dx` (the file **inside** the folder).
2. Turn on the **Web Server** switch in the status bar, or run `scripts\Start-Emulate3D-MCP.ps1`, so Claude can reach the model.
3. Reset, then Run, and check `ForkliftProdLogic` → `Status`, `BoxesMoved`, `PalletsMoved`; `CraneLogic` → `Status`, `InStock`; `MachineLogic` / `MachineLogic2` → `BoxesProcessed`; `PalletizerLogic` / `PalletizerLogic2` → `Status`, `BoxesOnPallet`, `PalletsDone`.
4. Working rules for Claude are in [.claude/skills/emulate3d-modelling/SKILL.md](.claude/skills/emulate3d-modelling/SKILL.md). The most important ones:
   - The MCP can't save: press **Ctrl+S** after every change.
   - Send reset and run on their own, and check the model has finished before the next call.
   - Deleting visuals needs the user's OK each time. The user does all git by hand.

## Things that didn't work (don't retry)

- **Vehicles library** (TrackSystem with AGV or ASRS crane): vehicles never register (`NumVehiclesEnabled` stays 0) and nothing is logged. That's why the crane and the forklifts are scripted.
- **`Visual.MoveIKImmediate` on the E3D 6-axis robot** throws an InvalidCastException (it expects a physics object) and stops the model. Use the own solver in `PalletizerController` (set joint `RotationDegrees`).
- **SRM item:** it's a controller plate, not a crane, and it throws a NullReferenceException without matching rack items.
- **`ReleaseEnabled = false` alone** doesn't hold boxes at the end of an unconnected conveyor. Use the conveyor's own stop blade, moved to the belt end (a resized belt leaves its stop blade where it was).

## Good to know

- **Copying a script host copies its script**, and copying a conveyor or robot copies its children **with the same names** (rename them by id right away, or `FindVisual` by name finds the wrong one). A host with a *different* script: add a fresh BoxVisual and copy only `Plate`, `Icon`, `Label` under it.
- **Loads added from the catalog are deleted on reset** (`DeleteOnReset`). The pallets have `DeleteOnReset = false` and `Kinematic = true`; boxes reparented to a pallet survive a reset, so `PalletizerController` deletes them in `OnReset`.
- **Patching a live script cheaply:** `modify_script_lines` with the *original* line numbers (all edits of one call refer to the same numbering), then replay the same edits on the repo file. `modify_source_within_project` needs the complete file, `Type` "Project", `Name` = project name, source name with `.cs`.
- **Orientation:** Emulate3D's default view is mirrored (+X on the left of the screen, +Z down). Yaw 90 makes local +X point to −Z.
- After a reset, E3D keeps animating for a moment, so read properties twice a few seconds apart before trusting them.

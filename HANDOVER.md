# Handover: Digital Playground

Short "where are we, what's next" page for a new session. The full description of the model (layout, objects, scripts, settings) is in [README.md](README.md); this page links to it instead of repeating it.

**Last updated:** 2026-12-22 (end of the session that built the new layout, outfeeds, palletizers and pallet collection)

## Current state

The factory flow, end to end (all scripted; library vehicle controllers don't work here):

```
BoxCreator → InQueue → Crane (CraneController) → StorageRack → Crane → OutQueue
  → ForkliftProduction (ForkliftController, box job) → MachineQueue / MachineQueue2 (alternating)
  → Machine / Machine2 (MachineController, 20 s, box turns green)
  → MachineOutfeed / MachineOutfeed2 → Palletizer1 / Palletizer2 (robot, PalletizerController)
  → Pallet1 / Pallet2 (2 × 2 × 3 = 12 boxes) → ForkliftProduction (pallet job) → warehouse pallet area (4 slots)
```

- **Last tests (all passed, no log errors):** 300 s: crane stored 15, retrieved 12; 700 s: 5 boxes processed and stacked per line; 1000 s with 4-box pallets: both pallets delivered to warehouse slots 1 and 2, fresh pallets filling.
- **Not tested yet:** a full 12-box pallet (about 1700 s model time per line at the current rate); all 4 slots full; Forklift Production under long runs with all three trip types.
- **Save the model.** Everything was changed over the MCP, which can't save: press **Ctrl+S** in Emulate3D, then commit (the user does git by hand). The model was left **reset**, pallets at their palletizer spots, `Layers = 3`.
- The repo copies of the scripts in [scripts/Playground/](scripts/Playground/) (`CraneController.cs`, `ForkliftController.cs`, `MachineController.cs`, `PalletizerController.cs`) are the versions sent to the model.

## Inbound pallets and depalletizer (added 2026-12-23)

The truck now brings **6 full pallets** (2 x 2 x 3 boxes each) instead of loose boxes; `BoxCreator` stays off.

```
Truck (TruckController, PalletMode) -> pallets on the trailer, slide to the rear row
  -> ForkliftDock (ForkliftDockLogic, pallet job "Inbound") -> pallet spot (-3.6, -8.2) **inside the warehouse** (moved 2026-12-23: robot (-1.6, -7.2) yaw 90, empty stack (-3.6, -9.9), `InQueue` now at z -4.7 so the wall opening stays free; forklift enters via waypoints (-6.5,-5.7);(-4.2,-5.7))
  -> Depalletizer robot (DepalletizerController, top layer first) -> start of InQueue
  -> ForkliftWarehouse -> CraneInfeed -> crane (unchanged)
  -> ForkliftDock: empty pallet -> stack at (-3.6, -9.9), up to 8 high
```

- **Wall removed (2026-12-23):** `Wall_WhDock_3` and `Wall_Dock_1` (the x -5 wall between the dock yard and the warehouse) are deleted. `OutQueue` shortened to 1.4 m (x 4.9 → 3.5) so the corridor mouth (x 0.1..3, z -3) is free; its end parts were moved by hand. It is still straight: a real bend needs a second belt and a change in the pick logic.
- **Pallet line + belt (2026-12-23):** `PalletLine` (4 places, x -7.65..-3.6 at z -8.2, 0.15 m high) holds the pallets from the truck; the dock forklift fills it from the back, the depalletizer slides the nearest pallet to the spot (`Line*` properties on `DepalletizerLogic`, read by `ForkliftController`). `InQueue` is now a straight belt (-2.2 → 2.9, z -5.4) feeding `CraneInfeed` directly; its stop blade is off. `ForkliftWarehouse` and `ForkliftWhLogic` were deleted on 2026-12-23 (no longer needed).
- **Layout rework, stage 1 (2026-12-23, see `warehouse layout design.md`):** new west wall with a 3.4 m dock door (`Wall_Recv_West_N/S`, x -8.8) and a dividing wall at x 2.6 (`Wall_Divide_N/S`) with a 2.6 m opening (z -6.2..-3.6) for both belts and the production forklift. Receiving room = x -8.8..2.6, storage room = x 2.6..9. `Wall_Dock_2` moved to z -14; floors resized. Robot now at (1.6, -7.2), pallet spot (-0.6, -8.2), pallet line x -5.3..0, stack (-0.6, -9.9), `InQueue` x 0.6..2.9. 500 s test: 33 boxes unloaded, crane stored 25, no problems. **Not done yet:** long infeed/outfeed buffers, south opening moved east, dock door frame, floor markings.
- **Layout rework, stage 2 (2026-12-23):** storage room widened by 4 m (east wall `Wall_Front` x 13, back/south walls and `Floor_Warehouse` extended). Crane, `StorageRack`..`StorageRack4`, `Line_CraneArea` and `DecoRack5/6` moved +4 m in x; `CraneController` `Origin` changed from x 3.5 to 7.5 (it puts the crane at `Origin + 2` on every reset; `Crane.InitialPositionOnReset` is now false). `CraneInfeed` is 6 m long (x 2.9 → 8.9), `OutQueue` 5.4 m (x 8.9 → 3.5). Pallet line is now a working conveyor: the forklift drops only on the far end (next to the trucks), `DepalletizerController` moves every pallet one place forward when the place in front is free (`LineTick`). 500 s test: 36 boxes unloaded, 3 pallets done, crane stored 18 and retrieved 18.
- **Moved (older):** `InQueue` now starts at x -5.0 (was -8.6) so the bay is free; the whole belt moved with its parts.
- **New visuals:** `Depalletizer` (robot copy, yaw 90 like the palletizers), `DepalletizerLogic`, `ForkliftDock`, `ForkliftDockLogic`, hidden templates `InboundBoxTemplate` and `InboundPalletTemplate`.
- **Scripts:** `TruckController` (pallet mode), `ForkliftController` (inbound job, `BoxJob` switch), new `DepalletizerController`. Repo copies in `scripts/Playground/`.
- **Test (500 s, speed 10):** 2 pallets taken to the depalletizer, first one emptied and stacked, 20 boxes moved, crane stored and retrieved 10, no errors from these scripts.
- **Bottleneck:** `ForkliftWarehouse` moves about one box per 38 s, the depalletizer could do more ("Waiting for space on InQueue"). Item 16 (more forklifts) would fix it.
- **Pitfalls:** a robot copy must keep yaw 90 (the arm solver assumes it); `modify_script_lines` line numbers must come from the live source, not the repo copy (the two differ); NuGet restore can time out, retry once.
- **Not done:** save with Ctrl+S; `Depalletizer` / `DepalletizerLogic` / `ForkliftDockLogic` label text and layers not checked; the trailer is closed, so pallets inside are not visible.

## Known problems / open questions

1. **Forklift Production is the bottleneck** (a second forklift, `ForkliftWarehouse` on `ForkliftWhLogic`, now moves boxes `InQueue` → `CraneInfeed`; whether production still lags needs a new test) **(decide)**: about 70 s per box over the long route, against one new box every 20 s, and it now also does pallet trips. Options: raise the speed properties on `ForkliftProdLogic`, shorten the route, slow `BoxCreator` (`ReleaseRate`), or add a second forklift (needs a box-claim so two forklifts don't take the same box from `OutQueue`).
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

## 2026-12-23: layout stage 3 (robot east, infeed north), built, not saved
- Dividing wall moved to x 5.6 (`Wall_Divide_N`, new `Wall_Divide_N1`, `Wall_Divide_S`), opening for the infeed at z -12.45 to -11.35. Depalletizer at (4.6, 0, -7.2), `PalletLine` shifted to x -2.3 to 3.1, `PalletSpot 2.4,-8.2`, `DropOffset 0.4`.
- `InQueue` now runs north at x 4.7 (yaw 90, z -9.5 to -12.0), turns onto `CraneInfeed` (x 2.9 to 8.9 at z -11.9, 0.8 m wide, raised to y 0.85 so boxes step up onto it). Guide rails (physics deflectors): `InQueueRail_W/E`, `InfeedRail_N/S`. Without the rails and the 2 cm step, boxes fell off at the turn.
- `CraneController`: `Origin (7.5, 0, -11.9)`, `DirZ = 1`, `DropLz = 7.5`: pick-up at the north end of the aisle, outfeed at z -4.4 at the south end. Racks moved to z -9.2 and -6.2.
- Test (500 s, speed 10): 27 boxes unloaded, 2 pallets, crane stored 14 / retrieved 14, production forklift 6, no boxes on the floor.
- Still to build: 6-place shipping conveyor (north strip), outbound job in `ForkliftController`, loading phase in `TruckController`; `Line_CraneArea` outline and decorations not adjusted.

## 2026-12-23: outbound (shipping) built, not saved
- `ShipLine` (floor plate, x -8.3 to 0, z -12.5) and `ShipLine_Rail` mark the 6 shipping slots. It is a staging lane, not a moving conveyor: pallets stand where the production forklift sets them.
- `ForkliftProdLogic`: `PalletSlots` = the 6 slots (east end first), `PalletWaypoints = 1.5,16.4;1.5,-1.2;0.8,-3.4;-3.8,-4.2;-3.8,-9.6`.
- `ForkliftController`: new outbound job (`ShipSlots`, `ShipFacing`, `OutboundFacing`, `OutboundMoved`): when `TruckLogic.Loading` is true the dock forklift takes the first pallet from the shipping slots (west end first) and sets it on the trailer at `TruckLogic.OutboundNext`, then reparents it to the trailer.
- `TruckController`: new `RunBay` loop. After the inbound pallets are all off it sets `Loading` and `OutboundNext` (rows loaded front to rear), and leaves for `LeavePoint` when `OutboundCount` pallets are on the trailer or after `LoadTimeout` seconds (900). On reset the shipped pallets are put back in the scene.
- `ForkliftDockLogic`: `StackSpot 0.6,-6.0`, `StackFacing 1,0` (empties stack south of the pallet line).
- Test with 2 inbound pallets, 1 outbound test pallet: truck unloaded, forklift loaded it, truck departed. NOT tested yet: a real palletizer pallet carried by Forklift Production to the shipping lane (production is slow: 6 boxes per 500 s), and the new `PalletWaypoints` route.
- Repo copies `TruckController.cs`, `ForkliftController.cs`, `CraneController.cs` match the live model; `DepalletizerController.cs` is still the old copy.

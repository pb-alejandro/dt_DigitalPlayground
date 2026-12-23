# Warehouse layout design (proposal, not built)

Status: draft from the 2026-12-23 chat. Nothing in the model has been changed for it. It belongs to item 28 in [next steps.md](next%20steps.md).

Picture: [warehouse layout design.svg](warehouse%20layout%20design.svg) (open it in a browser or the IDE).

## Ideas from the user

1. The storage (crane and racks) sits **behind a wall**, in its own room.
2. A **long infeed conveyor** and a **long outfeed conveyor** connect the rooms through that wall. They work as buffers: during a big load or unload the material flow is not the bottleneck.
3. The **depalletizer robot moves to the east side** of the receiving room, next to the dividing wall, so its belt does not cross the whole room.
4. Closed hall with a dock door (chosen earlier).

## Proposed layout (west to east, today's coordinates, sizes to be measured)

```
 yard        RECEIVING ROOM                         | wall |        STORAGE ROOM
 truck  door  pallet line -> [robot] -> short belt --+-opening-> long infeed belt -> crane -> racks
 (x<-9) (x-9.5)  x -7.7..-3.6      x ~ 1.0           x ~ 3.5       (buffer, 8-12 m)
                                                                    long outfeed belt <- crane
                                                  <-opening- ... -> exit to production corridor
```

| Zone | What | Notes |
|---|---|---|
| Dock door | Roller door in a new west wall, at the trailer row (z -5.4) | Dock forklift drives through; trailer rear stays at the door |
| Receiving room | Pallet line, empty-pallet stack, dock forklift, robot cell | Forklift aisle marked on the floor; robot cell fenced on three sides |
| Dividing wall | New wall at about x 3.5 with one opening (infeed) | Replaces the open space between today's robot and crane |
| Robot | Moves from x -1.6 to about x 1.6, next to the wall. The pallet spot moves with it to about x -0.6 (the arm reaches about 3.1 m); the 4-place line then runs west from the spot, x -5.3 to 0 | Short belt (about 2.5 m) from the robot through the wall opening |
| Long infeed | Accumulating belt inside the storage room, 8 to 12 m, snaking along the wall if needed | 2 boxes per metre, so 8 m holds 16 boxes (more than one pallet of 12), 12 m holds 24 |
| Storage room | Crane and racks as today | Door for service access only |
| Long outfeed | About 9 m, from the crane back along the south side to a pick point at about x 5, next to a new opening in the south wall (x 4 to 6.5) that replaces today's corridor mouth at x 0.1 to 3 | The production forklift picks there and drives straight out; the outfeed never passes the dividing wall |

## Things to decide or check before building

- **Where the production forklift picks up.** Today it picks at the end of `OutQueue` and drives through the corridor opening at x 0.1..3 in the south wall. A long outfeed must end where that forklift can reach it without blocking the corridor.
- **Belt shape.** Transport belts are straight only. Corners need extra belts or a curved library conveyor, and the forklift pick script reads one straight belt end.
- **The crane is the real limit, not the belts.** In the 400 s test run the crane stored 20 boxes (about 3 per minute) while the robot unloaded 35. Long belts smooth bursts, but a sustained load above that rate still queues. A second crane, or a faster crane, would be needed to raise the sustained rate.
- **Wall height.** Walls are 1.2 m so the camera sees inside. A closed hall needs a roof option that can be hidden (item 21).
- **Scripts to retune after moving things:** `DepalletizerLogic` (`PalletSpot`, `DropOffset`, `LineDirection`), `ForkliftDockLogic` (`StackSpot`, `ParkPoint`, `InboundWaypoints`), the `ForkliftProdLogic` waypoints, and the truck park point if the door moves.
- **Test after the build:** reset, 500 s run, compare boxes moved, crane stored and retrieved with the last results in HANDOVER.md.

## Suggested build order

1. Fix the room split: new west wall with the dock door, dividing wall with two openings.
2. Move the robot east, shorten its belt, extend the infeed through the opening.
3. Build the long infeed and outfeed, then move the production forklift pick point.
4. Floor markings, fence, bollards, lighting (items 17 to 24).

## Outbound and moved robot (approved 2026-12-23, see `outbound proposal.svg`)

- Depalletizer robot moves 3 m east (x 1.6 to 4.6) so it no longer stands at the mouth of the green corridor. The dividing wall moves from x 2.6 to 5.6; the storage room is 3 m narrower.
- Pallet line shifts east with the robot (spot x 2.4, line x -2.3 to 3.1, z -8.2).
- Infeed belt runs north along the wall (x 4.7, z -9.4 to -12.3), then east through an opening in the north of the wall to the north end of the crane aisle. Racks shortened to 6 m (z -11.2 to -5.2). CraneController must pick at the aisle's north end.
- Outfeed stays at z -4.4, now ending at x 5.2.
- New shipping conveyor: 6 places, x -8.3 to 0, z -12.5. Production forklift drops finished pallets at the east end, the dock forklift picks at the west end and loads the trailer after the truck has unloaded; then the truck leaves.
- To check: forklift routes cross the room; crane script change; truck loading phase.

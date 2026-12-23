# Next steps: Digital Playground

Pick items by number. Current state: [HANDOVER.md](HANDOVER.md), [README.md](README.md). Rule: library items first, C# only where needed.

## Forklift fleet

15. Charging stations for the forklifts (battery drains, forklift charges when low), in warehouse and production.
16. Variable for active forklifts (1 to 4), set separately for warehouse and production.

## Flow and logistics

1. Outbound trucks collect the stored pallets (see 27).
2. Second production forklift with a box-claim (included in 16).
3. Second or deeper rack.
4. Quality check station with a reject belt.
5. Forklift battery (replaced by 15).

## Process

6. Second machine type with a product mix.
7. Random machine breakdowns.
8. Shift schedule with breaks.

## Data and control

9. KPI dashboard (HTML artifact).
10. PLC/IO signals on machines, conveyors and palletizers.
11. Scripted NUnit regression tests.

## Visual and polish

12. Safety zones for pedestrians.
13. Camcorder demo video.
14. Clean-ups: palletizer plates, old zone line names, unused scripts, new README screenshot, Confluence page.

## Decorations

17. Warehouse dressing: racks, stacked pallets, floor markings.
18. Production hall dressing: guards, cabinets, cable trays, workbenches.
19. Truck dock: doors, bumpers, yard markings.
20. Safety and signs: bollards, crossings, extinguishers, exit signs.
21. Building details: roof (hideable), windows, doors, break room.
22. People and props: static workers, parked pallet truck.
23. Lighting, shadows and a new README screenshot.
24. Metallic reflections on racks, machines, robots, forklifts and a glossy floor.

## Trucks and pallets

25. Inbound truck schedule: table of arrivals, yard queue, boxes per truck.
26. Inbound pallets and a depalletizer robot that feeds `InQueue`. **Built 2026-12-23** (see HANDOVER.md); open: truck schedule (25), more pallets per truck.
27. Shipping pallets: orders, outbound schedule, forklift loads the trailer.
28. Warehouse layout rework: tidy west-to-east flow (dock, pallet line, robot, belt, crane, racks), closed hall with a dock door, aisles and floor markings. Chosen 2026-12-23, postponed by the user.

## Script host icons

30. Distinct coloured icons and role-coloured plates for all script hosts (robot, gear, conveyor, camera, analytics, forklift, truck). Added 2026-12-23. Plan, sources, catalogue and SVG files live outside the repo in `C:\Users\acirugeda\Documents\E3D-Icons\` (`icons plan.md`, `icon catalogue.md`, `gallery.html`, `svg/`).

## Suggested order

1. Long test (`Speed` 20, about 2000 s) to find the real bottleneck.
2. Items 16 and 15 (fleet size, charging).
3. Items 25, 26, 1, 27 (full truck loop).
4. Items 6 and 7.
5. Items 17 to 24 (decorations) once the layout is final.
6. Items 9 and 10.

## Open decisions

- Truck model: build from boxes or supply one.
- Schedule in model time or clock time.
- Inbound and outbound trucks: same dock bay or separate.
- Which forklift unloads trucks and loads shipments.
- Depalletizer: own script or mode of `PalletizerController`.
- Where empty pallets go.
29. Outbound (shipping) rework, approved 2026-12-23 (see `outbound proposal.svg`): depalletizer 3 m east with the dividing wall, infeed belt runs north then east to the north end of the crane aisle, new 6-place shipping conveyor in the north strip of the receiving room; production forklift drops finished pallets there, dock forklift loads the trailer after unloading. Needs: CraneController pick at the aisle's north end, outbound job in ForkliftController, loading phase in TruckController. Item 27 is covered by this. **Built 2026-12-23** (shipping lane, dock forklift loads, truck leaves); open: moving conveyor mechanics for the lane, real palletizer pallets not yet seen on the lane, next truck after departure, Line_CraneArea outline, decorations.

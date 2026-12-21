---
name: emulate3d-modelling
description: Working rules and hard-won lessons for building, scripting and testing Emulate3D (Demo3D, .demo3dx) models with Claude, especially through the Emulate3D MCP server (find_visual, modify_visual, copy_visual, modify_source_within_project, run_scripted_tests, document_run/reset). Use this skill whenever the user works on an Emulate3D model, a C# script/aspect/NativeObject in E3D, sensors, loads, grippers, deflectors, load deleters, catalogs (.catalog3dx), the asset manager, scripted NUnit tests in E3D, Camcorder videos or PLC/IO bindings in a digital-twin / virtual-commissioning model - even if they only say "the model", "the sim" or "E3D".
---

# Emulate3D modelling with Claude

These rules come from several weeks of building a virtual-commissioning model
(robot tools, grippers, jigs, conveyors, PLC bindings, scripted tests, videos)
with Claude and the Emulate3D MCP server. Most of them were learned the hard way:
crashes, lost masters, broken compiles. Read the core rules below every time; open the
reference files when the task touches their topic.

## Core rules (always)

### 1. One E3D call at a time around run/reset
The MCP returns **before** Emulate3D has finished a reset or run. The next call then
collides with it and E3D crashes or hangs.
- Send `document_reset` or `document_run` **alone** in a message. Never batch it with
  another E3D call (property edits included).
- Wait for completion with a concrete probe, in a **separate** message:
  1. `find_visual` on one visual you know exists (proves E3D answers at all);
  2. `get_property` on a value the reset/run changes (a plate or part pose, a sensor's
     blocked state, a controller `Status`), read twice a few seconds apart;
  3. continue only when both reads agree and match what the reset/run should give.
  For `run_scripted_tests` the probe is the report file: wait until
  `Summary.md` / `LastResults.txt` gets a new LastWriteTime (watch it from PowerShell in
  the background), then send the next E3D call.
- No scene edits while a run is in progress. One scene change per step.
- Reset before you run after moving anything (ghost physics bodies stay otherwise).

### 1b. When the Emulate3D MCP is down
"ECONNREFUSED" / tool missing = E3D is closed, the MCP add-in is not started, or a model is
being reopened (the connection drops on every reopen).
- Tell the user and ask them to start E3D / the MCP add-in; don't retry in a loop.
- Meanwhile work offline only: read `Model.demo3dx` XML and script files, plan, edit
  script files on disk **only if the user confirms the model is closed** (core rule 2).
- After it reconnects, check which model is open (`get_scripts` or a model-specific
  visual) before any edit.

### 2. The open model is the truth, not the disk
- Script edits on disk do **not** reach the open model; it keeps its in-memory source and
  a save writes the old source back over your edit. Push with
  `modify_source_within_project`.
- Exception: when the model is **not open** in Emulate3D, editing its script files on disk
  is fine (and often easier, e.g. when the MCP is down or for several models at once):
  the edits load the next time the model is opened. Ask the user to confirm the model is
  closed first. If you edited on disk while it was open, the user must reopen it
  **without saving** to pick the edit up.
- Send the **real, complete** content of the changed file. A placeholder source replaces
  the live file at once and breaks the compile.
- The source `Name` must include `.cs`; without it a second source is added, the project
  fails to compile silently and the **old assembly keeps running**.
- After a push, diff live vs disk with `get_project_sources` (save the result to a file).
- The MCP cannot save the model. Ask the user to save, and to save **before** any risky or
  bulk step.
- The MCP app can switch to another open model without notice: check a model-specific
  visual or `get_scripts` before pushing.

### 3. Protect the user's model
- Never run the model with a gripper sensor near a master; a reset can delete what a
  sensor gripped. Test on clones and delete them afterwards.
- Never touch the user's hand-placed reference objects or live controllers in tests;
  tests clone what they need.
- Any test or script that moves a model part must record and restore its pose.
- Deleting visuals needs the user's OK each time.
- Before closing a step, verify what you claim (children list, positions **after a
  reset**), never from one world position alone.

### 4. Keep it simple and user-driven
- When a scripted workaround fails once, stop and offer the manual E3D UI step (exact
  clicks, visual names). Keep scripts for bulk work and verification.
- No polling loops and no automatic "self-heal" on reset/run start. Use real events
  (sensor blocked, mode change) and offer repair/maintenance as a `[Context]` function the
  user triggers.
- Don't add helper scripts or features the user did not ask for.
- When the user must check something, give an **exact** list: where to click/search,
  visual/property/tag names, and the expected result. Never "check it looks right".

### 5. Layers, names, properties
- Put new visuals on existing layers first (team convention `_E3D_<Purpose>`, e.g.
  `_E3D_Deflectors`, `_E3D_PositionReferences`, `_E3D_tmp` for script helpers). New layer
  only per that standard or after asking. Layer is per visual: set it on every child.
- Script properties are **simple** properties: `SimplePropertyValue<T>` /
  `AddSimpleProperty`, never `CustomPropertyValue` or the MCP `create_custom_properties`
  tool (those are "advanced" and hidden from the simple grid).
- Selection properties are enums (dropdowns), not free text.
- Every bool "trigger" property also gets a `[Context("Verb Noun")]` function calling the
  same private method (not for test switches).
- Repeated visuals (holders, slots, stations) stay identical, with identical child names,
  so the asset manager can propagate them. Change one, let the user propagate.

### 5b. Script host visuals (standard)
Every C# controller script that isn't part of a catalog item sits on a **script host**
that looks like a FlowControl block, so logic is easy to spot and click on the floor:
- **Host:** `_e3d_Basics / BoxVisual` named `<Purpose>Logic` (e.g. `CraneLogic`), on the
  floor away from the process, `Visible = false`, `PhysicsEnabled = false`. It carries the
  script and its simple properties. A hidden parent still shows its children.
- **Children** (all `Selectable = false`, `SelectParentWhenPicked = true`,
  `PhysicsEnabled = false`, `CastsShadow = false`), in host-local metres:
  - `Plate`: BoxTubeVisual 1.35 × 0.01 × 0.35, centre (0, 0, 0), all four sides visible,
    `Thickness` 0.015, every `Corner*` `{"Style":"Radius","Radius":0.175,"Visible":true}`,
    `EndYmax` `{"Visible":true,"Material":<fill>}`, `OuterMaterial` = darker rim.
    Default fill orange (255, 140, 0), rim (140, 60, 0).
  - `Icon`: BoxTubeVisual 0.22 × 0.006 × 0.22 at (−0.45, 0.005, 0), corners radius 0.04,
    white top cap, dark rim (60, 60, 60). Placeholder until a real icon image is added
    (the MCP cannot import images).
  - `Label`: Text visual at (+0.13, 0.009, 0), rotation (90, 180, 180), black,
    `LineHeight` 0.11, Bold, text = what the script does ("Crane Controller").
- **Layer:** host and every child on `_E3D_Scripts`.
- **How (MCP):** `_e3d_Basics` has no BoxTube. Copy an existing script host (or any
  BoxTubeVisual) with `copy_visual` and set **every** `Corner*` as an object, because
  the source's own corner settings carry over and `CornerStyle` alone doesn't change them.
  Keep the label ≥ 3 mm above the plate top or it z-fights. Check the look with
  `get_snapshot`.

### 6. Tests
- Group tests in areas with `Run<Area>` simple bool switches on a selector box; run only
  what a change touches, everything at the end. Put the user's switch values back.
- Fast forward (`RunSpeed = -1`) unless the user wants to watch.
- Every fixture sets the controller state it needs and restores what it found; never
  "fix" a failing test by hand-editing the saved model state.
- Purely visual changes need no functional test run; check geometry by reading visuals.
- Big runs crash E3D (window-handle exhaustion) and exceed the MCP 300 s idle timeout:
  run one area at a time, or let the user run it from the Test Runner and read the report.

## Reference files - read when relevant

| Topic | File |
|---|---|
| MCP tool quirks (modify_visual, copy_visual, timeouts, what MCP can't do) | `references/mcp-tool-quirks.md` |
| C# scripting in E3D (projects, NativeObject, partial files, enums, bindings) | `references/scripting.md` |
| Sensors, loads, physics, deflectors, grippers, load deleters, paths | `references/physics-sensors-loads.md` |
| Scripted NUnit tests, switches, reports, test hygiene | `references/testing.md` |
| Catalogs, masters, asset manager, IO binding cleanup, model XML files | `references/catalog-assets-files.md` |
| Camcorder videos, keyframes, scripted animations, primitive props | `references/camcorder-videos.md` |

## Maintaining this skill
After editing any skill file, rebuild the packages with
`.claude/skills/build-skill-packages.ps1` and re-check `.claude/skills/_tests/trigger-prompts.md`
if a `description` changed.

## Skill vs memory
This skill is the main source for these rules. Auto-memory notes are older, dated
observations and keep only in-progress work and user preferences; when a memory note and
this skill disagree, follow the skill and tell the user so the stale one gets fixed.

## Commit messages
The user does all git/GitHub work by hand; never run git commands. When asked for a commit
message, give it in one fenced text block ready to paste:
- A summary line of at most ~72 characters, imperative ("Add CLEAR QCS button to manual
  infeed"), naming the model or area touched.
- Then a short body: one bullet per changed model / script project / catalog item, what
  changed and why; test areas run and their result (or "no test run: visual change").
- After the block, list the changed files/folders so the user knows what to select, and
  flag anything that should not go in (scratch files, one-off fixtures, backups).

## Working style that worked well
- One plan file per topic (`development-plans/<Topic>Plan.md`) with Decisions and a Status
  section; move it to `completed/` when closed. Read Status first when resuming.
- Develop and test in a dev/product model; update the main model and catalog only at the
  end of a feature.
- One-off fixtures/scripts go in their own new file, gated (e.g. by a flag file in the
  scratchpad), and the user deletes them afterwards (the MCP cannot delete script files).

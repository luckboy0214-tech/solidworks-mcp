---
name: solidworks-cad-workflow
description: >-
  Universal SOLIDWORKS 3D mechanical design, parametric modeling, DFM (injection molding, 3D printing,
  CNC machining, sheet metal), assembly inspection, and ECAD-MCAD STEP co-design workflow powered by
  solidworks-mcp. Use whenever the user asks to design, model, modify, draft, inspect, or export any
  3D mechanical part or enclosure in SOLIDWORKS, regardless of product type. Enforces progressive
  step-by-step conversational parameter confirmation before building and automated geometry + visual QA.
---

# SOLIDWORKS Universal CAD & DFM Workflow (`solidworks-cad-workflow`)

A project-agnostic mechanical engineering workflow for **any** 3D CAD project in SOLIDWORKS (enclosures, brackets, gears, shafts, jigs, consumer electronics, robotics, industrial parts, or PCB-matched housings) via **`solidworks-mcp`**.

## Core Engineering Rules

1. **Step-by-step conversational confirmation (分步骤边聊边确认)**: Never guess unstated critical dimensions, manufacturing processes, or draft angles, and never dump a long 10-question form all at once. Ask **1–2 focused questions per turn**, carry forward everything the user already stated, and always offer sensible engineering defaults so the user can reply quickly (e.g. "按默认来" or adjust one number).
2. **Design for Manufacturability (DFM) first**: Establish the manufacturing process (injection molding, 3D printing, CNC, sheet metal) **before** building the first sketch — process dictates draft angles, wall thickness, fillet radii, rib-to-wall ratios, and hole tolerances.
3. **Top-down stable feature tree**: Anchor sketches on the 3 principal reference planes (`Front`, `Top`, `Right`) with offsets rather than fragile face references whenever possible. Follow industrial feature order: **Base Solid (with outer draft) → Major Fillets → Cavity/Shell (with inner draft) → Internal Features (partitions, ribs, bosses, snaps) → Cutouts/Sliders → Minor Fillets/Chamfers**.
4. **Dual verification gate**: Never declare a 3D model "done" until BOTH (a) `get_active_model_info` verifies bounding box/volume/feature tree and (b) multi-angle rendered viewport previews are visually inspected to confirm zero unconsumed sketches, clean through-cuts, and proper draft direction.

---

## Phase 0: Environment & Baseline Check

1. Call `solidworks_status` (on `solidworks-mcp` / `solidworks-2025`) to check installation, running process, COM connection, and active document.
2. If SOLIDWORKS is not running, confirm with the user before calling `launch_solidworks` (use `waitSeconds: 40` for cold boot).
3. If the user references an existing project directory, `.SLDPRT`/`.SLDASM`, or an Altium/KiCad `.STEP` board, inspect it first using `list_cad_files`, `open_cad_document`, or `get_active_model_info` so real baseline dimensions are known before asking questions.

---

## Phase 1: Progressive Conversational Parameter Intake (分步骤边聊边确认)

Skip any round whose parameters the user has **already clearly provided**. Limit each turn to **1–2 focused questions** with recommended defaults:

### Round 1 — Task Goal & Coordinate Envelope
Confirm only what is missing:
- **Goal**: New part from scratch / Modify existing part dimensions / Build enclosure around an imported `.STEP` PCB / Inspect assembly / Batch export.
- **Outer Envelope & Key Interfaces**: Target `Length × Width × Height` (or `OD / ID / Height`) in `mm`, and any critical mating features (mounting holes, ports, buttons, clearance gap such as `0.2–0.5 mm`).

### Round 2 — Manufacturing Process & DFM Parameters
Ask how this part will be manufactured (or confirm the default), then confirm the matching process parameters from [references/dfm-manufacturing-rules.md](./references/dfm-manufacturing-rules.md):
- **Injection Molding (注塑成型)**: Confirm parting plane / pull direction, **outer cavity draft** (e.g. `1.0°`), **inner core/rib/boss draft** (e.g. `1.5°`), nominal wall thickness (e.g. `1.8–2.5 mm`), anti-sink rib root ratio (`≤ 60–70%` wall thickness), and any side-slider cutouts.
- **3D Printing (FDM / SLA / SLS)**: Confirm technology, minimum wall thickness (`≥ 1.6–2.0 mm` FDM / `≥ 1.2 mm` SLA), overhang limit (`≤ 45°`), and mating tolerance (`0.25–0.4 mm` FDM / `0.15–0.2 mm` SLA).
- **CNC Machining (机加工)**: Confirm material (Al 6061 / steel / POM), internal pocket corner radius (`R ≥ 1.5–3.0 mm` to match endmill), clamping datum, and thread specs (M2/M3/M4).
- **Sheet Metal (钣金)**: Confirm sheet thickness, inner bend radius, and minimum flange height.

### Round 3 — Safety/Compliance Standards & Deliverables (Only When Applicable)
- **Standards (optional)**: Ask if any certification or environmental constraint applies (e.g. IP54/IP67 lip/gasket groove, UL94 V-0 wall thickness, GB 31241 / IEC 62368-1 thermal isolation & drop-resistant corner radii, ventilation slot limits).
- **Deliverables**: Confirm target output formats (`.SLDPRT`, `.STEP`, `.STL`, `.DXF`, `.PDF`, preview PNGs) and save path.

### Quick Confirmation Blueprint (Before Building)
Before executing complex multi-feature modeling, summarize the agreed **Parameter & Feature Tree Plan** in a compact 5–8 line bullet list and get a quick "OK / 开始建模" from the user.

---

## Phase 2: Parametric Modeling Execution

Choose the right execution tier based on part complexity:

| Complexity | MCP Tool Strategy |
|---|---|
| **Simple block / plate / cylinder / dimension edit** | Use `create_box_part`, `create_cylinder_part`, `list_dimensions`, `set_dimension`, `save_document` directly. |
| **Multi-feature DFM part** (rounded enclosure, drafted cavity, ultrasonic lip, partition walls, anti-sink ribs, screw bosses, port/slider cutouts) | Author a self-contained C# SOLIDWORKS API builder (`.cs`) following [references/sw-api-patterns.md](./references/sw-api-patterns.md) and run it via `run_macro`. |

### Feature Ordering Discipline
1. Clean up or close any superseded temporary test documents if requested by the user (never close unrelated user files).
2. Create **Base Solid** on a principal plane (`Top`/`Front`/`Right`), incorporating **outer outward draft** directly in the base extrusion so parting-line dimensions hit exact nominal specs.
3. Apply **major exterior fillets** (drop-resistant/ergonomic edges) before hollowing.
4. Create **inner cavity** — use `InsertFeatureShell` only when inner and outer draft are identical; when inner core draft differs from outer cavity draft (e.g. `1.5°` inner vs `1.0°` outer), use an offset **drafted extrude-cut** from the parting plane so both angles are exact, followed by an inner floor stress-relief fillet.
5. Add **internal functional features** (mating/ultrasonic lip, thermal/structural partitions, anti-sink ribs in separate non-self-intersecting sketches, solid drafted bosses + separate top-down drafted pilot hole cuts).
6. Add **side/end cutouts** (ports, buttons, vents) from principal planes with `StartOffset` + slider draft (`1.5°` inward along slider insertion direction).
7. Rebuild (`EditRebuild3()`), save `.SLDPRT`, export neutral `.STEP`/`.STL`, and capture 2–3 orthogonal/isometric BMP/PNG previews.

---

## Phase 3: Mandatory Dual Verification Loop (Geometry + Visual QA)

1. **Geometric Verification**:
   - Call `get_active_model_info` (or inspect JSON returned by the C# builder) and verify:
     - Exact 3D bounding box (`X × Y × Z` in `mm`) matches agreed spec;
     - Volume (`cm³`) and estimated part mass (`volume × material density`) are realistic;
     - Every planned feature succeeded with zero null/failed features.
2. **Visual Verification**:
   - Convert exported `.bmp` viewport snapshots to `.png` if needed and inspect them directly using image reading tools across **Isometric + Port/Side Elevation + Top Plan** views.
   - Check explicitly for:
     - Zero leftover unconsumed sketches;
     - Every port/button/vent cutout cleanly pierces the wall in the right direction;
     - Visible outward/inward draft tapers match the pull direction with zero unintended undercuts;
     - No feature collisions between bosses, ribs, and wall cutouts.
3. If **any** geometric or visual defect appears, fix the feature/script, rebuild, and re-inspect before presenting the final model.

---

## Phase 4: Standardized Delivery & ECAD-MCAD Handoff

Present a concise engineering summary containing:
1. **Key Dimensions & DFM Compliance Table** (envelope, wall thickness, draft angles, rib ratio, boss/hole specs, estimated weight).
2. **Clickable links** to saved `.SLDPRT`, `.STEP`, `.STL`, preview screenshots, and modeling script.
3. **Next-step prompt**: Remind the user they can run `评估 → 拔模分析 (Draft Analysis)` in SOLIDWORKS directly, and offer logical follow-ups (matching upper cover, full `.SLDASM` assembly, or ECAD alignment via `altium-pcb-workflow`).

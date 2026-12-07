# Manufacturing & DFM Quick Reference for SOLIDWORKS Modeling

Read this reference during **Phase 1 (Round 2)** and **Phase 2** to pick realistic, manufacturable engineering defaults for any project.

---

## 1. Injection Molding (注塑成型 — PC+ABS / ABS / PC / PA66)

| Parameter | Recommended Range | Engineering Rationale |
|---|---|---|
| **Nominal Wall Thickness** | `1.5 – 2.5 mm` (typical `2.0 mm`) | Uniform wall prevents warpage, sink marks, and short shots; UL94 V-0 fire enclosures typically use `≥ 1.8–2.0 mm`. |
| **Outer Cavity Draft (前模/型腔)** | `0.5° – 1.5°` (smooth `1.0°`; textured `+1.0°` per `0.025 mm` texture depth) | Allows clean release from the female cavity without drag marks. |
| **Inner Core & Internal Features Draft (后模/型芯)** | `1.0° – 2.0°` (typical **`1.5°`**) | Plastic shrinks onto the male core during cooling; steeper draft prevents sticking and ejector pin white marks (顶白). |
| **Side Slider / Lifter Draft (行位/滑块)** | `1.0° – 2.0°` (typical `1.5°` inward along slider entry) | Ensures clean side-action pull for USB ports, buttons, and side windows. |
| **Rib Root Thickness (加强筋根厚)** | `50% – 70%` of nominal wall (e.g. `1.2 – 1.4 mm` on `2.0 mm` wall) | Exceeding `75%` causes cosmetic sink marks (缩水) on the opposite A-surface. |
| **Rib Height** | `≤ 3 ×` nominal wall (or tapered with `1.5°` both sides, tip `≥ 0.8–1.0 mm`) | Prevents gas traps and incomplete filling. |
| **Screw Bosses (螺钉柱)** | `OD ≈ 2.0 – 2.5 ×` screw nominal diameter; blind pilot hole stops `≥ 1.5 mm` above exterior wall | Prevents bottom sink marks; core pin drafts `0.5°–1.5°` wider at top opening. |
| **Internal Corner Fillets** | `R ≥ 0.5 – 1.0 mm` (`0.25 – 0.5 ×` wall) | Reduces stress concentration and improves melt flow. |
| **Ultrasonic / Step-Lap Lip (止口)** | Width `0.8 – 1.2 mm`, Height `1.0 – 1.5 mm`, radial mating clearance `0.10 – 0.15 mm` | Ensures lid alignment, dust sealing, and flame-baffle compliance. |

### Common Self-Tapping Screw Pilot Hole Table (Thermoplastics: ABS / PC+ABS)

| Screw Size | Boss Outer Diameter (`OD`) | Pilot Bore Top (`ID_top`) | Pilot Bore Bottom (`ID_bot`) |
|---|---|---|---|
| **M1.6** | `4.0 – 4.4 mm` | `1.35 mm` | `1.25 mm` |
| **M2.0** | `5.0 – 5.8 mm` | `1.80 – 2.15 mm` | `1.60 – 1.75 mm` |
| **M2.5** | `6.0 – 6.8 mm` | `2.20 – 2.40 mm` | `2.00 – 2.10 mm` |
| **M3.0** | `7.0 – 8.0 mm` | `2.65 – 2.85 mm` | `2.45 – 2.55 mm` |

### Typical Material Densities (for Mass Estimation)
- **ABS**: `1.05 g/cm³`
- **PC+ABS (UL94 V-0)**: `1.18 g/cm³`
- **PC**: `1.20 g/cm³`
- **PA66 + 30% GF**: `1.36 g/cm³`
- **Al 6061-T6**: `2.70 g/cm³`
- **SUS304 Stainless**: `7.93 g/cm³`

---

## 2. 3D Printing (FDM / SLA / SLS)

| Process | Min Wall | Mating Clearance | Overhang Limit | Heat-Set Insert Bore (M2 / M3) |
|---|---|---|---|---|
| **FDM (PLA/PETG/ABS)** | `≥ 1.6 – 2.0 mm` (4 perimeters) | `0.25 – 0.40 mm` | `≤ 45°` (avoid unsupported horizontal bridges >15mm) | M2: `Ø3.2 mm` / M3: `Ø4.2 – 4.5 mm` |
| **SLA (Resin)** | `≥ 1.2 – 1.5 mm` | `0.15 – 0.25 mm` | `≤ 35° – 45°` (add drain holes for hollow cavities) | M2: `Ø3.1 mm` / M3: `Ø4.1 mm` |
| **SLS (PA12 Nylon)** | `≥ 1.0 – 1.2 mm` | `0.20 – 0.30 mm` | Self-supporting (add powder escape holes `≥ Ø3 mm`) | M2: `Ø3.2 mm` / M3: `Ø4.2 mm` |

---

## 3. CNC Machining (3-Axis Milling)

- **Internal vertical pocket corners**: Always add radius `R ≥ 1.5 – 3.0 mm` (`R ≥ 1/3 × pocket depth` ideal) so standard endmills can cut without EDM.
- **Min wall thickness**: Metals `≥ 0.8 – 1.0 mm`, Plastics (POM/Delrin) `≥ 1.5 mm`.
- **Standard tapped hole depth**: `1.5 – 3.0 ×` nominal diameter; avoid deep narrow blind holes (`depth ≤ 4 × diameter`).
- **Clearance holes (ISO medium)**: M2 → `Ø2.4 mm`, M2.5 → `Ø2.9 mm`, M3 → `Ø3.4 mm`, M4 → `Ø4.5 mm`.

---

## 4. Sheet Metal (钣金折弯)

- **Common thicknesses**: SPCC/SGCC/AL5052 `0.8 / 1.0 / 1.2 / 1.5 / 2.0 mm`.
- **Inner bend radius**: `R_in ≥ 1.0 × T` (Aluminum `1.0–1.5 × T`, Steel `0.8–1.0 × T`).
- **Minimum flange length**: `≥ 4 × T + R_in`.
- **Hole-to-bend distance**: `≥ 2.5 × T + R_in` to prevent hole distortion during bending.
- **K-Factor default**: `0.40 – 0.44` for air bending.

# SOLIDWORKS C# Interop Reliable Modeling Patterns

Read this reference when writing a `.cs` script executed via `solidworks-mcp / run_macro`. These battle-tested patterns prevent common SOLIDWORKS 2022–2025 API pitfalls.

---

## 1. Compiler Compatibility (PowerShell 5.1 / .NET Framework 4.x)

- `sw_com.ps1` compiles `.cs` files with Windows `.NET Framework 4.x` `csc.exe` (**C# 5 syntax**).
- **DO NOT** use C# 6+ syntax (`$""` string interpolation, `?.` null-conditional, `is Type x` pattern matching, `=>` expression-bodied members).
- Use classic `string.Format` / `+`, explicit null checks, and `as` casts (`IFeature f = (IFeature)fm.FeatureFillet3(...)`).

---

## 2. Language-Independent Reference Planes & Coordinate Mapping

Always locate standard planes by `RefPlane` feature index (`FirstFeature()` → `GetTypeName2() == "RefPlane"`), which works identically across Chinese (`前视/上视/右视基准面`) and English (`Front/Top/Right Plane`) installs:

| RefPlane Index | Plane | Normal | Sketch X | Sketch Y |
|---:|---|---|---|---|
| `1` | Front (`前视基准面`, `Z = 0`) | `+Z` | `+Model X` | `+Model Y` |
| `2` | Top (`上视基准面`, `Y = 0`) | `+Y` | `+Model X` | `-Model Z` |
| `3` | Right (`右视基准面`, `X = 0`) | `+X` | `-Model Z` | `+Model Y` |

---

## 3. Clean Sketch Creation (Prevent Accidental Auto-Snapping)

Always toggle `AddToDB` and `DisplayWhenAdded` around programmatic sketch creation:

```csharp
sm.InsertSketch(true);
sm.AddToDB = true;
sm.DisplayWhenAdded = false;
// CreateLine / CreateArc / CreateCircleByRadius ...
sm.AddToDB = false;
sm.DisplayWhenAdded = true;
sm.InsertSketch(true);
```

- **Never put intersecting/touching multi-body rib rectangles in a single sketch** — split longitudinal and transverse ribs into separate sketches so every extrusion consumes its sketch cleanly with zero leftover lines.
- **Units**: Always convert `mm → meters` (`* 0.001`) and `deg → radians` (`* Math.PI / 180.0`).

---

## 4. `FeatureExtrusion3` & `FeatureCut4` Direction + Draft Reference

### Boss Extrusion (`FeatureExtrusion3`, 23 params)
- `T0 = 3` (`swStartOffset`), `StartOffset = offset_m`, `FlipStartOffset`:
  - `false` = offset along `+Normal` (e.g. `+Y` on Top Plane)
  - `true` = offset along `-Normal`
- `Dchk1 = true` enables draft, `Dang1 = rad`:
  - `Ddir1 = false` → **Draft INWARD** (solid narrows along extrude direction — use for inner ribs, bosses, lip)
  - `Ddir1 = true` → **Draft OUTWARD** (solid widens along extrude direction — use for outer shell extruding from bottom `Y=0` up to parting line `Y=H`)
- **Parting-line math for outward draft**: To hit exact outer width `W_pl` at height `H` with outward draft `θ`:
  `W_bottom = W_pl - 2 * H * Math.Tan(θ)`.

### Extrude Cut (`FeatureCut4`, 27 params)
- Default cut direction (`Dir = false`) cuts along **`-Normal`**!
  - Top Plane (`+Y` normal): `StartOffset = H, FlipStartOffset = false, Dir = false` cuts **downward (`-Y`)** from `Y = H` to `Y = H - depth`! With `Dchk1 = true, Ddir1 = false`, the cavity tapers **inward** toward the bottom (`1.5°` Core draft).
  - Front Plane (`+Z` normal): to cut the `-Z` end wall from outside (`Z = -72mm`) inward (`+Z`) with slider draft: `StartOffset = 0.072, FlipStartOffset = true, Dir = true, Dchk1 = true, Ddir1 = false`.
  - Right Plane (`+X` normal): to cut the `+X` side wall from outside (`X = +35mm`) inward (`-X`) with slider draft: `StartOffset = 0.035, FlipStartOffset = false, Dir = false, Dchk1 = true, Ddir1 = false`.

---

## 5. Selecting Planar Faces Deterministically (For Fillets / Shell)

Avoid fragile screen-coordinate `SelectByID2` hits. Instead, iterate `((IPartDoc)doc).GetBodies2(0, true)` → `body.GetFaces()` and match `face.Normal` + `face.GetBox()` midpoint + largest `face.GetArea()`, then select via `((IEntity)face).Select4(false, null)`:

- Bottom face (`Y = 0`): `norm[1] ≈ -1.0`, `midY ≈ 0.0` → apply `FeatureFillet3(195, R, ...)` to fillet the entire bottom perimeter loop in one call.
- Inner floor (`Y = floorT`): `norm[1] ≈ +1.0`, `midY ≈ floorT` → apply inner stress-relief fillet `R1.0`.

---

## 6. Exporting Multi-Angle Previews for Visual QA

```csharp
doc.ClearSelection2(true);
doc.EditRebuild3();
doc.ShowNamedView2("*后视", 2); doc.ViewZoomtofit2(); doc.SaveBMP(portsBmp, 1920, 1080);
doc.ShowNamedView2("*上视", 5); doc.ViewZoomtofit2(); doc.SaveBMP(topBmp, 1920, 1080);
doc.ShowNamedView2("*等轴测", 7); doc.ViewZoomtofit2(); doc.SaveBMP(isoBmp, 1920, 1080);
```

View IDs (`swStandardViews_e`): `1=Front`, `2=Back`, `3=Left`, `4=Right`, `5=Top`, `6=Bottom`, `7=Isometric`, `8=Trimetric`.

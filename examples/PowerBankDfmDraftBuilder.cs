using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using SolidWorks.Interop.sldworks;

namespace PowerBankDfmCad
{
    public static class InjectionDraftPowerBankBuilder
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        private static string SelectStandardPlane(IModelDoc2 doc, int planeIndex)
        {
            // 1 = Front (Z=0), 2 = Top (Y=0), 3 = Right (X=0)
            IFeature feat = (IFeature)doc.FirstFeature();
            int refIdx = 0;
            while (feat != null)
            {
                string t = "";
                try { t = feat.GetTypeName2() ?? ""; } catch { }
                if (t == "RefPlane")
                {
                    refIdx++;
                    if (refIdx == planeIndex)
                    {
                        feat.Select2(false, 0);
                        return feat.Name ?? "";
                    }
                }
                feat = (IFeature)feat.GetNextFeature();
            }
            throw new Exception("Reference plane #" + planeIndex + " not found.");
        }

        private static void DrawRoundedRect(ISketchManager sm, double cx, double cy, double w, double h, double r)
        {
            double hx = w * 0.5;
            double hy = h * 0.5;
            if (r > hx - 0.0001) r = hx - 0.0001;
            if (r > hy - 0.0001) r = hy - 0.0001;

            double xL = cx - hx;
            double xR = cx + hx;
            double yB = cy - hy;
            double yT = cy + hy;

            sm.CreateLine(xL + r, yB, 0, xR - r, yB, 0);
            sm.CreateLine(xR, yB + r, 0, xR, yT - r, 0);
            sm.CreateLine(xR - r, yT, 0, xL + r, yT, 0);
            sm.CreateLine(xL, yT - r, 0, xL, yB + r, 0);

            sm.CreateArc(xR - r, yB + r, 0, xR - r, yB, 0, xR, yB + r, 0, (short)1);
            sm.CreateArc(xR - r, yT - r, 0, xR, yT - r, 0, xR - r, yT, 0, (short)1);
            sm.CreateArc(xL + r, yT - r, 0, xL + r, yT, 0, xL, yT - r, 0, (short)1);
            sm.CreateArc(xL + r, yB + r, 0, xL, yB + r, 0, xL + r, yB, 0, (short)1);
        }

        private static void DrawStadiumHorizontal(ISketchManager sm, double cx, double cy, double totalW, double totalH)
        {
            double r = totalH * 0.5;
            double halfFlat = (totalW - totalH) * 0.5;
            if (halfFlat < 0.0002) halfFlat = 0.0002;

            double xL = cx - halfFlat;
            double xR = cx + halfFlat;
            double yB = cy - r;
            double yT = cy + r;

            sm.CreateLine(xL, yB, 0, xR, yB, 0);
            sm.CreateArc(xR, cy, 0, xR, yB, 0, xR, yT, 0, (short)1);
            sm.CreateLine(xR, yT, 0, xL, yT, 0);
            sm.CreateArc(xL, cy, 0, xL, yT, 0, xL, yB, 0, (short)1);
        }

        private static void DrawRect(ISketchManager sm, double x1, double y1, double x2, double y2)
        {
            sm.CreateLine(x1, y1, 0, x2, y1, 0);
            sm.CreateLine(x2, y1, 0, x2, y2, 0);
            sm.CreateLine(x2, y2, 0, x1, y2, 0);
            sm.CreateLine(x1, y2, 0, x1, y1, 0);
        }

        private static IFace2 FindPlanarFaceByNormalY(IPartDoc part, double targetY, double targetNormalY)
        {
            object[] bodies = part.GetBodies2(0, true) as object[];
            if (bodies == null) return null;
            IFace2 best = null;
            double bestArea = -1.0;

            foreach (object bObj in bodies)
            {
                IBody2 body = bObj as IBody2;
                if (body == null) continue;
                object[] faces = body.GetFaces() as object[];
                if (faces == null) continue;
                foreach (object fObj in faces)
                {
                    IFace2 face = fObj as IFace2;
                    if (face == null) continue;
                    double[] norm = face.Normal as double[];
                    if (norm == null || norm.Length < 3) continue;
                    if (Math.Abs(norm[1] - targetNormalY) > 0.05) continue;

                    double[] box = face.GetBox() as double[];
                    if (box == null || box.Length < 6) continue;
                    double midY = 0.5 * (box[1] + box[4]);
                    if (Math.Abs(midY - targetY) < 0.0008)
                    {
                        double area = face.GetArea();
                        if (area > bestArea)
                        {
                            bestArea = area;
                            best = face;
                        }
                    }
                }
            }
            return best;
        }

        private static string GetPartTemplate(ISldWorks sw)
        {
            string tpl = "";
            try { tpl = sw.GetUserPreferenceStringValue(8) ?? ""; } catch { }
            if (!string.IsNullOrWhiteSpace(tpl) && File.Exists(tpl)) return tpl;
            string[] roots = new[]
            {
                @"C:\ProgramData\SOLIDWORKS\SOLIDWORKS 2025\templates",
                @"C:\ProgramData\SOLIDWORKS\SOLIDWORKS 2025\lang\chinese-simplified\Tutorial"
            };
            foreach (var r in roots)
            {
                if (Directory.Exists(r))
                {
                    var files = Directory.GetFiles(r, "*.prtdot", SearchOption.AllDirectories);
                    if (files.Length > 0) return files[0];
                }
            }
            throw new Exception("Part template (.prtdot) not found.");
        }

        public static string Build(ISldWorks sw)
        {
            var log = new List<string>();
            var closedDocs = new List<string>();

            // 0. Close previous power bank / unsaved draft docs cleanly
            try
            {
                object[] openDocs = sw.GetDocuments() as object[];
                if (openDocs != null)
                {
                    foreach (object dObj in openDocs)
                    {
                        IModelDoc2 d = dObj as IModelDoc2;
                        if (d == null) continue;
                        string title = d.GetTitle() ?? "";
                        string path = d.GetPathName() ?? "";
                        bool isPrevious =
                            (string.IsNullOrWhiteSpace(path) && (title.StartsWith("零件") || title.StartsWith("Part")))
                            || title.IndexOf("PowerBank_10000mAh", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isPrevious)
                        {
                            sw.CloseDoc(title);
                            closedDocs.Add(title);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                log.Add("CloseDoc warning: " + ex.Message);
            }

            string tpl = GetPartTemplate(sw);
            IModelDoc2 doc = (IModelDoc2)sw.NewDocument(tpl, 0, 0.0, 0.0);
            if (doc == null) throw new Exception("Failed to create new Part document.");
            IPartDoc part = (IPartDoc)doc;
            ISketchManager sm = doc.SketchManager;
            IFeatureManager fm = doc.FeatureManager;

            // Core DFM Injection Molding Parameters
            const double mm = 0.001;
            double draftOutRad = 1.0 * Math.PI / 180.0; // 向外拔模 1.0° (Cavity / Outer surfaces)
            double draftInRad  = 1.5 * Math.PI / 180.0; // 向内拔模 1.5° (Core / Inner cavity, ribs, bosses, sliders)

            // Nominal envelope AT PARTING LINE (Y = 16.0mm): 68.0mm (W) x 142.0mm (L)
            double W_pl = 68.0 * mm;
            double L_pl = 142.0 * mm;
            double H = 16.0 * mm;
            double R_pl = 8.0 * mm;
            double wallTop = 2.0 * mm; // UL94 V-0 wall thickness at parting line
            double floorT = 2.0 * mm;  // Bottom floor thickness

            // Compute exact bottom sketch size at Y=0 so drafting OUTWARD 1.0° over H=16mm reaches exact W_pl x L_pl at Y=16mm
            double outDeltaPerSide = H * Math.Tan(draftOutRad); // ~0.2793 mm per side
            double W_bot = W_pl - 2.0 * outDeltaPerSide;        // 67.441 mm
            double L_bot = L_pl - 2.0 * outDeltaPerSide;        // 141.441 mm
            double R_bot = R_pl - outDeltaPerSide;              // 7.721 mm

            // =========================================================================
            // F1: Outer Body Extrusion with OUTWARD DRAFT 1.0° (前模型腔向外拔模 1°)
            // =========================================================================
            SelectStandardPlane(doc, 2); // Top Plane (Y=0)
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawRoundedRect(sm, 0, 0, W_bot, L_bot, R_bot);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fBase = fm.FeatureExtrusion3(
                true, false, false,
                0, 0, H, 0.0,
                true, false, true, false,     // Dchk1=true, Ddir1=true (Draft OUTWARD 1.0°)
                draftOutRad, 0.0,
                false, false, false, false,
                true, true, true,
                0, 0.0, false
            );
            if (fBase == null) throw new Exception("F1 Base Body with 1.0 deg outward draft failed.");
            try { fBase.Name = "外轮廓主体_向外拔模1度_142x68x16"; } catch { }
            log.Add("F1 Outer Body (Draft Outward 1.0 deg) OK");

            // =========================================================================
            // F2: Bottom Ergonomic Anti-Drop Fillet (R2.5mm)
            // =========================================================================
            doc.ClearSelection2(true);
            IFace2 bottomFace = FindPlanarFaceByNormalY(part, 0.0, -1.0);
            if (bottomFace != null)
            {
                ((IEntity)bottomFace).Select4(false, null);
                IFeature fFillet = (IFeature)fm.FeatureFillet3(195, 2.5 * mm, 0, 0, 0, 0, 0, null, null, null, null, null, null, null);
                if (fFillet != null)
                {
                    try { fFillet.Name = "底部防跌落圆角_R2.5"; } catch { }
                    log.Add("F2 Bottom Fillet R2.5 OK");
                }
            }

            // =========================================================================
            // F3: Inner Cavity Cut from Parting Line (Y=16 -> 2mm) with INWARD DRAFT 1.5°
            // Gives exact 1.0° outer wall + exact 1.5° inner cavity wall (后模型芯向内拔模 1.5°)
            // =========================================================================
            double cavDepth = H - floorT; // 14.0 mm
            double cavW_top = W_pl - 2.0 * wallTop; // 64.0 mm at Y=16mm
            double cavL_top = L_pl - 2.0 * wallTop; // 138.0 mm at Y=16mm
            double cavR_top = R_pl - wallTop;       // 6.0 mm at Y=16mm

            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2); // Top Plane
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawRoundedRect(sm, 0, 0, cavW_top, cavL_top, cavR_top);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fCavity = fm.FeatureCut4(
                true, false, false, // Dir=false (-Y downward from Y=16mm to Y=2mm)
                0, 0, cavDepth, 0.0,
                true, false, false, false,    // Dchk1=true, Ddir1=false (Draft INWARD 1.5°)
                draftInRad, 0.0,
                false, false, false, false,
                false, true, true, true, true, false,
                3, H, false, false            // StartOffset = +16.0mm
            );
            if (fCavity == null) throw new Exception("F3 Inner Cavity (Draft Inward 1.5 deg) failed.");
            try { fCavity.Name = "内腔掏空_向内拔模1.5度_壁厚2.0"; } catch { }
            log.Add("F3 Inner Cavity (Draft Inward 1.5 deg) OK");

            // F3b: Inner Floor Stress-Relief Fillet (R1.0mm for smooth melt flow & anti-crack)
            doc.ClearSelection2(true);
            IFace2 innerFloor = FindPlanarFaceByNormalY(part, floorT, 1.0);
            if (innerFloor != null)
            {
                ((IEntity)innerFloor).Select4(false, null);
                IFeature fInFil = (IFeature)fm.FeatureFillet3(195, 1.0 * mm, 0, 0, 0, 0, 0, null, null, null, null, null, null, null);
                if (fInFil != null)
                {
                    try { fInFil.Name = "内腔底面应力释放圆角_R1.0"; } catch { }
                    log.Add("F3b Inner Floor Fillet R1.0 OK");
                }
            }

            // =========================================================================
            // F4: Ultrasonic Welding / Fire-Seam Step Lip (1.0 x 1.2mm, Draft Inward 1.5°)
            // =========================================================================
            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawRoundedRect(sm, 0, 0, W_pl - 2.0 * mm, L_pl - 2.0 * mm, R_pl - 1.0 * mm); // 66 x 140 R7
            DrawRoundedRect(sm, 0, 0, W_pl - 4.0 * mm, L_pl - 4.0 * mm, R_pl - 2.0 * mm); // 64 x 138 R6
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fLip = fm.FeatureExtrusion3(
                true, false, false,
                0, 0, 1.2 * mm, 0.0,
                true, false, false, false,    // Dchk1=true, Ddir1=false (Draft INWARD 1.5°)
                draftInRad, 0.0,
                false, false, false, false,
                true, true, true,
                3, H, false
            );
            if (fLip != null)
            {
                try { fLip.Name = "超声波防爆止口_向内拔模1.5度"; } catch { }
                log.Add("F4 Ultrasonic Fire-Seam Lip (Draft Inward 1.5 deg) OK");
            }

            // =========================================================================
            // F5: Battery-PCBA Physical Thermal/Fire Isolation Wall (Draft Inward 1.5°)
            // Root thickness = 2.2mm -> Tip at +13mm = 1.52mm (ideal moldable fire wall)
            // =========================================================================
            double cavHalfW_bot = (cavW_top * 0.5) - cavDepth * Math.Tan(draftInRad); // ~31.63 mm
            double wallSpanX = cavHalfW_bot + 0.6 * mm; // cleanly embeds into drafted side wall

            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawRect(sm, -wallSpanX, 43.9 * mm, -7.0 * mm, 46.1 * mm);
            DrawRect(sm, 7.0 * mm, 43.9 * mm, wallSpanX, 46.1 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fWall = fm.FeatureExtrusion3(
                true, false, false,
                0, 0, 13.0 * mm, 0.0,
                true, false, false, false,    // Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                true, true, true,
                3, floorT, false
            );
            if (fWall != null)
            {
                try { fWall.Name = "电芯PCBA防火隔热筋_向内拔模1.5度"; } catch { }
                log.Add("F5 Fire/Thermal Isolation Partition (Draft Inward 1.5 deg) OK");
            }

            // F5b: Wire/NTC Routing Dam (Draft Inward 1.5°)
            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawRect(sm, -7.4 * mm, 43.9 * mm, 7.4 * mm, 46.1 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fDam = fm.FeatureExtrusion3(
                true, false, false,
                0, 0, 5.0 * mm, 0.0,
                true, false, false, false,    // Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                true, true, true,
                3, floorT, false
            );
            if (fDam != null)
            {
                try { fDam.Name = "NTC过线挡墙_向内拔模1.5度"; } catch { }
                log.Add("F5b Wire/NTC Dam (Draft Inward 1.5 deg) OK");
            }

            // =========================================================================
            // F6: Anti-Crush Floor Ribs (Root=1.4mm = 70% wall anti-sink, Draft Inward 1.5°)
            // =========================================================================
            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawRect(sm, -16.7 * mm, -55.0 * mm, -15.3 * mm, 38.0 * mm);
            DrawRect(sm, 15.3 * mm, -55.0 * mm, 16.7 * mm, 38.0 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fRibLong = fm.FeatureExtrusion3(
                true, false, false,
                0, 0, 1.2 * mm, 0.0,
                true, false, false, false,    // Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                true, true, true,
                3, floorT, false
            );
            if (fRibLong != null)
            {
                try { fRibLong.Name = "电池仓纵向防挤压筋_向内拔模1.5度"; } catch { }
                log.Add("F6a Longitudinal Floor Ribs (Draft Inward 1.5 deg, anti-sink 1.4mm) OK");
            }

            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawRect(sm, -27.5 * mm, -23.7 * mm, 27.5 * mm, -22.3 * mm);
            DrawRect(sm, -27.5 * mm, 10.3 * mm, 27.5 * mm, 11.7 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fRibTrans = fm.FeatureExtrusion3(
                true, false, false,
                0, 0, 1.2 * mm, 0.0,
                true, false, false, false,    // Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                true, true, true,
                3, floorT, false
            );
            if (fRibTrans != null)
            {
                try { fRibTrans.Name = "电池仓横向加强筋_向内拔模1.5度"; } catch { }
                log.Add("F6b Transverse Floor Ribs (Draft Inward 1.5 deg, anti-sink 1.4mm) OK");
            }

            // =========================================================================
            // F7A: 2x PCBA Standoff Bosses (OD_base=5.4mm, H=8.0mm, Draft Inward 1.5°)
            //      + M2 Blind Pilot Holes from Top (ID_top=2.1mm, Depth=6.5mm, Draft Inward 1.5°)
            // =========================================================================
            double[,] pcbaBosses = new double[,] { { -24.5 * mm, 60.5 * mm }, { 24.5 * mm, 60.5 * mm } };

            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            for (int i = 0; i < 2; i++) sm.CreateCircleByRadius(pcbaBosses[i, 0], pcbaBosses[i, 1], 0, 2.7 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fPcbaBoss = fm.FeatureExtrusion3(
                true, false, false,
                0, 0, 8.0 * mm, 0.0,
                true, false, false, false,    // Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                true, true, true,
                3, floorT, false
            );
            if (fPcbaBoss != null)
            {
                try { fPcbaBoss.Name = "PCBA支撑柱_向内拔模1.5度"; } catch { }
                log.Add("F7a PCBA Standoff Bosses (Draft Inward 1.5 deg) OK");
            }

            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            for (int i = 0; i < 2; i++) sm.CreateCircleByRadius(pcbaBosses[i, 0], pcbaBosses[i, 1], 0, 1.05 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fPcbaHoles = fm.FeatureCut4(
                true, false, false, // downward -Y from Y=10mm
                0, 0, 6.5 * mm, 0.0,
                true, false, false, false,    // Core pin Draft INWARD 1.5° (wider at top!)
                draftInRad, 0.0,
                false, false, false, false,
                false, true, true, true, true, false,
                3, floorT + 8.0 * mm, false, false
            );
            if (fPcbaHoles != null)
            {
                try { fPcbaHoles.Name = "PCBA螺钉盲孔_M2_拔模1.5度"; } catch { }
                log.Add("F7a-hole PCBA M2 Pilot Holes (Draft Inward 1.5 deg) OK");
            }

            // =========================================================================
            // F7B: 2x Lower Case Closure Bosses (OD_base=5.8mm, H=13.5mm, Draft Inward 1.5°)
            //      + M2 Blind Pilot Holes from Top (ID_top=2.15mm, Depth=10.0mm, Draft Inward 1.5°)
            // =========================================================================
            double[,] caseBosses = new double[,] { { -24.8 * mm, -61.5 * mm }, { 24.8 * mm, -61.5 * mm } };

            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            for (int i = 0; i < 2; i++) sm.CreateCircleByRadius(caseBosses[i, 0], caseBosses[i, 1], 0, 2.9 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fCaseBoss = fm.FeatureExtrusion3(
                true, false, false,
                0, 0, 13.5 * mm, 0.0,
                true, false, false, false,    // Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                true, true, true,
                3, floorT, false
            );
            if (fCaseBoss != null)
            {
                try { fCaseBoss.Name = "下壳合盖螺钉柱_向内拔模1.5度"; } catch { }
                log.Add("F7b Lower Case Bosses (Draft Inward 1.5 deg) OK");
            }

            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 2);
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            for (int i = 0; i < 2; i++) sm.CreateCircleByRadius(caseBosses[i, 0], caseBosses[i, 1], 0, 1.075 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fCaseHoles = fm.FeatureCut4(
                true, false, false, // downward -Y from Y=15.5mm
                0, 0, 10.0 * mm, 0.0,
                true, false, false, false,    // Core pin Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                false, true, true, true, true, false,
                3, floorT + 13.5 * mm, false, false
            );
            if (fCaseHoles != null)
            {
                try { fCaseHoles.Name = "下壳合盖盲孔_M2_拔模1.5度"; } catch { }
                log.Add("F7b-hole Lower Case M2 Pilot Holes (Draft Inward 1.5 deg) OK");
            }

            // =========================================================================
            // F8: Top End-Wall Slider Cutouts (USB-C + USB-A + 4x LED, Slider Draft Inward 1.5°)
            // Slider enters from Z=-72mm inward toward +Z (Dir=true), tapering inward 1.5°!
            // =========================================================================
            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 1); // Front Plane (Z=0)
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawStadiumHorizontal(sm, -8.0 * mm, 10.5 * mm, 9.4 * mm, 3.6 * mm);
            DrawRoundedRect(sm, 13.0 * mm, 10.5 * mm, 14.5 * mm, 6.8 * mm, 0.8 * mm);
            double[] ledXs = new[] { -25.0, -22.2, -19.4, -16.6 };
            foreach (double lx in ledXs) sm.CreateCircleByRadius(lx * mm, 10.5 * mm, 0, 0.8 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fPorts = fm.FeatureCut4(
                true, false, true,  // Dir=true (+Z inward from outer wall Z=-72mm -> -67mm)
                0, 0, 5.0 * mm, 0.0,
                true, false, false, false,    // Slider Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                false, true, true, true, true, false,
                3, 72.0 * mm, true, false     // StartOffset = -72.0mm
            );
            if (fPorts != null)
            {
                try { fPorts.Name = "行位端口开孔_USBC_USBA_4LED_拔模1.5度"; } catch { }
                log.Add("F8 Slider Port & LED Cutouts (Draft Inward 1.5 deg) OK");
            }

            // =========================================================================
            // F9: Side Power Button Slider Cutout (9.0 x 3.2mm, Slider Draft Inward 1.5°)
            // Slider enters from X=+35mm inward toward -X (Dir=false), tapering inward 1.5°!
            // =========================================================================
            doc.ClearSelection2(true);
            SelectStandardPlane(doc, 3); // Right Plane (X=0)
            sm.InsertSketch(true);
            sm.AddToDB = true;
            sm.DisplayWhenAdded = false;
            DrawStadiumHorizontal(sm, 56.0 * mm, 10.5 * mm, 9.0 * mm, 3.2 * mm);
            sm.AddToDB = false;
            sm.DisplayWhenAdded = true;
            sm.InsertSketch(true);

            IFeature fBtn = fm.FeatureCut4(
                true, false, false, // Dir=false (-X inward from outer wall X=+35mm -> +30mm)
                0, 0, 5.0 * mm, 0.0,
                true, false, false, false,    // Slider Draft INWARD 1.5°
                draftInRad, 0.0,
                false, false, false, false,
                false, true, true, true, true, false,
                3, 35.0 * mm, false, false    // StartOffset = +35.0mm
            );
            if (fBtn != null)
            {
                try { fBtn.Name = "行位侧键开孔_9.0x3.2_拔模1.5度"; } catch { }
                log.Add("F9 Slider Power Button Cutout (Draft Inward 1.5 deg) OK");
            }

            // =========================================================================
            // Rebuild, Save .SLDPRT, Export .STEP & 3-Angle High-Res Previews
            // =========================================================================
            doc.ClearSelection2(true);
            doc.EditRebuild3();

            string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SOLIDWORKS-MCP-Output");
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

            string sldprtPath = Path.Combine(outDir, "PowerBank_10000mAh_SafetyEnclosure_DFM_Draft.SLDPRT");
            string stepPath = Path.Combine(outDir, "PowerBank_10000mAh_SafetyEnclosure_DFM_Draft.STEP");
            string bmpIsoPath = Path.Combine(outDir, "PowerBank_DFM_iso.bmp");
            string bmpPortsPath = Path.Combine(outDir, "PowerBank_DFM_ports.bmp");
            string bmpTopPath = Path.Combine(outDir, "PowerBank_DFM_top.bmp");

            int errs = 0, warns = 0;
            bool savedPrt = doc.Extension.SaveAs3(sldprtPath, 0, 1, null, null, ref errs, ref warns);
            bool savedStep = doc.Extension.SaveAs3(stepPath, 0, 1, null, null, ref errs, ref warns);

            try { doc.ShowNamedView2("*后视", 2); doc.ViewZoomtofit2(); } catch { }
            bool savedPorts = doc.SaveBMP(bmpPortsPath, 1920, 1080);

            try { doc.ShowNamedView2("*上视", 5); doc.ViewZoomtofit2(); } catch { }
            bool savedTop = doc.SaveBMP(bmpTopPath, 1920, 1080);

            try { doc.ShowNamedView2("*等轴测", 7); doc.ViewZoomtofit2(); } catch { }
            bool savedIso = doc.SaveBMP(bmpIsoPath, 1920, 1080);

            double[] box = part.GetPartBox(true) as double[];
            IMassProperty mp = (IMassProperty)doc.Extension.CreateMassProperty();

            return Json.Serialize(new Dictionary<string, object>
            {
                { "ok", true },
                { "closedPreviousDocs", closedDocs },
                { "title", doc.GetTitle() ?? "" },
                { "draftSpec", new Dictionary<string, object>
                    {
                        { "outerCavityDraft_deg", 1.0 },
                        { "innerCoreAndFeaturesDraft_deg", 1.5 },
                        { "bottomWidth_mm", Math.Round(W_bot * 1000.0, 3) },
                        { "partingLineWidth_mm", Math.Round(W_pl * 1000.0, 3) },
                        { "bottomLength_mm", Math.Round(L_bot * 1000.0, 3) },
                        { "partingLineLength_mm", Math.Round(L_pl * 1000.0, 3) },
                        { "wallThicknessTop_mm", 2.0 },
                        { "wallThicknessNearBottom_mm", Math.Round((wallTop + cavDepth * (Math.Tan(draftInRad) - Math.Tan(draftOutRad))) * 1000.0, 3) }
                    }
                },
                { "sldprtPath", savedPrt ? sldprtPath : "" },
                { "stepPath", savedStep ? stepPath : "" },
                { "previews", new Dictionary<string, object>
                    {
                        { "iso", savedIso ? bmpIsoPath : "" },
                        { "ports", savedPorts ? bmpPortsPath : "" },
                        { "top", savedTop ? bmpTopPath : "" }
                    }
                },
                { "boundingBox_mm", box != null && box.Length >= 6 ? new Dictionary<string, object>
                    {
                        { "sizeX_width_mm", Math.Round((box[3] - box[0]) * 1000.0, 2) },
                        { "sizeY_height_mm", Math.Round((box[4] - box[1]) * 1000.0, 2) },
                        { "sizeZ_length_mm", Math.Round((box[5] - box[2]) * 1000.0, 2) }
                    } : null },
                { "volume_cm3", mp != null ? Math.Round(mp.Volume * 1e6, 2) : 0 },
                { "surfaceArea_cm2", mp != null ? Math.Round(mp.SurfaceArea * 1e4, 2) : 0 },
                { "steps", log }
            });
        }
    }
}

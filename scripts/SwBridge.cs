using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using SolidWorks.Interop.sldworks;

namespace SwMcpBridge
{
    public static class Bridge
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };

        private static string GetDocTypeName(int docType)
        {
            switch (docType)
            {
                case 1: return "PART";
                case 2: return "ASSEMBLY";
                case 3: return "DRAWING";
                default: return "NONE";
            }
        }

        public static ISldWorks GetActiveApp(bool autoCreate)
        {
            return GetApp(autoCreate);
        }

        private static ISldWorks GetApp(bool autoCreate)
        {
            string[] progIds = new[] { "SldWorks.Application.33", "SldWorks.Application" };
            foreach (var pid in progIds)
            {
                try
                {
                    object obj = Marshal.GetActiveObject(pid);
                    if (obj != null) return (ISldWorks)obj;
                }
                catch { }
            }

            if (autoCreate)
            {
                foreach (var pid in progIds)
                {
                    try
                    {
                        Type t = Type.GetTypeFromProgID(pid);
                        if (t != null)
                        {
                            ISldWorks app = (ISldWorks)Activator.CreateInstance(t);
                            if (app != null)
                            {
                                app.Visible = true;
                                return app;
                            }
                        }
                    }
                    catch { }
                }
            }
            return null;
        }

        private static string GetDefaultTemplate(ISldWorks sw, string kind, string swBaseDir)
        {
            int prefId = 8; // swDefaultTemplatePart
            string ext = "*.prtdot";
            string k = (kind ?? "PART").ToUpperInvariant();
            if (k == "ASSEMBLY") { prefId = 9; ext = "*.asmdot"; }
            else if (k == "DRAWING") { prefId = 10; ext = "*.drwdot"; }

            string tpl = "";
            try { tpl = sw.GetUserPreferenceStringValue(prefId) ?? ""; } catch { }
            if (!string.IsNullOrWhiteSpace(tpl) && File.Exists(tpl)) return tpl;

            string[] roots = new[]
            {
                @"C:\ProgramData\SOLIDWORKS\SOLIDWORKS 2025\templates",
                @"C:\ProgramData\SOLIDWORKS\SOLIDWORKS 2025\lang\chinese-simplified\Tutorial",
                @"C:\ProgramData\SOLIDWORKS\SOLIDWORKS 2025\lang\english\Tutorial",
                Path.Combine(swBaseDir ?? "", @"lang\chinese-simplified\Tutorial"),
                Path.Combine(swBaseDir ?? "", @"lang\english\Tutorial")
            };

            foreach (var root in roots)
            {
                if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
                {
                    try
                    {
                        var files = Directory.GetFiles(root, ext, SearchOption.AllDirectories);
                        if (files.Length > 0) return files[0];
                    }
                    catch { }
                }
            }
            return tpl;
        }

        private static string SelectStandardPlane(IModelDoc2 doc, string planeKey)
        {
            int targetIdx = 1;
            string p = (planeKey ?? "top").ToLowerInvariant();
            if (p == "front") targetIdx = 1;
            else if (p == "top") targetIdx = 2;
            else if (p == "right") targetIdx = 3;

            IFeature feat = (IFeature)doc.FirstFeature();
            int refIdx = 0;
            while (feat != null)
            {
                string tName = "";
                try { tName = feat.GetTypeName2() ?? ""; } catch { }
                if (tName == "RefPlane")
                {
                    refIdx++;
                    if (refIdx == targetIdx)
                    {
                        feat.Select2(false, 0);
                        return feat.Name ?? "";
                    }
                }
                feat = (IFeature)feat.GetNextFeature();
            }

            string[] fallbacks = targetIdx == 1
                ? new[] { "Front Plane", "前视基准面", "Front" }
                : targetIdx == 2
                    ? new[] { "Top Plane", "上视基准面", "Top" }
                    : new[] { "Right Plane", "右视基准面", "Right" };

            foreach (var name in fallbacks)
            {
                if (doc.Extension.SelectByID2(name, "PLANE", 0, 0, 0, false, 0, null, 0))
                    return name;
            }
            throw new Exception("Could not find standard reference plane: " + planeKey);
        }

        private static string Str(Dictionary<string, object> d, string key, string def = "")
        {
            if (d != null && d.ContainsKey(key) && d[key] != null) return Convert.ToString(d[key]);
            return def;
        }

        private static double Dbl(Dictionary<string, object> d, string key, double def = 0.0)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null) return Convert.ToDouble(d[key]);
            return def;
        }

        private static int Int(Dictionary<string, object> d, string key, int def = 0)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null) return Convert.ToInt32(d[key]);
            return def;
        }

        private static bool Bool(Dictionary<string, object> d, string key, bool def = false)
        {
            if (d != null && d.ContainsKey(key) && d[key] != null) return Convert.ToBoolean(d[key]);
            return def;
        }

        public static string Execute(string reqJson, string swBaseDir)
        {
            try
            {
                var req = Json.Deserialize<Dictionary<string, object>>(reqJson) ?? new Dictionary<string, object>();
                string action = Str(req, "action").ToUpperInvariant();

                switch (action)
                {
                    case "STATUS":
                    {
                        ISldWorks sw = GetApp(false);
                        bool connected = sw != null;
                        string rev = "";
                        int docCount = 0;
                        string activeTitle = "";
                        string activePath = "";
                        string activeType = "NONE";
                        string partTpl = "";
                        string asmTpl = "";

                        if (connected)
                        {
                            try { rev = sw.RevisionNumber() ?? ""; } catch { }
                            try { docCount = sw.GetDocumentCount(); } catch { }
                            try { partTpl = sw.GetUserPreferenceStringValue(8) ?? ""; } catch { }
                            try { asmTpl = sw.GetUserPreferenceStringValue(9) ?? ""; } catch { }
                            try
                            {
                                IModelDoc2 doc = (IModelDoc2)sw.ActiveDoc;
                                if (doc != null)
                                {
                                    activeTitle = doc.GetTitle() ?? "";
                                    activePath = doc.GetPathName() ?? "";
                                    activeType = GetDocTypeName(doc.GetType());
                                }
                            }
                            catch { }
                        }

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "interopMode", "CSharp-EarlyBound" },
                            { "comConnected", connected },
                            { "revision", rev },
                            { "docCount", docCount },
                            { "activeDoc", new Dictionary<string, object> { { "title", activeTitle }, { "path", activePath }, { "type", activeType } } },
                            { "templates", new Dictionary<string, object> { { "part", partTpl }, { "assembly", asmTpl } } }
                        });
                    }

                    case "OPEN_DOC":
                    {
                        string filePath = Str(req, "filePath");
                        if (!File.Exists(filePath)) throw new Exception("File does not exist: " + filePath);
                        ISldWorks sw = GetApp(Bool(req, "autoStart", false));
                        if (sw == null) throw new Exception("SOLIDWORKS is not running. Call launch_solidworks first.");

                        string ext = Path.GetExtension(filePath).ToLowerInvariant();
                        IModelDoc2 doc = null;
                        int errs = 0, warns = 0;

                        if (ext == ".sldprt" || ext == ".sldasm" || ext == ".slddrw")
                        {
                            int docType = ext == ".sldprt" ? 1 : (ext == ".sldasm" ? 2 : 3);
                            int opts = Bool(req, "readOnly", false) ? 2 : 1;
                            doc = (IModelDoc2)sw.OpenDoc6(filePath, docType, opts, "", ref errs, ref warns);
                        }
                        else if (ext == ".step" || ext == ".stp" || ext == ".iges" || ext == ".igs" || ext == ".x_t" || ext == ".x_b" || ext == ".sat" || ext == ".stl")
                        {
                            object importData = null;
                            try { importData = sw.GetImportFileData(filePath); } catch { }
                            doc = (IModelDoc2)sw.LoadFile4(filePath, "r", importData, ref errs);
                        }
                        else
                        {
                            throw new Exception("Unsupported file extension: " + ext);
                        }

                        if (doc == null) throw new Exception("SOLIDWORKS failed to open '" + filePath + "' (err=" + errs + ", warn=" + warns + ")");
                        int actErr = 0;
                        try { sw.ActivateDoc3(doc.GetTitle(), false, 2, ref actErr); } catch { }

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "title", doc.GetTitle() ?? "" },
                            { "path", doc.GetPathName() ?? "" },
                            { "type", GetDocTypeName(doc.GetType()) },
                            { "errorCode", errs },
                            { "warningCode", warns }
                        });
                    }

                    case "NEW_DOCUMENT":
                    {
                        string kind = Str(req, "docType", "PART").ToUpperInvariant();
                        ISldWorks sw = GetApp(Bool(req, "autoStart", false));
                        if (sw == null) throw new Exception("SOLIDWORKS is not running. Call launch_solidworks first.");
                        string tpl = Str(req, "templatePath");
                        if (string.IsNullOrWhiteSpace(tpl)) tpl = GetDefaultTemplate(sw, kind, swBaseDir);
                        if (string.IsNullOrWhiteSpace(tpl) || !File.Exists(tpl))
                            throw new Exception("Default SOLIDWORKS template for " + kind + " not found.");

                        IModelDoc2 doc = (IModelDoc2)sw.NewDocument(tpl, 0, 0.0, 0.0);
                        if (doc == null) throw new Exception("Failed to create new " + kind + " using template: " + tpl);

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "title", doc.GetTitle() ?? "" },
                            { "type", GetDocTypeName(doc.GetType()) },
                            { "template", tpl }
                        });
                    }

                    case "GET_MODEL_INFO":
                    {
                        ISldWorks sw = GetApp(false);
                        if (sw == null) throw new Exception("SOLIDWORKS is not running.");
                        IModelDoc2 doc = (IModelDoc2)sw.ActiveDoc;
                        if (doc == null) throw new Exception("No active document open in SOLIDWORKS.");

                        int docTypeInt = doc.GetType();
                        var configs = new List<string>();
                        try
                        {
                            object cfgObj = doc.GetConfigurationNames();
                            object[] arr = cfgObj as object[];
                            string[] sarr = cfgObj as string[];
                            if (arr != null)
                                foreach (var o in arr) if (o != null) configs.Add(o.ToString());
                            else if (sarr != null)
                                configs.AddRange(sarr);
                        }
                        catch { }

                        string activeCfg = "";
                        try
                        {
                            if (doc.ConfigurationManager != null && doc.ConfigurationManager.ActiveConfiguration != null)
                                activeCfg = doc.ConfigurationManager.ActiveConfiguration.Name ?? "";
                        }
                        catch { }

                        Dictionary<string, object> bbox = null;
                        try
                        {
                            double[] box = null;
                            if (docTypeInt == 1) box = (double[])((IPartDoc)doc).GetPartBox(true);
                            else if (docTypeInt == 2) box = (double[])((IAssemblyDoc)doc).GetBox(0);
                            if (box != null && box.Length >= 6)
                            {
                                bbox = new Dictionary<string, object>
                                {
                                    { "minX_mm", Math.Round(box[0] * 1000.0, 3) },
                                    { "minY_mm", Math.Round(box[1] * 1000.0, 3) },
                                    { "minZ_mm", Math.Round(box[2] * 1000.0, 3) },
                                    { "maxX_mm", Math.Round(box[3] * 1000.0, 3) },
                                    { "maxY_mm", Math.Round(box[4] * 1000.0, 3) },
                                    { "maxZ_mm", Math.Round(box[5] * 1000.0, 3) },
                                    { "sizeX_mm", Math.Round((box[3] - box[0]) * 1000.0, 3) },
                                    { "sizeY_mm", Math.Round((box[4] - box[1]) * 1000.0, 3) },
                                    { "sizeZ_mm", Math.Round((box[5] - box[2]) * 1000.0, 3) }
                                };
                            }
                        }
                        catch { }

                        Dictionary<string, object> massProps = null;
                        if (docTypeInt == 1 || docTypeInt == 2)
                        {
                            try
                            {
                                IMassProperty mp = (IMassProperty)doc.Extension.CreateMassProperty();
                                if (mp != null)
                                {
                                    double[] com = mp.CenterOfMass as double[];
                                    massProps = new Dictionary<string, object>
                                    {
                                        { "mass_kg", Math.Round(mp.Mass, 6) },
                                        { "volume_cm3", Math.Round(mp.Volume * 1e6, 4) },
                                        { "surfaceArea_cm2", Math.Round(mp.SurfaceArea * 1e4, 4) },
                                        { "centerOfMass_mm", com != null && com.Length >= 3
                                            ? new[] { Math.Round(com[0] * 1000.0, 3), Math.Round(com[1] * 1000.0, 3), Math.Round(com[2] * 1000.0, 3) }
                                            : null }
                                    };
                                }
                            }
                            catch { }
                        }

                        int maxFeat = Int(req, "maxFeatures", 100);
                        var features = new List<Dictionary<string, object>>();
                        IFeature feat = (IFeature)doc.FirstFeature();
                        while (feat != null && features.Count < maxFeat)
                        {
                            string tName = "";
                            bool sup = false;
                            try { tName = feat.GetTypeName2() ?? ""; } catch { }
                            try { sup = feat.IsSuppressed(); } catch { }
                            features.Add(new Dictionary<string, object>
                            {
                                { "name", feat.Name ?? "" },
                                { "typeName", tName },
                                { "suppressed", sup }
                            });
                            feat = (IFeature)feat.GetNextFeature();
                        }

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "title", doc.GetTitle() ?? "" },
                            { "path", doc.GetPathName() ?? "" },
                            { "type", GetDocTypeName(docTypeInt) },
                            { "activeConfiguration", activeCfg },
                            { "configurations", configs },
                            { "boundingBox", bbox },
                            { "massProperties", massProps },
                            { "featureCount", features.Count },
                            { "features", features }
                        });
                    }

                    case "LIST_DIMENSIONS":
                    {
                        ISldWorks sw = GetApp(false);
                        if (sw == null) throw new Exception("SOLIDWORKS is not running.");
                        IModelDoc2 doc = (IModelDoc2)sw.ActiveDoc;
                        if (doc == null) throw new Exception("No active document open in SOLIDWORKS.");

                        var dims = new List<Dictionary<string, object>>();
                        var seen = new HashSet<string>();
                        IFeature feat = (IFeature)doc.FirstFeature();
                        while (feat != null)
                        {
                            string featName = feat.Name ?? "";
                            IDisplayDimension dd = null;
                            try { dd = (IDisplayDimension)feat.GetFirstDisplayDimension(); } catch { }
                            while (dd != null)
                            {
                                try
                                {
                                    IDimension d = (IDimension)dd.GetDimension2(0);
                                    if (d != null)
                                    {
                                        string fullName = d.FullName ?? "";
                                        if (!seen.Contains(fullName))
                                        {
                                            seen.Add(fullName);
                                            double sysVal = d.SystemValue;
                                            bool isAng = dd.Type2 == 1;
                                            double val = isAng ? Math.Round(sysVal * 180.0 / Math.PI, 4) : Math.Round(sysVal * 1000.0, 4);
                                            dims.Add(new Dictionary<string, object>
                                            {
                                                { "fullName", fullName },
                                                { "name", d.Name ?? "" },
                                                { "featureName", featName },
                                                { "value", val },
                                                { "unit", isAng ? "deg" : "mm" },
                                                { "systemValue", sysVal }
                                            });
                                        }
                                    }
                                }
                                catch { }
                                try { dd = (IDisplayDimension)feat.GetNextDisplayDimension(dd); } catch { dd = null; }
                            }
                            feat = (IFeature)feat.GetNextFeature();
                        }

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "docTitle", doc.GetTitle() ?? "" },
                            { "count", dims.Count },
                            { "dimensions", dims }
                        });
                    }

                    case "SET_DIMENSION":
                    {
                        ISldWorks sw = GetApp(false);
                        if (sw == null) throw new Exception("SOLIDWORKS is not running.");
                        IModelDoc2 doc = (IModelDoc2)sw.ActiveDoc;
                        if (doc == null) throw new Exception("No active document open in SOLIDWORKS.");

                        string dimName = Str(req, "dimensionName");
                        double val = Dbl(req, "value");
                        string unit = Str(req, "unit", "mm").ToLowerInvariant();

                        IDimension d = (IDimension)doc.Parameter(dimName);
                        if (d == null) throw new Exception("Dimension '" + dimName + "' not found. Call list_dimensions first.");

                        double oldSys = d.SystemValue;
                        double newSys = unit == "m" ? val : unit == "deg" ? val * Math.PI / 180.0 : unit == "rad" ? val : val / 1000.0;
                        d.SystemValue = newSys;
                        bool rebuilt = doc.EditRebuild3();

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "dimensionName", dimName },
                            { "unit", unit },
                            { "value", val },
                            { "oldSystemVal", oldSys },
                            { "newSystemVal", newSys },
                            { "rebuilt", rebuilt }
                        });
                    }

                    case "CREATE_BOX_PART":
                    {
                        ISldWorks sw = GetApp(Bool(req, "autoStart", false));
                        if (sw == null) throw new Exception("SOLIDWORKS is not running. Call launch_solidworks first.");

                        double w_mm = Dbl(req, "width_mm");
                        double h_mm = Dbl(req, "height_mm");
                        double d_mm = Dbl(req, "depth_mm");
                        string planeKey = Str(req, "plane", "top");
                        string savePath = Str(req, "savePath");

                        string tpl = GetDefaultTemplate(sw, "PART", swBaseDir);
                        if (string.IsNullOrWhiteSpace(tpl) || !File.Exists(tpl))
                            throw new Exception("Default Part template (.prtdot) not found.");

                        IModelDoc2 doc = (IModelDoc2)sw.NewDocument(tpl, 0, 0.0, 0.0);
                        if (doc == null) throw new Exception("Failed to create new Part document.");

                        string planeName = SelectStandardPlane(doc, planeKey);
                        ISketchManager sm = doc.SketchManager;
                        sm.InsertSketch(true);
                        sm.CreateCenterRectangle(0.0, 0.0, 0.0, (w_mm / 1000.0) / 2.0, (h_mm / 1000.0) / 2.0, 0.0);
                        sm.InsertSketch(true);

                        IFeatureManager fm = doc.FeatureManager;
                        IFeature extrude = fm.FeatureExtrusion2(
                            true, false, false,
                            0, 0, d_mm / 1000.0, 0.0,
                            false, false, false, false,
                            0.0, 0.0, false, false, false, false,
                            true, true, true,
                            0, 0.0, false
                        );
                        if (extrude == null) throw new Exception("FeatureExtrusion2 returned null while creating box extrusion.");

                        doc.EditRebuild3();
                        try { doc.ViewZoomtofit2(); } catch { }

                        string savedTo = "";
                        if (!string.IsNullOrWhiteSpace(savePath))
                        {
                            string dir = Path.GetDirectoryName(savePath);
                            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                            int errs = 0, warns = 0;
                            if (doc.Extension.SaveAs3(savePath, 0, 1, null, null, ref errs, ref warns))
                                savedTo = savePath;
                        }

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "title", doc.GetTitle() ?? "" },
                            { "template", tpl },
                            { "planeUsed", planeName },
                            { "dimensions", new Dictionary<string, object> { { "width_mm", w_mm }, { "height_mm", h_mm }, { "depth_mm", d_mm } } },
                            { "featureName", extrude.Name ?? "" },
                            { "savedPath", savedTo }
                        });
                    }

                    case "CREATE_CYLINDER_PART":
                    {
                        ISldWorks sw = GetApp(Bool(req, "autoStart", false));
                        if (sw == null) throw new Exception("SOLIDWORKS is not running. Call launch_solidworks first.");

                        double od_mm = Dbl(req, "outer_diameter_mm");
                        double id_mm = Dbl(req, "inner_diameter_mm", 0.0);
                        double h_mm = Dbl(req, "height_mm");
                        string planeKey = Str(req, "plane", "top");
                        string savePath = Str(req, "savePath");

                        string tpl = GetDefaultTemplate(sw, "PART", swBaseDir);
                        if (string.IsNullOrWhiteSpace(tpl) || !File.Exists(tpl))
                            throw new Exception("Default Part template (.prtdot) not found.");

                        IModelDoc2 doc = (IModelDoc2)sw.NewDocument(tpl, 0, 0.0, 0.0);
                        if (doc == null) throw new Exception("Failed to create new Part document.");

                        string planeName = SelectStandardPlane(doc, planeKey);
                        ISketchManager sm = doc.SketchManager;
                        sm.InsertSketch(true);
                        double outerR = (od_mm / 2.0) / 1000.0;
                        double innerR = (id_mm / 2.0) / 1000.0;
                        sm.CreateCircleByRadius(0.0, 0.0, 0.0, outerR);
                        if (innerR > 0.0 && innerR < outerR)
                            sm.CreateCircleByRadius(0.0, 0.0, 0.0, innerR);
                        sm.InsertSketch(true);

                        IFeatureManager fm = doc.FeatureManager;
                        IFeature extrude = fm.FeatureExtrusion2(
                            true, false, false,
                            0, 0, h_mm / 1000.0, 0.0,
                            false, false, false, false,
                            0.0, 0.0, false, false, false, false,
                            true, true, true,
                            0, 0.0, false
                        );
                        if (extrude == null) throw new Exception("FeatureExtrusion2 returned null while creating cylinder extrusion.");

                        doc.EditRebuild3();
                        try { doc.ViewZoomtofit2(); } catch { }

                        string savedTo = "";
                        if (!string.IsNullOrWhiteSpace(savePath))
                        {
                            string dir = Path.GetDirectoryName(savePath);
                            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                            int errs = 0, warns = 0;
                            if (doc.Extension.SaveAs3(savePath, 0, 1, null, null, ref errs, ref warns))
                                savedTo = savePath;
                        }

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "title", doc.GetTitle() ?? "" },
                            { "template", tpl },
                            { "planeUsed", planeName },
                            { "dimensions", new Dictionary<string, object> { { "outer_diameter_mm", od_mm }, { "inner_diameter_mm", id_mm }, { "height_mm", h_mm } } },
                            { "featureName", extrude.Name ?? "" },
                            { "savedPath", savedTo }
                        });
                    }

                    case "EXPORT_MODEL":
                    {
                        ISldWorks sw = GetApp(false);
                        if (sw == null) throw new Exception("SOLIDWORKS is not running.");
                        IModelDoc2 doc = (IModelDoc2)sw.ActiveDoc;
                        if (doc == null) throw new Exception("No active document open in SOLIDWORKS.");

                        string outPath = Str(req, "outputPath");
                        string dir = Path.GetDirectoryName(outPath);
                        if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                        string ext = Path.GetExtension(outPath).ToLowerInvariant();
                        bool ok;
                        int errs = 0, warns = 0;

                        if (ext == ".bmp" || ext == ".png")
                        {
                            ok = doc.SaveBMP(outPath, Int(req, "width", 1920), Int(req, "height", 1080));
                        }
                        else
                        {
                            ok = doc.Extension.SaveAs3(outPath, 0, 1, null, null, ref errs, ref warns);
                        }

                        bool exists = File.Exists(outPath);
                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", ok },
                            { "outputPath", outPath },
                            { "exists", exists },
                            { "sizeBytes", exists ? new FileInfo(outPath).Length : 0 },
                            { "errorCode", errs },
                            { "warningCode", warns }
                        });
                    }

                    case "LIST_ASSEMBLY_COMPONENTS":
                    {
                        ISldWorks sw = GetApp(false);
                        if (sw == null) throw new Exception("SOLIDWORKS is not running.");
                        IModelDoc2 doc = (IModelDoc2)sw.ActiveDoc;
                        if (doc == null) throw new Exception("No active document open in SOLIDWORKS.");
                        if (doc.GetType() != 2) throw new Exception("Active document is not an Assembly (.SLDASM).");

                        bool topOnly = Bool(req, "topLevelOnly", false);
                        object[] rawComps = (object[])((IAssemblyDoc)doc).GetComponents(topOnly);
                        var list = new List<Dictionary<string, object>>();
                        if (rawComps != null)
                        {
                            foreach (var rc in rawComps)
                            {
                                IComponent2 c = rc as IComponent2;
                                if (c == null) continue;
                                list.Add(new Dictionary<string, object>
                                {
                                    { "name", c.Name2 ?? "" },
                                    { "path", c.GetPathName() ?? "" },
                                    { "configuration", c.ReferencedConfiguration ?? "" },
                                    { "suppressed", c.IsSuppressed() },
                                    { "visible", c.Visible == 1 }
                                });
                            }
                        }

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "assembly", doc.GetTitle() ?? "" },
                            { "count", list.Count },
                            { "components", list }
                        });
                    }

                    case "SAVE_DOC":
                    {
                        ISldWorks sw = GetApp(false);
                        if (sw == null) throw new Exception("SOLIDWORKS is not running.");
                        IModelDoc2 doc = (IModelDoc2)sw.ActiveDoc;
                        if (doc == null) throw new Exception("No active document open in SOLIDWORKS.");

                        if (Bool(req, "rebuildFirst", true)) doc.EditRebuild3();
                        int errs = 0, warns = 0;
                        bool ok;
                        string saveAs = Str(req, "saveAsPath");
                        string finalPath = doc.GetPathName() ?? "";

                        if (!string.IsNullOrWhiteSpace(saveAs))
                        {
                            string dir = Path.GetDirectoryName(saveAs);
                            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                            ok = doc.Extension.SaveAs3(saveAs, 0, 1, null, null, ref errs, ref warns);
                            finalPath = saveAs;
                        }
                        else
                        {
                            if (string.IsNullOrWhiteSpace(finalPath)) throw new Exception("Document has never been saved. Provide saveAsPath.");
                            ok = doc.Save3(1, ref errs, ref warns);
                        }

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", ok },
                            { "path", finalPath },
                            { "errorCode", errs },
                            { "warningCode", warns }
                        });
                    }

                    case "RUN_MACRO":
                    {
                        ISldWorks sw = GetApp(false);
                        if (sw == null) throw new Exception("SOLIDWORKS is not running.");
                        string macroPath = Str(req, "macroPath");
                        if (!File.Exists(macroPath)) throw new Exception("Macro file not found: " + macroPath);
                        string modName = Str(req, "moduleName");
                        string procName = Str(req, "procName");
                        int errCode = 0;
                        bool ok = sw.RunMacro2(macroPath, modName, procName, 1, out errCode);

                        return Json.Serialize(new Dictionary<string, object>
                        {
                            { "ok", ok },
                            { "macroPath", macroPath },
                            { "module", modName },
                            { "proc", procName },
                            { "errorCode", errCode }
                        });
                    }

                    default:
                        throw new Exception("Unknown SOLIDWORKS bridge action: " + action);
                }
            }
            catch (Exception ex)
            {
                return Json.Serialize(new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", ex.Message }
                });
            }
        }
    }
}

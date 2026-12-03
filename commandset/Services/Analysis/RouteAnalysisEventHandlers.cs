using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Analysis;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Models.Common;
using RevitMCPCommandSet.Utils;
using RevitMCPSDK.API.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ElementIdExtensions = RevitMCPCommandSet.Utils.ElementIdExtensions;

namespace RevitMCPCommandSet.Services.Analysis
{
    internal static class RouteAnalysisHelpers
    {
        public const double MmPerFoot = 304.8;

        public static double MmToFeet(double mm) => mm / MmPerFoot;
        public static double FeetToMm(double feet) => Math.Round(feet * MmPerFoot, 1);
        public static double FeetToMeters(double feet) => Math.Round(feet * 0.3048, 3);

        public static object PointToMmObj(XYZ pt)
        {
            if (pt == null) return null;
            return new
            {
                x = FeetToMm(pt.X),
                y = FeetToMm(pt.Y),
                z = FeetToMm(pt.Z)
            };
        }

        public static XYZ ParsePointMm(JToken token, double defaultZFeet)
        {
            if (token == null || token.Type != JTokenType.Object)
                throw new ArgumentException("Point must be an object with numeric x and y (in millimeters).");

            var obj = (JObject)token;
            if (obj["x"] == null || obj["y"] == null)
                throw new ArgumentException("Point requires numeric x and y coordinates (in millimeters).");

            double x = MmToFeet(obj["x"].Value<double>());
            double y = MmToFeet(obj["y"].Value<double>());
            double z = obj["z"] != null && obj["z"].Type != JTokenType.Null
                ? MmToFeet(obj["z"].Value<double>())
                : defaultZFeet;

            return new XYZ(x, y, z);
        }

        public static List<XYZ> ParsePointListMm(JToken token, double defaultZFeet)
        {
            var list = new List<XYZ>();
            if (token is JArray arr)
            {
                foreach (var item in arr)
                    list.Add(ParsePointMm(item, defaultZFeet));
            }
            return list;
        }

        public static List<long> ParseLongList(JToken token)
        {
            var list = new List<long>();
            if (token is JArray arr)
            {
                foreach (var item in arr)
                {
                    if (item != null && (item.Type == JTokenType.Integer || item.Type == JTokenType.Float))
                        list.Add(item.Value<long>());
                }
            }
            return list;
        }

        public static ViewPlan ResolveFloorPlanView(Document doc, JObject parameters, bool allowNullIfOptional = false)
        {
            long? viewIdVal = parameters?["viewId"]?.Value<long?>();
            long? levelIdVal = parameters?["levelId"]?.Value<long?>();
            string levelName = parameters?["levelName"]?.Value<string>();

            if (viewIdVal.HasValue && viewIdVal.Value > 0)
            {
                var view = doc.GetElement(ElementIdExtensions.CreateId(viewIdVal.Value)) as ViewPlan;
                if (view == null || view.IsTemplate || view.ViewType != ViewType.FloorPlan)
                    throw new ArgumentException($"View {viewIdVal.Value} is not a valid Floor Plan view. Path of Travel requires a non-template Floor Plan view.");
                return view;
            }

            var floorPlans = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewPlan))
                .Cast<ViewPlan>()
                .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan)
                .OrderBy(v => v.GenLevel?.Elevation ?? double.MaxValue)
                .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (levelIdVal.HasValue && levelIdVal.Value > 0)
            {
                var byLevelId = floorPlans.FirstOrDefault(v => v.GenLevel != null && v.GenLevel.Id.GetValue() == levelIdVal.Value);
                if (byLevelId == null)
                    throw new ArgumentException($"No Floor Plan view found for levelId {levelIdVal.Value}.");
                return byLevelId;
            }

            if (!string.IsNullOrWhiteSpace(levelName))
            {
                string trimmed = levelName.Trim();
                var exact = floorPlans.FirstOrDefault(v =>
                    v.GenLevel != null && string.Equals(v.GenLevel.Name, trimmed, StringComparison.OrdinalIgnoreCase));
                if (exact != null) return exact;

                var partial = floorPlans.FirstOrDefault(v =>
                    (v.GenLevel != null && v.GenLevel.Name.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    v.Name.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0);
                if (partial != null) return partial;

                throw new ArgumentException($"No Floor Plan view found matching levelName '{levelName}'.");
            }

            if (doc.ActiveView is ViewPlan activePlan && !activePlan.IsTemplate && activePlan.ViewType == ViewType.FloorPlan)
                return activePlan;

            if (allowNullIfOptional)
                return null;

            string available = string.Join(", ", floorPlans.Take(12).Select(v => $"{v.Name} (id={v.Id.GetValue()})"));
            throw new ArgumentException(
                $"Active view '{doc.ActiveView?.Name}' is not a Floor Plan view. Pass viewId, levelId, or levelName. Available Floor Plans: {available}");
        }

        public static ElementId ResolveLineStyleId(Document doc, JObject parameters)
        {
            long? styleIdVal = parameters?["lineStyleId"]?.Value<long?>();
            if (styleIdVal.HasValue && styleIdVal.Value > 0)
            {
                var id = ElementIdExtensions.CreateId(styleIdVal.Value);
                if (doc.GetElement(id) is GraphicsStyle)
                    return id;
                throw new ArgumentException($"Element {styleIdVal.Value} is not a valid GraphicsStyle (line style).");
            }

            string styleName = parameters?["lineStyleName"]?.Value<string>();
            if (!string.IsNullOrWhiteSpace(styleName))
            {
                string target = styleName.Trim();
                var linesCat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                if (linesCat != null)
                {
                    foreach (Category sub in linesCat.SubCategories)
                    {
                        if (string.Equals(sub.Name, target, StringComparison.OrdinalIgnoreCase))
                        {
                            var gs = sub.GetGraphicsStyle(GraphicsStyleType.Projection);
                            if (gs != null) return gs.Id;
                        }
                    }
                }
                throw new ArgumentException($"Line style '{styleName}' not found.");
            }

            return null;
        }

        public static List<object> DescribeCategories(Document doc, ICollection<ElementId> catIds)
        {
            var result = new List<object>();
            if (catIds == null) return result;

            foreach (var id in catIds)
            {
                Category cat = null;
                try { cat = Category.GetCategory(doc, id); } catch { }
                string bicName = Enum.GetName(typeof(BuiltInCategory), id.GetIntValue()) ?? string.Empty;
                result.Add(new
                {
                    id = id.GetValue(),
                    name = cat?.Name ?? bicName,
                    builtInCategory = bicName
                });
            }
            return result;
        }

        public static ICollection<ElementId> ResolveCategoryIds(Document doc, JObject parameters)
        {
            var ids = new List<ElementId>();
            var seen = new HashSet<long>();

            foreach (long rawId in ParseLongList(parameters?["ignoredCategoryIds"]))
            {
                var eid = ElementIdExtensions.CreateId(rawId);
                if (seen.Add(eid.GetValue()))
                    ids.Add(eid);
            }

            if (parameters?["ignoredCategoryNames"] is JArray nameArr)
            {
                foreach (var tok in nameArr)
                {
                    string raw = tok?.Value<string>()?.Trim();
                    if (string.IsNullOrWhiteSpace(raw)) continue;

                    ElementId resolved = null;
                    if (Enum.TryParse<BuiltInCategory>(raw, true, out var bic))
                    {
                        resolved = new ElementId(bic);
                    }
                    else
                    {
                        foreach (Category cat in doc.Settings.Categories)
                        {
                            if (string.Equals(cat.Name, raw, StringComparison.OrdinalIgnoreCase))
                            {
                                resolved = cat.Id;
                                break;
                            }
                        }
                    }

                    if (resolved == null)
                        throw new ArgumentException($"Category '{raw}' could not be resolved. Pass a BuiltInCategory name (e.g. OST_Furniture) or exact category name.");

                    if (seen.Add(resolved.GetValue()))
                        ids.Add(resolved);
                }
            }

            return ids;
        }

        public static List<XYZ> ExtractPolylinePoints(IList<Curve> curves)
        {
            var pts = new List<XYZ>();
            if (curves == null || curves.Count == 0) return pts;

            for (int i = 0; i < curves.Count; i++)
            {
                var c = curves[i];
                if (c == null) continue;
                var tess = c.Tessellate();
                if (tess == null || tess.Count == 0) continue;

                int startIdx = (pts.Count > 0 && tess[0].DistanceTo(pts[pts.Count - 1]) < 1e-4) ? 1 : 0;
                for (int k = startIdx; k < tess.Count; k++)
                    pts.Add(tess[k]);
            }
            return pts;
        }

        public static double ComputePolylineLengthFeet(IList<XYZ> pts)
        {
            if (pts == null || pts.Count < 2) return 0.0;
            double total = 0.0;
            for (int i = 1; i < pts.Count; i++)
                total += pts[i].DistanceTo(pts[i - 1]);
            return total;
        }

        public static double ComputeCurvesLengthFeet(IList<Curve> curves)
        {
            if (curves == null || curves.Count == 0) return 0.0;
            double total = 0.0;
            foreach (var c in curves)
            {
                if (c != null) total += c.Length;
            }
            return total;
        }

        public static object SerializePathOfTravel(Document doc, PathOfTravel path, string status = null, bool includePoints = true, bool dryRun = false)
        {
            if (path == null) return null;

            IList<Curve> curves = null;
            try { curves = path.GetCurves(); } catch { }
            double lengthFt = ComputeCurvesLengthFeet(curves);
            if (lengthFt <= 1e-9)
            {
                var lenParam = path.get_Parameter(BuiltInParameter.CURVE_ELEM_LENGTH);
                if (lenParam != null && lenParam.HasValue)
                    lengthFt = lenParam.AsDouble();
            }

            var pts = includePoints ? ExtractPolylinePoints(curves) : null;

            List<object> waypointsMm = null;
#if REVIT2022_OR_GREATER
            try
            {
                var wps = path.GetWaypoints();
                waypointsMm = wps?.Select(PointToMmObj).ToList() ?? new List<object>();
            }
            catch
            {
                waypointsMm = new List<object>();
            }
#endif

            var ownerView = doc.GetElement(path.OwnerViewId) as View;
            var level = ownerView?.GenLevel ?? (path.LevelId != ElementId.InvalidElementId ? doc.GetElement(path.LevelId) as Level : null);
            var lineStyleElem = path.LineStyle != null && path.LineStyle != ElementId.InvalidElementId
                ? doc.GetElement(path.LineStyle)
                : null;

            var timeParam = path.get_Parameter(BuiltInParameter.PATH_OF_TRAVEL_TIME);
            var speedParam = path.get_Parameter(BuiltInParameter.PATH_OF_TRAVEL_SPEED);
            var fromRoomParam = path.get_Parameter(BuiltInParameter.PATH_OF_TRAVEL_FROM_ROOM);
            var toRoomParam = path.get_Parameter(BuiltInParameter.PATH_OF_TRAVEL_TO_ROOM);

            return new
            {
                id = dryRun ? (long?)null : path.Id.GetValue(),
                dryRun,
                status = status ?? "Success",
                viewId = path.OwnerViewId?.GetValue(),
                viewName = ownerView?.Name ?? string.Empty,
                levelId = level?.Id.GetValue(),
                levelName = level?.Name ?? string.Empty,
                lineStyleId = path.LineStyle?.GetValue(),
                lineStyleName = lineStyleElem?.Name ?? string.Empty,
                startMm = PointToMmObj(path.PathStart),
                endMm = PointToMmObj(path.PathEnd),
                midpointMm = PointToMmObj(path.PathMidpoint),
                lengthMm = FeetToMm(lengthFt),
                lengthM = FeetToMeters(lengthFt),
                travelTimeSec = (timeParam != null && timeParam.HasValue) ? Math.Round(timeParam.AsDouble(), 2) : (double?)null,
                speedMps = (speedParam != null && speedParam.HasValue) ? Math.Round(speedParam.AsDouble() * 0.3048, 3) : (double?)null,
                fromRoom = fromRoomParam?.AsString() ?? string.Empty,
                toRoom = toRoomParam?.AsString() ?? string.Empty,
                waypointCount = waypointsMm?.Count ?? 0,
                waypointsMm,
                pointCount = pts?.Count ?? 0,
                pointsMm = pts?.Select(PointToMmObj).ToList()
            };
        }

        public static XYZ ResolveElementPointOnLevel(Element elem, double levelElevationFt)
        {
            if (elem == null) return null;
            if (elem.Location is LocationPoint lp && lp.Point != null)
                return new XYZ(lp.Point.X, lp.Point.Y, levelElevationFt);
            if (elem.Location is LocationCurve lc && lc.Curve != null)
            {
                var mid = lc.Curve.Evaluate(0.5, true);
                return new XYZ(mid.X, mid.Y, levelElevationFt);
            }
            var bb = elem.get_BoundingBox(null);
            if (bb != null)
                return new XYZ((bb.Min.X + bb.Max.X) * 0.5, (bb.Min.Y + bb.Max.Y) * 0.5, levelElevationFt);
            return null;
        }

        public static object SerializeSettings(Document doc, RouteAnalysisSettings ras, ViewPlan view)
        {
            bool? revealObstacles = null;
#if REVIT2022_OR_GREATER
            if (view != null)
            {
                try { revealObstacles = PathOfTravel.IsInRevealObstaclesMode(view); } catch { }
            }
#endif
            return new
            {
                minimumLengthMm = FeetToMm(ras.MinimumLength),
                minimumLengthM = FeetToMeters(ras.MinimumLength),
                analysisZoneBottomOffsetMm = FeetToMm(ras.AnalysisZoneBottomOffset),
                analysisZoneTopOffsetMm = FeetToMm(ras.AnalysisZoneTopOffset),
                ignoreImports = ras.IgnoreImports,
                enableIgnoredCategoryIds = ras.EnableIgnoredCategoryIds,
                isLargeGeometryAllowed = ras.IsLargeGeometryAllowed(),
                ignoredCategories = DescribeCategories(doc, ras.GetIgnoredCategoryIds()),
                excludedCategories = DescribeCategories(doc, ras.GetExcludedCategoryIds()),
                viewId = view?.Id.GetValue(),
                viewName = view?.Name,
                revealObstaclesMode = revealObstacles
            };
        }

        public static Room FindRoomAtPoint(Document doc, XYZ pt, double levelElevationFt)
        {
            if (pt == null) return null;
            // Probe slightly above level elevation so GetRoomAtPoint hits the room volume cleanly.
            var probe = new XYZ(pt.X, pt.Y, levelElevationFt + 3.0);
            try
            {
                return doc.GetRoomAtPoint(probe);
            }
            catch
            {
                return null;
            }
        }
    }

    public abstract class RouteAnalysisEventHandlerBase : IExternalEventHandler, IWaitableExternalEventHandler
    {
        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);
        protected JObject Parameters { get; private set; }
        public AIResult<object> Result { get; protected set; }

        public void SetParameters(JObject parameters)
        {
            Parameters = parameters ?? new JObject();
            _resetEvent.Reset();
        }

        public void Execute(UIApplication uiapp)
        {
            try
            {
                var uiDoc = uiapp?.ActiveUIDocument;
                var doc = uiDoc?.Document;
                if (doc == null)
                    throw new InvalidOperationException("No active Revit document is open.");

                Result = ExecuteCore(uiapp, uiDoc, doc);
            }
            catch (Exception ex)
            {
                Result = new AIResult<object>
                {
                    Success = false,
                    Message = ex.Message
                };
            }
            finally
            {
                _resetEvent.Set();
            }
        }

        protected abstract AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc);

        public bool WaitForCompletion(int timeoutMilliseconds = 30000) =>
            _resetEvent.WaitOne(timeoutMilliseconds);

        public abstract string GetName();
    }

    public class GetRouteAnalysisSettingsEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Get Route Analysis Settings";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            var ras = RouteAnalysisSettings.GetRouteAnalysisSettings(doc);
            if (ras == null)
                throw new InvalidOperationException("RouteAnalysisSettings element is not available in this document.");

            var view = RouteAnalysisHelpers.ResolveFloorPlanView(doc, Parameters, allowNullIfOptional: true);
            return new AIResult<object>
            {
                Success = true,
                Message = "Retrieved route analysis settings.",
                Response = RouteAnalysisHelpers.SerializeSettings(doc, ras, view)
            };
        }
    }

    public class SetRouteAnalysisSettingsEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Set Route Analysis Settings";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            var ras = RouteAnalysisSettings.GetRouteAnalysisSettings(doc);
            if (ras == null)
                throw new InvalidOperationException("RouteAnalysisSettings element is not available in this document.");

            bool dryRun = Parameters["dryRun"]?.Value<bool>() ?? false;
            bool hasReveal = Parameters["revealObstaclesMode"] != null && Parameters["revealObstaclesMode"].Type != JTokenType.Null;
            var view = RouteAnalysisHelpers.ResolveFloorPlanView(doc, Parameters, allowNullIfOptional: !hasReveal);

            object snapshot = null;
            string revealStatus = null;

            using (var tx = new Transaction(doc, "MCP: Update Route Analysis Settings"))
            {
                tx.Start();

                if (Parameters["analysisZoneBottomOffsetMm"] != null && Parameters["analysisZoneBottomOffsetMm"].Type != JTokenType.Null)
                    ras.AnalysisZoneBottomOffset = RouteAnalysisHelpers.MmToFeet(Parameters["analysisZoneBottomOffsetMm"].Value<double>());

                if (Parameters["analysisZoneTopOffsetMm"] != null && Parameters["analysisZoneTopOffsetMm"].Type != JTokenType.Null)
                    ras.AnalysisZoneTopOffset = RouteAnalysisHelpers.MmToFeet(Parameters["analysisZoneTopOffsetMm"].Value<double>());

                if (Parameters["ignoreImports"] != null && Parameters["ignoreImports"].Type != JTokenType.Null)
                    ras.IgnoreImports = Parameters["ignoreImports"].Value<bool>();

                if (Parameters["enableIgnoredCategoryIds"] != null && Parameters["enableIgnoredCategoryIds"].Type != JTokenType.Null)
                    ras.EnableIgnoredCategoryIds = Parameters["enableIgnoredCategoryIds"].Value<bool>();

                bool hasCatIds = Parameters["ignoredCategoryIds"] is JArray;
                bool hasCatNames = Parameters["ignoredCategoryNames"] is JArray;
                if (hasCatIds || hasCatNames)
                {
                    var resolved = RouteAnalysisHelpers.ResolveCategoryIds(doc, Parameters);
                    ras.SetIgnoredCategoryIds(resolved);
                    if (Parameters["enableIgnoredCategoryIds"] == null)
                        ras.EnableIgnoredCategoryIds = true;
                }

                if (hasReveal && view != null)
                {
#if REVIT2022_OR_GREATER
                    bool targetState = Parameters["revealObstaclesMode"].Value<bool>();
                    var st = PathOfTravel.SetRevealObstaclesMode(view, targetState);
                    revealStatus = st.ToString();
#else
                    throw new NotSupportedException("SetRevealObstaclesMode requires Revit 2022 or greater.");
#endif
                }

                snapshot = RouteAnalysisHelpers.SerializeSettings(doc, ras, view);

                if (dryRun)
                    tx.RollBack();
                else
                    tx.Commit();
            }

            return new AIResult<object>
            {
                Success = true,
                Message = dryRun
                    ? "Validated route analysis settings (dryRun rolled back)."
                    : "Updated route analysis settings.",
                Response = new
                {
                    dryRun,
                    revealObstaclesStatus = revealStatus,
                    settings = snapshot
                }
            };
        }
    }

    public class GetPathsOfTravelEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Get Paths Of Travel";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            long? viewIdVal = Parameters["viewId"]?.Value<long?>();
            long? levelIdVal = Parameters["levelId"]?.Value<long?>();
            var filterIds = new HashSet<long>(RouteAnalysisHelpers.ParseLongList(Parameters["elementIds"]));
            bool includePoints = Parameters["includePoints"]?.Value<bool>() ?? true;
            int limit = Parameters["limit"]?.Value<int?>() ?? 200;
            if (limit <= 0) limit = 200;

            FilteredElementCollector collector = (viewIdVal.HasValue && viewIdVal.Value > 0)
                ? new FilteredElementCollector(doc, ElementIdExtensions.CreateId(viewIdVal.Value))
                : new FilteredElementCollector(doc);

            var allPaths = collector
                .OfClass(typeof(PathOfTravel))
                .Cast<PathOfTravel>()
                .ToList();

            var filtered = new List<PathOfTravel>();
            foreach (var p in allPaths)
            {
                if (filterIds.Count > 0 && !filterIds.Contains(p.Id.GetValue()))
                    continue;
                if (levelIdVal.HasValue && levelIdVal.Value > 0)
                {
                    var ov = doc.GetElement(p.OwnerViewId) as View;
                    long? pLvl = ov?.GenLevel?.Id.GetValue() ?? (p.LevelId != ElementId.InvalidElementId ? p.LevelId.GetValue() : (long?)null);
                    if (pLvl != levelIdVal.Value)
                        continue;
                }
                filtered.Add(p);
            }

            var serialized = filtered
                .Take(limit)
                .Select(p => RouteAnalysisHelpers.SerializePathOfTravel(doc, p, includePoints: includePoints))
                .ToList();

            return new AIResult<object>
            {
                Success = true,
                Message = $"Found {filtered.Count} PathOfTravel element(s) (returned {serialized.Count}).",
                Response = new
                {
                    totalCount = filtered.Count,
                    returnedCount = serialized.Count,
                    paths = serialized
                }
            };
        }
    }

    public class CreatePathOfTravelEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Create Path Of Travel";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            var view = RouteAnalysisHelpers.ResolveFloorPlanView(doc, Parameters);
            double elevFt = view.GenLevel?.Elevation ?? 0.0;

            string mode = (Parameters["mode"]?.Value<string>() ?? string.Empty).Trim().ToLowerInvariant();
            bool dryRun = Parameters["dryRun"]?.Value<bool>() ?? false;
            bool includePoints = Parameters["includePoints"]?.Value<bool>() ?? true;
            ElementId lineStyleId = RouteAnalysisHelpers.ResolveLineStyleId(doc, Parameters);

            var starts = RouteAnalysisHelpers.ParsePointListMm(Parameters["starts"], elevFt);
            var ends = RouteAnalysisHelpers.ParsePointListMm(Parameters["ends"], elevFt);

            if (starts.Count == 0 && Parameters["start"] != null)
                starts.Add(RouteAnalysisHelpers.ParsePointMm(Parameters["start"], elevFt));
            if (ends.Count == 0 && Parameters["end"] != null)
                ends.Add(RouteAnalysisHelpers.ParsePointMm(Parameters["end"], elevFt));

            if (starts.Count == 0 || ends.Count == 0)
                throw new ArgumentException("Provide start & end (or starts[] & ends[]) coordinates in millimeters.");

            if (string.IsNullOrEmpty(mode))
                mode = (starts.Count == 1 && ends.Count == 1) ? "single" : "multiple";

            if (mode == "multiple" && starts.Count != ends.Count)
                throw new ArgumentException($"mode='multiple' requires starts.length ({starts.Count}) == ends.length ({ends.Count}). Use mode='mapped' for all-pairs combinations.");

            var results = new List<object>();
            int succeeded = 0;
            int failed = 0;

            using (var tx = new Transaction(doc, "MCP: Create Path of Travel"))
            {
                tx.Start();

                if (mode == "single")
                {
                    var pot = PathOfTravel.Create(view, starts[0], ends[0], out PathOfTravelCalculationStatus status);
                    if (pot != null)
                    {
                        if (lineStyleId != null) pot.LineStyle = lineStyleId;
                        succeeded++;
                        results.Add(RouteAnalysisHelpers.SerializePathOfTravel(doc, pot, status.ToString(), includePoints, dryRun));
                    }
                    else
                    {
                        failed++;
                        results.Add(new
                        {
                            id = (long?)null,
                            dryRun,
                            status = status.ToString(),
                            startMm = RouteAnalysisHelpers.PointToMmObj(starts[0]),
                            endMm = RouteAnalysisHelpers.PointToMmObj(ends[0])
                        });
                    }
                }
                else if (mode == "multiple" || mode == "mapped")
                {
                    IList<PathOfTravelCalculationStatus> statuses;
                    IList<PathOfTravel> created = mode == "mapped"
                        ? PathOfTravel.CreateMapped(view, starts, ends, out statuses)
                        : PathOfTravel.CreateMultiple(view, starts, ends, out statuses);

                    int count = Math.Max(created?.Count ?? 0, statuses?.Count ?? 0);
                    for (int i = 0; i < count; i++)
                    {
                        var pot = (created != null && i < created.Count) ? created[i] : null;
                        string st = (statuses != null && i < statuses.Count) ? statuses[i].ToString() : (pot != null ? "Success" : "NoPathOfTravel");

                        if (pot != null)
                        {
                            if (lineStyleId != null) pot.LineStyle = lineStyleId;
                            succeeded++;
                            results.Add(RouteAnalysisHelpers.SerializePathOfTravel(doc, pot, st, includePoints, dryRun));
                        }
                        else
                        {
                            failed++;
                            int sIdx = mode == "mapped" ? (i / ends.Count) : i;
                            int eIdx = mode == "mapped" ? (i % ends.Count) : i;
                            results.Add(new
                            {
                                id = (long?)null,
                                dryRun,
                                status = st,
                                startMm = sIdx < starts.Count ? RouteAnalysisHelpers.PointToMmObj(starts[sIdx]) : null,
                                endMm = eIdx < ends.Count ? RouteAnalysisHelpers.PointToMmObj(ends[eIdx]) : null
                            });
                        }
                    }
                }
                else
                {
                    throw new ArgumentException($"Unsupported mode '{mode}'. Use 'single', 'multiple', or 'mapped'.");
                }

                if (dryRun)
                    tx.RollBack();
                else
                    tx.Commit();
            }

            return new AIResult<object>
            {
                Success = succeeded > 0 || (succeeded == 0 && failed == 0),
                Message = dryRun
                    ? $"Calculated {succeeded} path(s), {failed} failed (dryRun rolled back)."
                    : $"Created {succeeded} path(s) of travel, {failed} failed.",
                Response = new
                {
                    mode,
                    dryRun,
                    viewId = view.Id.GetValue(),
                    viewName = view.Name,
                    succeeded,
                    failed,
                    paths = results
                }
            };
        }
    }

    public class FindShortestPathsEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Find Shortest Paths";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
#if !REVIT2022_OR_GREATER
            throw new NotSupportedException("FindShortestPaths / FindStartsOfLongestPathsFromRooms requires Revit 2022 or greater.");
#else
            var view = RouteAnalysisHelpers.ResolveFloorPlanView(doc, Parameters);
            double elevFt = view.GenLevel?.Elevation ?? 0.0;

            bool createPaths = Parameters["createPaths"]?.Value<bool>() ?? false;
            bool dryRun = Parameters["dryRun"]?.Value<bool>() ?? false;
            bool includePoints = Parameters["includePoints"]?.Value<bool>() ?? true;
            double? maxDistanceMm = Parameters["maxDistanceMm"]?.Value<double?>();
            string fromRoomsMode = (Parameters["fromRoomsMode"]?.Value<string>() ?? "longest").Trim().ToLowerInvariant();
            ElementId lineStyleId = createPaths ? RouteAnalysisHelpers.ResolveLineStyleId(doc, Parameters) : null;

            // 1. Resolve destinations (explicit coordinates and/or door element IDs)
            var destinations = RouteAnalysisHelpers.ParsePointListMm(Parameters["destinationPoints"], elevFt);
            var destDoorIds = RouteAnalysisHelpers.ParseLongList(Parameters["destinationDoorIds"]);
            var resolvedDoors = new List<object>();

            foreach (long doorId in destDoorIds)
            {
                var elem = doc.GetElement(ElementIdExtensions.CreateId(doorId));
                if (elem == null)
                    throw new ArgumentException($"Destination element {doorId} was not found.");
                var pt = RouteAnalysisHelpers.ResolveElementPointOnLevel(elem, elevFt);
                if (pt == null)
                    throw new ArgumentException($"Destination element {doorId} has no valid location or bounding box.");
                destinations.Add(pt);
                resolvedDoors.Add(new { id = doorId, name = elem.Name, pointMm = RouteAnalysisHelpers.PointToMmObj(pt) });
            }

            if (destinations.Count == 0)
                throw new ArgumentException("Provide at least one destination in destinationPoints or destinationDoorIds.");

            // 2. Resolve start points (explicit, longest-from-rooms API, or all placed rooms on this level)
            var starts = RouteAnalysisHelpers.ParsePointListMm(Parameters["startPoints"], elevFt);
            var roomHintByStartIndex = new Dictionary<int, Room>();
            string startSource = "explicit";

            if (starts.Count == 0)
            {
                if (fromRoomsMode == "all_rooms")
                {
                    startSource = "all_rooms";
                    var filterRoomIds = new HashSet<long>(RouteAnalysisHelpers.ParseLongList(Parameters["roomIds"]));
                    var levelId = view.GenLevel?.Id;
                    var levelRooms = new FilteredElementCollector(doc)
                        .OfCategory(BuiltInCategory.OST_Rooms)
                        .WhereElementIsNotElementType()
                        .Cast<Room>()
                        .Where(r => r.Area > 1e-4 && (levelId == null || r.LevelId == levelId))
                        .Where(r => filterRoomIds.Count == 0 || filterRoomIds.Contains(r.Id.GetValue()))
                        .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var bOpts = new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish };
                    foreach (var rm in levelRooms)
                    {
                        var candidate = PickRemotestInteriorPointInRoom(rm, destinations, elevFt, bOpts);
                        if (candidate != null)
                        {
                            roomHintByStartIndex[starts.Count] = rm;
                            starts.Add(candidate);
                        }
                    }
                }
                else
                {
                    startSource = "longest_from_rooms";
                    var longestStarts = PathOfTravel.FindStartsOfLongestPathsFromRooms(view, destinations);
                    if (longestStarts != null)
                    {
                        foreach (var pt in longestStarts)
                            starts.Add(pt);
                    }
                }
            }

            if (starts.Count == 0)
            {
                return new AIResult<object>
                {
                    Success = true,
                    Message = "No valid start points were found in the floor plan view.",
                    Response = new
                    {
                        viewId = view.Id.GetValue(),
                        viewName = view.Name,
                        startSource,
                        destinationCount = destinations.Count,
                        totalPaths = 0,
                        succeeded = 0,
                        failed = 0,
                        paths = new List<object>()
                    }
                };
            }

            // 3. Run Revit's native read-only shortest-path solver
            var polylines = PathOfTravel.FindShortestPaths(view, destinations, starts);
            var matchedEnds = PathOfTravel.FindEndsOfShortestPaths(view, destinations, starts);

            // 4. Optionally materialize PathOfTravel elements in Revit (if createPaths && !dryRun)
            IList<PathOfTravel> createdElements = null;
            IList<PathOfTravelCalculationStatus> createStatuses = null;
            var createdStartIndices = new List<int>();

            if (createPaths)
            {
                var cStarts = new List<XYZ>();
                var cEnds = new List<XYZ>();
                for (int i = 0; i < starts.Count; i++)
                {
                    var endPt = (matchedEnds != null && i < matchedEnds.Count) ? matchedEnds[i] : null;
                    if (endPt == null && polylines != null && i < polylines.Count && polylines[i] != null && polylines[i].Count >= 2)
                        endPt = polylines[i][polylines[i].Count - 1];
                    if (endPt != null)
                    {
                        createdStartIndices.Add(i);
                        cStarts.Add(starts[i]);
                        cEnds.Add(endPt);
                    }
                }

                if (cStarts.Count > 0)
                {
                    using (var tx = new Transaction(doc, "MCP: Create Shortest Paths of Travel"))
                    {
                        tx.Start();
                        createdElements = PathOfTravel.CreateMultiple(view, cStarts, cEnds, out createStatuses);
                        if (lineStyleId != null && createdElements != null)
                        {
                            foreach (var pot in createdElements)
                            {
                                if (pot != null) pot.LineStyle = lineStyleId;
                            }
                        }
                        if (dryRun)
                            tx.RollBack();
                        else
                            tx.Commit();
                    }
                }
            }

            var createdLookup = new Dictionary<int, (PathOfTravel pot, string status)>();
            for (int k = 0; k < createdStartIndices.Count; k++)
            {
                var pot = (createdElements != null && k < createdElements.Count) ? createdElements[k] : null;
                var st = (createStatuses != null && k < createStatuses.Count) ? createStatuses[k].ToString() : (pot != null ? "Success" : "NoPathOfTravel");
                createdLookup[createdStartIndices[k]] = (pot, st);
            }

            // 5. Assemble rich structured results
            var items = new List<object>();
            int succeeded = 0;
            int failed = 0;
            int exceededCount = 0;
            double maxLenMm = 0.0;

            for (int i = 0; i < starts.Count; i++)
            {
                var pts = (polylines != null && i < polylines.Count) ? polylines[i] : null;
                var endPt = (matchedEnds != null && i < matchedEnds.Count) ? matchedEnds[i] : (pts != null && pts.Count > 0 ? pts[pts.Count - 1] : null);
                bool hasRoute = pts != null && pts.Count >= 2;
                double lenFt = hasRoute ? RouteAnalysisHelpers.ComputePolylineLengthFeet(pts) : 0.0;
                double lenMm = hasRoute ? RouteAnalysisHelpers.FeetToMm(lenFt) : 0.0;
                double lenM = hasRoute ? RouteAnalysisHelpers.FeetToMeters(lenFt) : 0.0;

                if (hasRoute)
                {
                    succeeded++;
                    if (lenMm > maxLenMm) maxLenMm = lenMm;
                }
                else
                {
                    failed++;
                }

                bool? exceeds = null;
                double? marginMm = null;
                if (hasRoute && maxDistanceMm.HasValue)
                {
                    exceeds = lenMm > maxDistanceMm.Value;
                    marginMm = Math.Round(maxDistanceMm.Value - lenMm, 1);
                    if (exceeds.Value) exceededCount++;
                }

                Room rm = roomHintByStartIndex.TryGetValue(i, out var hinted)
                    ? hinted
                    : RouteAnalysisHelpers.FindRoomAtPoint(doc, starts[i], elevFt);

                long? createdId = null;
                string status = hasRoute ? "Success" : "NoPathOfTravel";
                if (createdLookup.TryGetValue(i, out var cInfo))
                {
                    status = cInfo.status;
                    if (!dryRun && cInfo.pot != null)
                        createdId = cInfo.pot.Id.GetValue();
                }

                items.Add(new
                {
                    index = i,
                    pathId = createdId,
                    status,
                    roomId = rm?.Id.GetValue(),
                    roomNumber = rm?.Number ?? string.Empty,
                    roomName = rm?.Name ?? string.Empty,
                    startMm = RouteAnalysisHelpers.PointToMmObj(starts[i]),
                    endMm = RouteAnalysisHelpers.PointToMmObj(endPt),
                    lengthMm = hasRoute ? lenMm : (double?)null,
                    lengthM = hasRoute ? lenM : (double?)null,
                    exceedsMaxDistance = exceeds,
                    marginMm,
                    pointCount = pts?.Count ?? 0,
                    pointsMm = (includePoints && pts != null) ? pts.Select(RouteAnalysisHelpers.PointToMmObj).ToList() : null
                });
            }

            return new AIResult<object>
            {
                Success = true,
                Message = $"Computed {succeeded} shortest path(s), {failed} unreachable. Max length: {Math.Round(maxLenMm / 1000.0, 2)} m.",
                Response = new
                {
                    viewId = view.Id.GetValue(),
                    viewName = view.Name,
                    levelName = view.GenLevel?.Name ?? string.Empty,
                    startSource,
                    createPaths,
                    dryRun,
                    destinationCount = destinations.Count,
                    resolvedDoors,
                    totalPaths = starts.Count,
                    succeeded,
                    failed,
                    maxLengthMm = maxLenMm,
                    maxLengthM = Math.Round(maxLenMm / 1000.0, 3),
                    maxDistanceMm,
                    exceededCount,
                    paths = items
                }
            };
#endif
        }

        private static XYZ PickRemotestInteriorPointInRoom(
            Room room,
            IList<XYZ> destinations,
            double elevFt,
            SpatialElementBoundaryOptions bOpts)
        {
            var locPt = (room.Location as LocationPoint)?.Point;
            var bb = room.get_BoundingBox(null);
            XYZ fallback = locPt != null
                ? new XYZ(locPt.X, locPt.Y, elevFt)
                : (bb != null ? new XYZ((bb.Min.X + bb.Max.X) * 0.5, (bb.Min.Y + bb.Max.Y) * 0.5, elevFt) : null);

            if (fallback == null) return null;

            // Gather boundary vertices, inset 0.30 m (~1 ft) toward room centroid so point sits strictly inside room.
            var candidates = new List<XYZ> { fallback };
            var loops = room.GetBoundarySegments(bOpts);
            if (loops != null && loops.Count > 0)
            {
                var outer = loops[0];
                var verts = new List<XYZ>();
                foreach (var seg in outer)
                {
                    var p = seg.GetCurve()?.GetEndPoint(0);
                    if (p != null) verts.Add(new XYZ(p.X, p.Y, elevFt));
                }

                if (verts.Count > 0)
                {
                    double cx = verts.Average(v => v.X);
                    double cy = verts.Average(v => v.Y);
                    var center = new XYZ(cx, cy, elevFt);
                    if (room.IsPointInRoom(new XYZ(center.X, center.Y, elevFt + 3.0)))
                        candidates.Add(center);

                    foreach (var v in verts)
                    {
                        var dir = center - v;
                        double dist = dir.GetLength();
                        if (dist > 1.2)
                        {
                            var inset = v + dir.Normalize() * 1.0; // ~305 mm inset from corner
                            if (room.IsPointInRoom(new XYZ(inset.X, inset.Y, elevFt + 3.0)))
                                candidates.Add(inset);
                        }
                    }
                }
            }

            // Pick candidate with maximum Euclidean distance to its nearest destination.
            XYZ best = fallback;
            double bestScore = -1.0;
            foreach (var c in candidates)
            {
                double minDest = destinations.Min(d => Math.Sqrt(Math.Pow(c.X - d.X, 2) + Math.Pow(c.Y - d.Y, 2)));
                if (minDest > bestScore)
                {
                    bestScore = minDest;
                    best = c;
                }
            }
            return best;
        }
    }

    public class UpdatePathsOfTravelEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Update Paths Of Travel";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            bool dryRun = Parameters["dryRun"]?.Value<bool>() ?? false;
            bool includePoints = Parameters["includePoints"]?.Value<bool>() ?? true;
            var rawIds = RouteAnalysisHelpers.ParseLongList(Parameters["elementIds"]);
            long? singleId = Parameters["elementId"]?.Value<long?>();
            if (singleId.HasValue && singleId.Value > 0 && !rawIds.Contains(singleId.Value))
                rawIds.Add(singleId.Value);

            long? viewIdVal = Parameters["viewId"]?.Value<long?>();
            ElementId lineStyleId = RouteAnalysisHelpers.ResolveLineStyleId(doc, Parameters);

            IList<ElementId> targetIds;
            if (rawIds.Count > 0)
            {
                targetIds = rawIds.Select(ElementIdExtensions.CreateId).ToList();
            }
            else
            {
                var collector = (viewIdVal.HasValue && viewIdVal.Value > 0)
                    ? new FilteredElementCollector(doc, ElementIdExtensions.CreateId(viewIdVal.Value))
                    : new FilteredElementCollector(doc);

                targetIds = collector
                    .OfClass(typeof(PathOfTravel))
                    .ToElementIds()
                    .ToList();
            }

            if (targetIds.Count == 0)
            {
                return new AIResult<object>
                {
                    Success = true,
                    Message = "No PathOfTravel elements found to update.",
                    Response = new { updatedCount = 0, dryRun, paths = new List<object>() }
                };
            }

            bool hasNewStart = Parameters["start"] != null && Parameters["start"].Type == JTokenType.Object;
            bool hasNewEnd = Parameters["end"] != null && Parameters["end"].Type == JTokenType.Object;
            if ((hasNewStart || hasNewEnd) && targetIds.Count != 1)
                throw new ArgumentException("Updating start or end point requires specifying exactly one PathOfTravel elementId.");

            var updatedItems = new List<object>();
            int updatedCount = 0;

            using (var tx = new Transaction(doc, "MCP: Update Paths of Travel"))
            {
                tx.Start();

                if (hasNewStart || hasNewEnd || lineStyleId != null)
                {
                    foreach (var eid in targetIds)
                    {
                        if (doc.GetElement(eid) is PathOfTravel pot)
                        {
                            double zFt = pot.PathStart?.Z ?? 0.0;
                            if (hasNewStart) pot.PathStart = RouteAnalysisHelpers.ParsePointMm(Parameters["start"], zFt);
                            if (hasNewEnd) pot.PathEnd = RouteAnalysisHelpers.ParsePointMm(Parameters["end"], zFt);
                            if (lineStyleId != null) pot.LineStyle = lineStyleId;
                        }
                    }
                }

                updatedCount = PathOfTravel.UpdateMultiple(doc, targetIds, out IList<PathOfTravelCalculationStatus> statuses);

                for (int i = 0; i < targetIds.Count; i++)
                {
                    var pot = doc.GetElement(targetIds[i]) as PathOfTravel;
                    string st = (statuses != null && i < statuses.Count) ? statuses[i].ToString() : "Unknown";
                    if (pot != null)
                        updatedItems.Add(RouteAnalysisHelpers.SerializePathOfTravel(doc, pot, st, includePoints, dryRun));
                    else
                        updatedItems.Add(new { id = targetIds[i].GetValue(), status = st, error = "Element is not a PathOfTravel." });
                }

                if (dryRun)
                    tx.RollBack();
                else
                    tx.Commit();
            }

            return new AIResult<object>
            {
                Success = true,
                Message = dryRun
                    ? $"Validated update of {updatedCount} PathOfTravel element(s) (dryRun rolled back)."
                    : $"Updated {updatedCount} PathOfTravel element(s).",
                Response = new
                {
                    dryRun,
                    requestedCount = targetIds.Count,
                    updatedCount,
                    paths = updatedItems
                }
            };
        }
    }

    public class ModifyPathOfTravelWaypointsEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Modify Path Of Travel Waypoints";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
#if !REVIT2022_OR_GREATER
            throw new NotSupportedException("PathOfTravel waypoint editing requires Revit 2022 or greater.");
#else
            long elementIdVal = Parameters["elementId"]?.Value<long>() ?? 0;
            if (elementIdVal <= 0)
                throw new ArgumentException("elementId of a PathOfTravel element is required.");

            var pot = doc.GetElement(ElementIdExtensions.CreateId(elementIdVal)) as PathOfTravel;
            if (pot == null)
                throw new ArgumentException($"Element {elementIdVal} is not a PathOfTravel element.");

            string action = (Parameters["action"]?.Value<string>() ?? "get").Trim().ToLowerInvariant();
            bool dryRun = Parameters["dryRun"]?.Value<bool>() ?? false;
            bool includePoints = Parameters["includePoints"]?.Value<bool>() ?? true;

            if (action == "get")
            {
                return new AIResult<object>
                {
                    Success = true,
                    Message = $"Retrieved {pot.GetWaypoints().Count} waypoint(s) for PathOfTravel {elementIdVal}.",
                    Response = RouteAnalysisHelpers.SerializePathOfTravel(doc, pot, includePoints: includePoints)
                };
            }

            int index = Parameters["index"]?.Value<int?>() ?? -1;
            double zFt = pot.PathStart?.Z ?? 0.0;
            object resultSnapshot = null;
            PathOfTravelCalculationStatus calcStatus = PathOfTravelCalculationStatus.Success;

            using (var tx = new Transaction(doc, $"MCP: {action} PathOfTravel Waypoint"))
            {
                tx.Start();

                if (action == "insert")
                {
                    var pt = RouteAnalysisHelpers.ParsePointMm(Parameters["waypoint"], zFt);
                    int insertIdx = index >= 0 ? index : pot.GetWaypoints().Count;
                    pot.InsertWaypoint(pt, insertIdx);
                }
                else if (action == "set")
                {
                    if (index < 0) throw new ArgumentException("action='set' requires a non-negative waypoint index.");
                    var pt = RouteAnalysisHelpers.ParsePointMm(Parameters["waypoint"], zFt);
                    pot.SetWaypoint(pt, index);
                }
                else if (action == "remove")
                {
                    if (index < 0) throw new ArgumentException("action='remove' requires a non-negative waypoint index.");
                    pot.RemoveWaypoint(index);
                }
                else
                {
                    throw new ArgumentException($"Unsupported waypoint action '{action}'. Use 'get', 'insert', 'set', or 'remove'.");
                }

                calcStatus = pot.Update();
                resultSnapshot = RouteAnalysisHelpers.SerializePathOfTravel(doc, pot, calcStatus.ToString(), includePoints, dryRun);

                if (dryRun)
                    tx.RollBack();
                else
                    tx.Commit();
            }

            return new AIResult<object>
            {
                Success = calcStatus == PathOfTravelCalculationStatus.Success,
                Message = dryRun
                    ? $"Validated waypoint '{action}' on PathOfTravel {elementIdVal} (dryRun rolled back, status={calcStatus})."
                    : $"Applied waypoint '{action}' on PathOfTravel {elementIdVal} (status={calcStatus}).",
                Response = resultSnapshot
            };
#endif
        }
    }

    public class SetRevealObstaclesModeEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Set Reveal Obstacles Mode";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
#if !REVIT2022_OR_GREATER
            throw new NotSupportedException("Reveal Obstacles Mode requires Revit 2022 or greater.");
#else
            var view = RouteAnalysisHelpers.ResolveFloorPlanView(doc, Parameters);
            bool? enabled = Parameters["enabled"]?.Value<bool?>();

            if (!enabled.HasValue)
            {
                bool current = PathOfTravel.IsInRevealObstaclesMode(view);
                return new AIResult<object>
                {
                    Success = true,
                    Message = $"Reveal Obstacles Mode is {(current ? "ON" : "OFF")} in view '{view.Name}'.",
                    Response = new
                    {
                        viewId = view.Id.GetValue(),
                        viewName = view.Name,
                        enabled = current
                    }
                };
            }

            PathOfTravelCalculationStatus status;
            bool after;
            using (var tx = new Transaction(doc, "MCP: Toggle Reveal Obstacles Mode"))
            {
                tx.Start();
                status = PathOfTravel.SetRevealObstaclesMode(view, enabled.Value);
                after = PathOfTravel.IsInRevealObstaclesMode(view);
                tx.Commit();
            }

            return new AIResult<object>
            {
                Success = status == PathOfTravelCalculationStatus.Success,
                Message = $"Set Reveal Obstacles Mode to {(after ? "ON" : "OFF")} in view '{view.Name}' (status={status}).",
                Response = new
                {
                    viewId = view.Id.GetValue(),
                    viewName = view.Name,
                    enabled = after,
                    status = status.ToString()
                }
            };
#endif
        }
    }
}

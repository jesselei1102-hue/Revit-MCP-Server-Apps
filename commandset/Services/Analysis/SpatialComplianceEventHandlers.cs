using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Analysis;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Models.Common;
using RevitMCPCommandSet.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using ElementIdExtensions = RevitMCPCommandSet.Utils.ElementIdExtensions;

namespace RevitMCPCommandSet.Services.Analysis
{
    internal static class SpatialComplianceHelpers
    {
        public static double SqFtToM2(double sqFt) => Math.Round(sqFt * 0.09290304, 3);
        public static double CuFtToM3(double cuFt) => Math.Round(cuFt * 0.0283168466, 3);

        public static SpatialElementBoundaryLocation ParseBoundaryLocation(string raw)
        {
            switch ((raw ?? "finish").Trim().ToLowerInvariant())
            {
                case "center":
                case "wallcenter":
                    return SpatialElementBoundaryLocation.Center;
                case "coreboundary":
                case "core_boundary":
                    return SpatialElementBoundaryLocation.CoreBoundary;
                case "corecenter":
                case "core_center":
                    return SpatialElementBoundaryLocation.CoreCenter;
                default:
                    return SpatialElementBoundaryLocation.Finish;
            }
        }

        public static List<SpatialElement> CollectSpatialElements(
            Document doc,
            JObject parameters,
            out Level resolvedLevel)
        {
            resolvedLevel = null;
            string kind = (parameters["kind"]?.Value<string>() ?? "room").Trim().ToLowerInvariant();
            bool placedOnly = parameters["placedOnly"]?.Value<bool>() ?? true;
            long? levelIdVal = parameters["levelId"]?.Value<long?>();
            string levelName = parameters["levelName"]?.Value<string>();
            string nameContains = parameters["nameContains"]?.Value<string>();
            var filterIds = new HashSet<long>(RouteAnalysisHelpers.ParseLongList(parameters["elementIds"]));

            if (levelIdVal.HasValue && levelIdVal.Value > 0)
                resolvedLevel = doc.GetElement(ElementIdExtensions.CreateId(levelIdVal.Value)) as Level;
            else if (!string.IsNullOrWhiteSpace(levelName))
            {
                string target = levelName.Trim();
                var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
                resolvedLevel = levels.FirstOrDefault(l => string.Equals(l.Name, target, StringComparison.OrdinalIgnoreCase))
                    ?? levels.FirstOrDefault(l => l.Name.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var list = new List<SpatialElement>();
            var cats = new List<BuiltInCategory>();
            if (kind == "room" || kind == "all") cats.Add(BuiltInCategory.OST_Rooms);
            if (kind == "space" || kind == "all") cats.Add(BuiltInCategory.OST_MEPSpaces);
            if (cats.Count == 0)
                throw new ArgumentException($"Unsupported spatial kind '{kind}'. Use 'room', 'space', or 'all'.");

            foreach (var cat in cats)
            {
                var elems = new FilteredElementCollector(doc)
                    .OfCategory(cat)
                    .WhereElementIsNotElementType()
                    .OfType<SpatialElement>();

                foreach (var se in elems)
                {
                    if (placedOnly && (se.Area <= 1e-6 || se.Location == null))
                        continue;
                    if (filterIds.Count > 0 && !filterIds.Contains(se.Id.GetValue()))
                        continue;
                    if (resolvedLevel != null && se.LevelId != resolvedLevel.Id)
                        continue;
                    if (!string.IsNullOrWhiteSpace(nameContains) &&
                        (se.Name ?? string.Empty).IndexOf(nameContains.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    list.Add(se);
                }
            }

            return list
                .OrderBy(s => (doc.GetElement(s.LevelId) as Level)?.Elevation ?? 0.0)
                .ThenBy(s => s.Number ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(s => s.Id.GetValue())
                .ToList();
        }

        public static Dictionary<string, string> ExtractParameters(Element elem, JToken paramNamesToken)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var requested = new List<string>();
            if (paramNamesToken is JArray arr)
            {
                foreach (var tok in arr)
                {
                    var s = tok?.Value<string>()?.Trim();
                    if (!string.IsNullOrWhiteSpace(s)) requested.Add(s);
                }
            }

            if (requested.Count > 0)
            {
                foreach (var name in requested)
                {
                    var p = elem.LookupParameter(name);
                    if (p != null && p.HasValue)
                        dict[name] = FormatParamValue(p);
                }
                return dict;
            }

            // Default compliance-relevant parameters
            string[] defaults =
            {
                "Occupancy", "Department", "Comments", "Finish",
                "Room Capacity", "FACTOR", "Fire Rating",
                "MIN. NO. OF EXIT DOORS OR EXIT ROUTES REQUIRED",
                "MIN. NO. OF EXIT DOORS OR EXIT ROUTES PROVIDED",
                "MIN. WIDTH OF EACH (mm) EXIT DOOR REQUIRED",
                "MIN. WIDTH OF EACH (mm) EXIT DOOR PROVIDED"
            };

            foreach (var name in defaults)
            {
                var p = elem.LookupParameter(name);
                if (p != null && p.HasValue)
                {
                    string v = FormatParamValue(p);
                    if (!string.IsNullOrWhiteSpace(v))
                        dict[name] = v;
                }
            }

            return dict;
        }

        public static string FormatParamValue(Parameter p)
        {
            if (p == null || !p.HasValue) return string.Empty;
            if (p.StorageType == StorageType.String)
                return p.AsString() ?? string.Empty;
            string vs = p.AsValueString();
            if (!string.IsNullOrWhiteSpace(vs)) return vs;
            switch (p.StorageType)
            {
                case StorageType.Integer: return p.AsInteger().ToString();
                case StorageType.Double: return Math.Round(p.AsDouble(), 4).ToString();
                case StorageType.ElementId: return p.AsElementId().GetValue().ToString();
                default: return string.Empty;
            }
        }

        public static double? TryGetDoorLengthParamMm(FamilyInstance door, params string[] names)
        {
            foreach (var name in names)
            {
                Parameter p = door.LookupParameter(name) ?? door.Symbol?.LookupParameter(name);
                if (p != null && p.HasValue && p.StorageType == StorageType.Double)
                {
                    double val = p.AsDouble();
                    if (val > 1e-6) return RouteAnalysisHelpers.FeetToMm(val);
                }
            }
            return null;
        }

        public static List<Solid> ExtractSolids(Element elem, Options opt)
        {
            var solids = new List<Solid>();
            if (elem == null) return solids;

            GeometryElement geom = null;
            try { geom = elem.get_Geometry(opt); } catch { }
            if (geom == null) return solids;

            CollectSolidsRecursive(geom, Transform.Identity, solids);
            return solids;
        }

        private static void CollectSolidsRecursive(GeometryElement geom, Transform transform, List<Solid> output)
        {
            foreach (GeometryObject obj in geom)
            {
                if (obj is Solid s && s.Volume > 1e-6 && s.Faces.Size > 0)
                {
                    output.Add(transform.IsIdentity ? s : SolidUtils.CreateTransformed(s, transform));
                }
                else if (obj is GeometryInstance gi)
                {
                    var instGeom = gi.GetInstanceGeometry();
                    if (instGeom != null)
                        CollectSolidsRecursive(instGeom, transform, output);
                }
            }
        }

        public static List<XYZ> SampleSolidPoints(List<Solid> solids, double maxStepFeet = 1.0, int maxPoints = 600)
        {
            var pts = new List<XYZ>();
            if (solids == null || solids.Count == 0) return pts;

            foreach (var s in solids)
            {
                foreach (Face f in s.Faces)
                {
                    Mesh mesh = null;
                    try { mesh = f.Triangulate(0.35); } catch { }
                    if (mesh == null) continue;

                    for (int i = 0; i < mesh.Vertices.Count; i++)
                        pts.Add(mesh.Vertices[i]);

                    // Add triangle centroids for large faces so long spans are well covered.
                    for (int t = 0; t < mesh.NumTriangles; t++)
                    {
                        var tri = mesh.get_Triangle(t);
                        var v0 = tri.get_Vertex(0);
                        var v1 = tri.get_Vertex(1);
                        var v2 = tri.get_Vertex(2);
                        double maxEdge = Math.Max(v0.DistanceTo(v1), Math.Max(v1.DistanceTo(v2), v2.DistanceTo(v0)));
                        if (maxEdge > maxStepFeet)
                            pts.Add((v0 + v1 + v2) / 3.0);
                    }
                }
            }

            if (pts.Count <= maxPoints) return pts;

            // Uniform stride downsample to stay fast on complex families.
            var sampled = new List<XYZ>(maxPoints);
            double step = (double)pts.Count / maxPoints;
            for (int i = 0; i < maxPoints; i++)
                sampled.Add(pts[(int)(i * step)]);
            return sampled;
        }

        public static Color ParseRgbColor(JToken token, Color fallback)
        {
            if (token == null) return fallback;
            if (token is JArray arr && arr.Count >= 3)
            {
                byte r = (byte)Math.Max(0, Math.Min(255, arr[0].Value<int>()));
                byte g = (byte)Math.Max(0, Math.Min(255, arr[1].Value<int>()));
                byte b = (byte)Math.Max(0, Math.Min(255, arr[2].Value<int>()));
                return new Color(r, g, b);
            }
            if (token.Type == JTokenType.String)
            {
                string hex = token.Value<string>().Trim().TrimStart('#');
                if (hex.Length == 6 &&
                    byte.TryParse(hex.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
                    byte.TryParse(hex.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
                    byte.TryParse(hex.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
                {
                    return new Color(r, g, b);
                }
            }
            return fallback;
        }
    }

    /// <summary>
    /// Pillar 1: Extract SpatialElement (Room / Space) boundaries, segments, bounding elements, and compliance parameters.
    /// </summary>
    public class GetSpatialBoundariesEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Get Spatial Boundaries";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            var elements = SpatialComplianceHelpers.CollectSpatialElements(doc, Parameters, out Level resolvedLevel);
            var boundaryLoc = SpatialComplianceHelpers.ParseBoundaryLocation(Parameters["boundaryLocation"]?.Value<string>());
            bool includeSegments = Parameters["includeSegments"]?.Value<bool>() ?? true;
            bool includeVertices = Parameters["includeVertices"]?.Value<bool>() ?? true;
            int limit = Parameters["limit"]?.Value<int?>() ?? 200;
            if (limit <= 0) limit = 200;

            var bOpts = new SpatialElementBoundaryOptions
            {
                SpatialElementBoundaryLocation = boundaryLoc
            };

            var items = new List<object>();
            foreach (var se in elements.Take(limit))
            {
                var lvl = doc.GetElement(se.LevelId) as Level;
                var bb = se.get_BoundingBox(null);
                var locPt = (se.Location as LocationPoint)?.Point;
                double volumeCuFt = 0.0;
                double unboundedHeightFt = 0.0;
                if (se is Room rm)
                {
                    volumeCuFt = rm.Volume;
                    unboundedHeightFt = rm.UnboundedHeight;
                }
                else if (se is Space sp)
                {
                    volumeCuFt = sp.Volume;
                    unboundedHeightFt = sp.UnboundedHeight;
                }

                var loopsOut = new List<object>();
                var boundaryLoops = se.GetBoundarySegments(bOpts);
                if (boundaryLoops != null)
                {
                    for (int li = 0; li < boundaryLoops.Count; li++)
                    {
                        var segs = boundaryLoops[li];
                        var verticesMm = new List<object>();
                        var segsOut = new List<object>();

                        foreach (var seg in segs)
                        {
                            var curve = seg.GetCurve();
                            if (curve == null) continue;
                            var p0 = curve.GetEndPoint(0);
                            var p1 = curve.GetEndPoint(1);
                            if (includeVertices)
                                verticesMm.Add(RouteAnalysisHelpers.PointToMmObj(p0));

                            if (includeSegments)
                            {
                                var hostId = seg.ElementId;
                                Element hostElem = (hostId != null && hostId != ElementId.InvalidElementId)
                                    ? doc.GetElement(hostId)
                                    : null;
                                bool isSepLine = hostElem?.Category?.Id.GetIntValue() == (int)BuiltInCategory.OST_RoomSeparationLines
                                    || hostElem?.Category?.Id.GetIntValue() == (int)BuiltInCategory.OST_MEPSpaceSeparationLines;
                                bool isLink = seg.LinkElementId != null && seg.LinkElementId != ElementId.InvalidElementId;

                                segsOut.Add(new
                                {
                                    elementId = hostId?.GetValue(),
                                    linkElementId = isLink ? seg.LinkElementId.GetValue() : (long?)null,
                                    category = hostElem?.Category?.Name ?? string.Empty,
                                    elementName = hostElem?.Name ?? string.Empty,
                                    isSeparationLine = isSepLine,
                                    lengthMm = RouteAnalysisHelpers.FeetToMm(curve.Length),
                                    startMm = RouteAnalysisHelpers.PointToMmObj(p0),
                                    endMm = RouteAnalysisHelpers.PointToMmObj(p1)
                                });
                            }
                        }

                        loopsOut.Add(new
                        {
                            loopIndex = li,
                            isOuter = li == 0,
                            vertexCount = verticesMm.Count,
                            verticesMm = includeVertices ? verticesMm : null,
                            segmentCount = segsOut.Count,
                            segments = includeSegments ? segsOut : null
                        });
                    }
                }

                items.Add(new
                {
                    id = se.Id.GetValue(),
                    kind = se is Space ? "space" : "room",
                    number = se.Number ?? string.Empty,
                    name = se.Name ?? string.Empty,
                    levelId = lvl?.Id.GetValue(),
                    levelName = lvl?.Name ?? string.Empty,
                    levelElevationMm = lvl != null ? RouteAnalysisHelpers.FeetToMm(lvl.Elevation) : (double?)null,
                    areaM2 = SpatialComplianceHelpers.SqFtToM2(se.Area),
                    perimeterMm = RouteAnalysisHelpers.FeetToMm(se.Perimeter),
                    unboundedHeightMm = RouteAnalysisHelpers.FeetToMm(unboundedHeightFt),
                    volumeM3 = SpatialComplianceHelpers.CuFtToM3(volumeCuFt),
                    locationMm = RouteAnalysisHelpers.PointToMmObj(locPt),
                    bboxMm = bb != null ? new
                    {
                        min = RouteAnalysisHelpers.PointToMmObj(bb.Min),
                        max = RouteAnalysisHelpers.PointToMmObj(bb.Max)
                    } : null,
                    parameters = SpatialComplianceHelpers.ExtractParameters(se, Parameters["parameterNames"]),
                    loopCount = loopsOut.Count,
                    loops = loopsOut
                });
            }

            return new AIResult<object>
            {
                Success = true,
                Message = $"Extracted boundaries for {items.Count} of {elements.Count} spatial element(s).",
                Response = new
                {
                    levelName = resolvedLevel?.Name,
                    boundaryLocation = boundaryLoc.ToString(),
                    totalCount = elements.Count,
                    returnedCount = items.Count,
                    elements = items
                }
            };
        }
    }

    /// <summary>
    /// Pillar 3: Build Room-to-Door and Room-to-Room connectivity & egress adjacency graph.
    /// </summary>
    public class BuildSpatialAdjacencyGraphEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Build Spatial Adjacency Graph";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            var spatialElems = SpatialComplianceHelpers.CollectSpatialElements(doc, Parameters, out Level resolvedLevel);
            var rooms = spatialElems.OfType<Room>().ToList();
            var roomById = rooms.ToDictionary(r => r.Id.GetValue(), r => r);

            bool includeSharedWalls = Parameters["includeSharedWalls"]?.Value<bool>() ?? true;
            double? minExitSeparationMm = Parameters["minExitSeparationMm"]?.Value<double?>();
            var openCirculationKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "CORRIDOR", "HALL", "ENT HALL", "LOBBY", "FLL", "FOYER", "ACTIVITY AREA", "RECEPTION", "PASSAGE", "CIRCULATION"
            };

            // 1. Collect Doors (filtered by level if resolvedLevel is set)
            var allDoors = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Doors)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>()
                .ToList();

            var phase = doc.Phases.Size > 0 ? doc.Phases.get_Item(doc.Phases.Size - 1) : null;
            var doorEdges = new List<object>();
            var doorsByRoom = rooms.ToDictionary(r => r.Id.GetValue(), _ => new List<long>());
            var exitDoorsByRoom = rooms.ToDictionary(r => r.Id.GetValue(), _ => new List<long>());
            var neighborRoomsByDoor = rooms.ToDictionary(r => r.Id.GetValue(), _ => new List<long?>()); // null = exterior/unroomed corridor
            var doorCoords = new Dictionary<long, XYZ>();

            foreach (var door in allDoors)
            {
                var dLvl = doc.GetElement(door.LevelId) as Level;
                var bb = door.get_BoundingBox(null);
                var locPt = (door.Location as LocationPoint)?.Point;
                XYZ pt = locPt ?? (bb != null ? new XYZ((bb.Min.X + bb.Max.X) * 0.5, (bb.Min.Y + bb.Max.Y) * 0.5, bb.Min.Z) : null);
                if (pt == null) continue;

                if (resolvedLevel != null)
                {
                    bool levelMatch = (dLvl != null && dLvl.Id == resolvedLevel.Id)
                        || Math.Abs(pt.Z - resolvedLevel.Elevation) <= 3.5; // within ~1.0m of level
                    if (!levelMatch) continue;
                }

                string fam = door.Symbol?.FamilyName ?? string.Empty;
                string typ = door.Symbol?.Name ?? string.Empty;
                bool isLiftOrAccess = fam.IndexOf("Lift", StringComparison.OrdinalIgnoreCase) >= 0
                    || fam.IndexOf("Access", StringComparison.OrdinalIgnoreCase) >= 0
                    || fam.IndexOf("ETY", StringComparison.OrdinalIgnoreCase) >= 0
                    || typ.IndexOf("Lift", StringComparison.OrdinalIgnoreCase) >= 0;

                Room fromRm = null, toRm = null;
                try { fromRm = phase != null ? door.get_FromRoom(phase) : door.FromRoom; } catch { }
                try { toRm = phase != null ? door.get_ToRoom(phase) : door.ToRoom; } catch { }

                // Geometric ±FacingOrientation fallback (crucial for curtain-wall doors & unroomed corridors!)
                var facing = door.FacingOrientation ?? XYZ.BasisY;
                double probeZ = (dLvl?.Elevation ?? pt.Z) + 3.0;
                Room rPlus = null, rMinus = null;
                foreach (double offsetFt in new[] { 1.8, 2.8, 3.8 })
                {
                    if (rPlus == null)
                    {
                        var p = new XYZ(pt.X + facing.X * offsetFt, pt.Y + facing.Y * offsetFt, probeZ);
                        try { rPlus = doc.GetRoomAtPoint(p); } catch { }
                    }
                    if (rMinus == null)
                    {
                        var p = new XYZ(pt.X - facing.X * offsetFt, pt.Y - facing.Y * offsetFt, probeZ);
                        try { rMinus = doc.GetRoomAtPoint(p); } catch { }
                    }
                }

                long? roomAId = (fromRm != null && roomById.ContainsKey(fromRm.Id.GetValue())) ? fromRm.Id.GetValue()
                    : (rPlus != null && roomById.ContainsKey(rPlus.Id.GetValue()) ? rPlus.Id.GetValue() : (long?)null);
                long? roomBId = (toRm != null && roomById.ContainsKey(toRm.Id.GetValue()) && toRm.Id.GetValue() != roomAId) ? toRm.Id.GetValue()
                    : (rMinus != null && roomById.ContainsKey(rMinus.Id.GetValue()) && rMinus.Id.GetValue() != roomAId ? rMinus.Id.GetValue() : (long?)null);

                if (roomAId == null && roomBId == null && resolvedLevel != null)
                    continue; // Door doesn't touch any room on this level (e.g., site gate)

                double? widthMm = SpatialComplianceHelpers.TryGetDoorLengthParamMm(door, "Width", "Rough Width")
                    ?? (door.Symbol?.get_Parameter(BuiltInParameter.DOOR_WIDTH) is Parameter wp && wp.HasValue ? RouteAnalysisHelpers.FeetToMm(wp.AsDouble()) : (double?)null);
                double? heightMm = SpatialComplianceHelpers.TryGetDoorLengthParamMm(door, "Height", "Rough Height")
                    ?? (door.Symbol?.get_Parameter(BuiltInParameter.DOOR_HEIGHT) is Parameter hp && hp.HasValue ? RouteAnalysisHelpers.FeetToMm(hp.AsDouble()) : (double?)null);
                double? clearWidthMm = SpatialComplianceHelpers.TryGetDoorLengthParamMm(door, "MOE Width", "Clear Width", "Clear Opening Width") ?? widthMm;
                string fireRating = door.LookupParameter("Fire Rating")?.AsString()
                    ?? door.Symbol?.LookupParameter("Fire Rating")?.AsString()
                    ?? string.Empty;

                // Estimate swing direction from bbox center offset relative to insertion point along facing.
                string swingDirection = "unknown";
                if (locPt != null && bb != null)
                {
                    double cx = (bb.Min.X + bb.Max.X) * 0.5;
                    double cy = (bb.Min.Y + bb.Max.Y) * 0.5;
                    double dot = (cx - locPt.X) * facing.X + (cy - locPt.Y) * facing.Y;
                    if (Math.Abs(dot) > 0.02)
                        swingDirection = dot > 0 ? "+facing" : "-facing";
                }

                long did = door.Id.GetValue();
                doorCoords[did] = pt;

                if (roomAId.HasValue)
                {
                    doorsByRoom[roomAId.Value].Add(did);
                    if (!isLiftOrAccess)
                    {
                        exitDoorsByRoom[roomAId.Value].Add(did);
                        neighborRoomsByDoor[roomAId.Value].Add(roomBId);
                    }
                }
                if (roomBId.HasValue)
                {
                    doorsByRoom[roomBId.Value].Add(did);
                    if (!isLiftOrAccess)
                    {
                        exitDoorsByRoom[roomBId.Value].Add(did);
                        neighborRoomsByDoor[roomBId.Value].Add(roomAId);
                    }
                }

                doorEdges.Add(new
                {
                    doorId = did,
                    familyName = fam,
                    typeName = typ,
                    isLiftOrAccess,
                    levelName = dLvl?.Name ?? string.Empty,
                    widthMm,
                    clearWidthMm,
                    heightMm,
                    fireRating,
                    locationMm = RouteAnalysisHelpers.PointToMmObj(pt),
                    facing = new { x = Math.Round(facing.X, 3), y = Math.Round(facing.Y, 3) },
                    swingDirection,
                    roomAId,
                    roomAName = roomAId.HasValue ? roomById[roomAId.Value].Name : "CORRIDOR/EXTERIOR",
                    roomBId,
                    roomBName = roomBId.HasValue ? roomById[roomBId.Value].Name : "CORRIDOR/EXTERIOR"
                });
            }

            // 2. Shared-boundary Room-to-Room Adjacency via BoundarySegment.ElementId
            var sharedBoundaryEdges = new List<object>();
            if (includeSharedWalls)
            {
                var bOpts = new SpatialElementBoundaryOptions { SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish };
                var wallToRooms = new Dictionary<long, List<(long roomId, double lengthFt)>>();

                foreach (var rm in rooms)
                {
                    var loops = rm.GetBoundarySegments(bOpts);
                    if (loops == null) continue;
                    var perWall = new Dictionary<long, double>();
                    foreach (var loop in loops)
                    {
                        foreach (var seg in loop)
                        {
                            if (seg.ElementId == null || seg.ElementId == ElementId.InvalidElementId) continue;
                            long wid = seg.ElementId.GetValue();
                            double len = seg.GetCurve()?.Length ?? 0.0;
                            perWall[wid] = perWall.TryGetValue(wid, out double prev) ? prev + len : len;
                        }
                    }
                    foreach (var kv in perWall)
                    {
                        if (!wallToRooms.TryGetValue(kv.Key, out var lst))
                        {
                            lst = new List<(long, double)>();
                            wallToRooms[kv.Key] = lst;
                        }
                        lst.Add((rm.Id.GetValue(), kv.Value));
                    }
                }

                var seenPairs = new HashSet<string>();
                foreach (var kv in wallToRooms)
                {
                    if (kv.Value.Count < 2) continue;
                    var hostElem = doc.GetElement(ElementIdExtensions.CreateId(kv.Key));
                    bool isSep = hostElem?.Category?.Id.GetIntValue() == (int)BuiltInCategory.OST_RoomSeparationLines;
                    string fireRating = hostElem?.LookupParameter("Fire Rating")?.AsString()
                        ?? (hostElem != null ? doc.GetElement(hostElem.GetTypeId())?.LookupParameter("Fire Rating")?.AsString() : null)
                        ?? string.Empty;

                    for (int a = 0; a < kv.Value.Count; a++)
                    {
                        for (int b = a + 1; b < kv.Value.Count; b++)
                        {
                            long ra = Math.Min(kv.Value[a].roomId, kv.Value[b].roomId);
                            long rb = Math.Max(kv.Value[a].roomId, kv.Value[b].roomId);
                            if (ra == rb) continue;
                            string key = $"{ra}:{rb}:{kv.Key}";
                            if (!seenPairs.Add(key)) continue;

                            double sharedFt = Math.Min(kv.Value[a].lengthFt, kv.Value[b].lengthFt);
                            sharedBoundaryEdges.Add(new
                            {
                                roomAId = ra,
                                roomAName = roomById[ra].Name,
                                roomBId = rb,
                                roomBName = roomById[rb].Name,
                                boundaryElementId = kv.Key,
                                boundaryCategory = hostElem?.Category?.Name ?? string.Empty,
                                boundaryName = hostElem?.Name ?? string.Empty,
                                isSeparationLine = isSep,
                                fireRating,
                                sharedLengthMm = RouteAnalysisHelpers.FeetToMm(sharedFt)
                            });
                        }
                    }
                }
            }

            // 3. Build Nodes & Compliance Flags (zero-door, single-door, inner-room, exit door separation)
            var nodes = new List<object>();
            var zeroDoorRoomIds = new List<long>();
            var singleDoorRoomIds = new List<long>();
            var innerRoomIds = new List<long>();
            var failedExitSeparation = new List<object>();

            foreach (var rm in rooms)
            {
                long rid = rm.Id.GetValue();
                var lvl = doc.GetElement(rm.LevelId) as Level;
                var exitIds = exitDoorsByRoom[rid];
                var neighbors = neighborRoomsByDoor[rid];
                bool isOpenCirc = openCirculationKeywords.Any(k => (rm.Name ?? string.Empty).IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);

                bool isInnerRoom = false;
                if (exitIds.Count > 0 && !isOpenCirc)
                {
                    // Inner room if EVERY exit door leads only to another enclosed non-circulation room.
                    isInnerRoom = neighbors.All(nId =>
                        nId.HasValue &&
                        !openCirculationKeywords.Any(k => (roomById[nId.Value].Name ?? string.Empty).IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0));
                }

                if (exitIds.Count == 0 && !isOpenCirc) zeroDoorRoomIds.Add(rid);
                if (exitIds.Count == 1 && !isOpenCirc) singleDoorRoomIds.Add(rid);
                if (isInnerRoom) innerRoomIds.Add(rid);

                double? maxDoorSepMm = null;
                if (exitIds.Count >= 2)
                {
                    double maxFt = 0.0;
                    for (int i = 0; i < exitIds.Count; i++)
                    {
                        for (int j = i + 1; j < exitIds.Count; j++)
                        {
                            double dFt = doorCoords[exitIds[i]].DistanceTo(doorCoords[exitIds[j]]);
                            if (dFt > maxFt) maxFt = dFt;
                        }
                    }
                    maxDoorSepMm = RouteAnalysisHelpers.FeetToMm(maxFt);
                    if (minExitSeparationMm.HasValue && maxDoorSepMm.Value < minExitSeparationMm.Value)
                    {
                        failedExitSeparation.Add(new
                        {
                            roomId = rid,
                            roomName = rm.Name,
                            exitDoorIds = exitIds,
                            maxDoorSeparationMm = maxDoorSepMm.Value,
                            requiredMm = minExitSeparationMm.Value
                        });
                    }
                }

                nodes.Add(new
                {
                    roomId = rid,
                    number = rm.Number ?? string.Empty,
                    name = rm.Name ?? string.Empty,
                    levelName = lvl?.Name ?? string.Empty,
                    areaM2 = SpatialComplianceHelpers.SqFtToM2(rm.Area),
                    doorCount = doorsByRoom[rid].Count,
                    exitDoorCount = exitIds.Count,
                    exitDoorIds = exitIds,
                    maxDoorSeparationMm = maxDoorSepMm,
                    isOpenCirculation = isOpenCirc,
                    isInnerRoom
                });
            }

            return new AIResult<object>
            {
                Success = true,
                Message = $"Built adjacency graph: {nodes.Count} rooms, {doorEdges.Count} door links, {sharedBoundaryEdges.Count} shared-boundary links.",
                Response = new
                {
                    levelName = resolvedLevel?.Name,
                    summary = new
                    {
                        roomCount = nodes.Count,
                        doorEdgeCount = doorEdges.Count,
                        sharedBoundaryEdgeCount = sharedBoundaryEdges.Count,
                        zeroDoorRoomCount = zeroDoorRoomIds.Count,
                        singleDoorRoomCount = singleDoorRoomIds.Count,
                        innerRoomCount = innerRoomIds.Count,
                        zeroDoorRoomIds,
                        singleDoorRoomIds,
                        innerRoomIds,
                        failedExitSeparation
                    },
                    nodes,
                    doorEdges,
                    sharedBoundaryEdges
                }
            };
        }
    }

    /// <summary>
    /// Pillar 2: Exact 3D Solid/Face & BoundingBox clearance, headroom, separation, and intersection checker.
    /// </summary>
    public class MeasureElementClearanceEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Measure Element Clearance";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            var sourceIds = RouteAnalysisHelpers.ParseLongList(Parameters["sourceElementIds"]);
            var targetIds = RouteAnalysisHelpers.ParseLongList(Parameters["targetElementIds"]);
            if (sourceIds.Count == 0)
                throw new ArgumentException("sourceElementIds requires at least one element ID.");

            string direction = (Parameters["direction"]?.Value<string>() ?? "any").Trim().ToLowerInvariant();
            double searchRadiusMm = Parameters["searchRadiusMm"]?.Value<double?>() ?? 3000.0;
            double searchRadiusFt = RouteAnalysisHelpers.MmToFeet(Math.Max(100.0, searchRadiusMm));
            double? minClearanceMm = Parameters["minClearanceMm"]?.Value<double?>();
            int limitPerSource = Parameters["limitPerSource"]?.Value<int?>() ?? 5;
            if (limitPerSource <= 0) limitPerSource = 5;

            var targetBicSet = new HashSet<int>();
            if (Parameters["targetCategories"] is JArray catArr)
            {
                foreach (var tok in catArr)
                {
                    string raw = tok?.Value<string>()?.Trim();
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    if (Enum.TryParse<BuiltInCategory>(raw, true, out var bic))
                        targetBicSet.Add((int)bic);
                    else
                    {
                        foreach (Category c in doc.Settings.Categories)
                        {
                            if (string.Equals(c.Name, raw, StringComparison.OrdinalIgnoreCase))
                            {
                                targetBicSet.Add(c.Id.GetIntValue());
                                break;
                            }
                        }
                    }
                }
            }

            if (targetIds.Count == 0 && targetBicSet.Count == 0)
                throw new ArgumentException("Provide targetElementIds and/or targetCategories (e.g. ['OST_StructuralFraming', 'OST_Floors', 'OST_StructuralColumns']).");

            var geomOpt = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false };
            var solidCache = new Dictionary<long, List<Solid>>();
            var ptsCache = new Dictionary<long, List<XYZ>>();

            List<Solid> GetSolids(Element e)
            {
                long id = e.Id.GetValue();
                if (!solidCache.TryGetValue(id, out var list))
                {
                    list = SpatialComplianceHelpers.ExtractSolids(e, geomOpt);
                    solidCache[id] = list;
                }
                return list;
            }

            List<XYZ> GetPts(Element e)
            {
                long id = e.Id.GetValue();
                if (!ptsCache.TryGetValue(id, out var list))
                {
                    list = SpatialComplianceHelpers.SampleSolidPoints(GetSolids(e));
                    ptsCache[id] = list;
                }
                return list;
            }

            var explicitTargets = targetIds
                .Select(id => doc.GetElement(ElementIdExtensions.CreateId(id)))
                .Where(e => e != null)
                .ToList();

            var results = new List<object>();
            int failCount = 0;

            foreach (long sid in sourceIds)
            {
                var srcElem = doc.GetElement(ElementIdExtensions.CreateId(sid));
                if (srcElem == null)
                {
                    results.Add(new { sourceId = sid, error = "Element not found." });
                    continue;
                }

                var srcBb = srcElem.get_BoundingBox(null);
                if (srcBb == null)
                {
                    results.Add(new { sourceId = sid, sourceName = srcElem.Name, error = "Element has no bounding box." });
                    continue;
                }

                // Broad-phase candidates via expanded BoundingBoxXYZ
                List<Element> candidates;
                if (explicitTargets.Count > 0)
                {
                    candidates = explicitTargets.Where(t => t.Id.GetValue() != sid).ToList();
                }
                else
                {
                    XYZ minExp = direction == "above"
                        ? new XYZ(srcBb.Min.X - 0.5, srcBb.Min.Y - 0.5, srcBb.Min.Z)
                        : direction == "below"
                            ? new XYZ(srcBb.Min.X - 0.5, srcBb.Min.Y - 0.5, srcBb.Min.Z - searchRadiusFt)
                            : new XYZ(srcBb.Min.X - searchRadiusFt, srcBb.Min.Y - searchRadiusFt, srcBb.Min.Z - searchRadiusFt);

                    XYZ maxExp = direction == "above"
                        ? new XYZ(srcBb.Max.X + 0.5, srcBb.Max.Y + 0.5, srcBb.Max.Z + searchRadiusFt)
                        : direction == "below"
                            ? new XYZ(srcBb.Max.X + 0.5, srcBb.Max.Y + 0.5, srcBb.Max.Z)
                            : new XYZ(srcBb.Max.X + searchRadiusFt, srcBb.Max.Y + searchRadiusFt, srcBb.Max.Z + searchRadiusFt);

                    var bbFilter = new BoundingBoxIntersectsFilter(new Outline(minExp, maxExp));
                    candidates = new FilteredElementCollector(doc)
                        .WherePasses(bbFilter)
                        .WhereElementIsNotElementType()
                        .Where(e => e.Id.GetValue() != sid && e.Category != null && targetBicSet.Contains(e.Category.Id.GetIntValue()))
                        .ToList();
                }

                var srcSolids = GetSolids(srcElem);
                var srcPts = GetPts(srcElem);
                if (srcPts.Count == 0)
                {
                    srcPts = new List<XYZ>
                    {
                        srcBb.Min, srcBb.Max,
                        new XYZ((srcBb.Min.X + srcBb.Max.X) * 0.5, (srcBb.Min.Y + srcBb.Max.Y) * 0.5, (srcBb.Min.Z + srcBb.Max.Z) * 0.5)
                    };
                }

                var pairMatches = new List<(double distFt, object info)>();
                foreach (var tgt in candidates)
                {
                    var tgtBb = tgt.get_BoundingBox(null);
                    if (tgtBb == null) continue;

                    var tgtSolids = GetSolids(tgt);
                    var tgtPts = GetPts(tgt);
                    if (tgtPts.Count == 0)
                        tgtPts = new List<XYZ> { tgtBb.Min, tgtBb.Max };

                    // Check exact solid intersection first (when solids exist)
                    bool intersects = false;
                    if (srcSolids.Count > 0 && tgtSolids.Count > 0)
                    {
                        foreach (var s1 in srcSolids)
                        {
                            foreach (var s2 in tgtSolids)
                            {
                                try
                                {
                                    var inter = BooleanOperationsUtils.ExecuteBooleanOperation(s1, s2, BooleanOperationsType.Intersect);
                                    if (inter != null && inter.Volume > 1e-6)
                                    {
                                        intersects = true;
                                        break;
                                    }
                                }
                                catch { }
                            }
                            if (intersects) break;
                        }
                    }

                    double bestDistFt = double.MaxValue;
                    XYZ bestSrcPt = null;
                    XYZ bestTgtPt = null;

                    if (direction == "above" || direction == "below")
                    {
                        // Vertical clearance: measure Z gap where XY footprints overlap (within 0.25 ft horizontal tolerance)
                        bool xyOverlap = srcBb.Max.X >= tgtBb.Min.X - 0.1 && tgtBb.Max.X >= srcBb.Min.X - 0.1
                            && srcBb.Max.Y >= tgtBb.Min.Y - 0.1 && tgtBb.Max.Y >= srcBb.Min.Y - 0.1;
                        if (!xyOverlap) continue;

                        double sign = direction == "above" ? 1.0 : -1.0;
                        foreach (var sp in srcPts)
                        {
                            foreach (var tp in tgtPts)
                            {
                                double dxy = Math.Sqrt(Math.Pow(sp.X - tp.X, 2) + Math.Pow(sp.Y - tp.Y, 2));
                                if (dxy > 1.2) continue;
                                double dz = (tp.Z - sp.Z) * sign;
                                if (dz >= -0.05 && dz < bestDistFt)
                                {
                                    bestDistFt = Math.Max(0.0, dz);
                                    bestSrcPt = sp;
                                    bestTgtPt = tp;
                                }
                            }
                        }

                        if (bestDistFt == double.MaxValue) continue;
                    }
                    else if (direction == "horizontal")
                    {
                        // Horizontal clearance between elements overlapping in Z
                        if (srcBb.Max.Z < tgtBb.Min.Z - 0.1 || tgtBb.Max.Z < srcBb.Min.Z - 0.1) continue;
                        if (intersects)
                        {
                            bestDistFt = 0.0;
                            bestSrcPt = srcPts[0];
                            bestTgtPt = tgtPts[0];
                        }
                        else
                        {
                            foreach (var sp in srcPts)
                            {
                                foreach (var tp in tgtPts)
                                {
                                    double dxy = Math.Sqrt(Math.Pow(sp.X - tp.X, 2) + Math.Pow(sp.Y - tp.Y, 2));
                                    if (dxy < bestDistFt)
                                    {
                                        bestDistFt = dxy;
                                        bestSrcPt = sp;
                                        bestTgtPt = tp;
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        // General 3D Euclidean minimum distance
                        if (intersects)
                        {
                            bestDistFt = 0.0;
                            bestSrcPt = srcPts[0];
                            bestTgtPt = tgtPts[0];
                        }
                        else
                        {
                            foreach (var sp in srcPts)
                            {
                                foreach (var tp in tgtPts)
                                {
                                    double d = sp.DistanceTo(tp);
                                    if (d < bestDistFt)
                                    {
                                        bestDistFt = d;
                                        bestSrcPt = sp;
                                        bestTgtPt = tp;
                                    }
                                }
                            }
                        }
                    }

                    if (bestDistFt <= searchRadiusFt || intersects)
                    {
                        double distMm = RouteAnalysisHelpers.FeetToMm(bestDistFt);
                        bool? fails = minClearanceMm.HasValue ? (intersects || distMm < minClearanceMm.Value) : (bool?)null;
                        pairMatches.Add((bestDistFt, new
                        {
                            targetId = tgt.Id.GetValue(),
                            targetCategory = tgt.Category?.Name ?? string.Empty,
                            targetName = tgt.Name ?? string.Empty,
                            intersects,
                            clearanceMm = distMm,
                            clearanceM = RouteAnalysisHelpers.FeetToMeters(bestDistFt),
                            failsMinClearance = fails,
                            marginMm = minClearanceMm.HasValue ? Math.Round(distMm - minClearanceMm.Value, 1) : (double?)null,
                            sourcePointMm = RouteAnalysisHelpers.PointToMmObj(bestSrcPt),
                            targetPointMm = RouteAnalysisHelpers.PointToMmObj(bestTgtPt)
                        }));
                    }
                }

                var topMatches = pairMatches
                    .OrderBy(p => p.distFt)
                    .Take(limitPerSource)
                    .Select(p => p.info)
                    .ToList();

                double? minFoundMm = pairMatches.Count > 0 ? RouteAnalysisHelpers.FeetToMm(pairMatches.Min(p => p.distFt)) : (double?)null;
                bool? sourceFails = (minClearanceMm.HasValue && minFoundMm.HasValue) ? (minFoundMm.Value < minClearanceMm.Value) : (bool?)null;
                if (sourceFails == true) failCount++;

                results.Add(new
                {
                    sourceId = sid,
                    sourceCategory = srcElem.Category?.Name ?? string.Empty,
                    sourceName = srcElem.Name ?? string.Empty,
                    candidateCount = candidates.Count,
                    minClearanceFoundMm = minFoundMm,
                    failsMinClearance = sourceFails,
                    closestTargets = topMatches
                });
            }

            return new AIResult<object>
            {
                Success = true,
                Message = $"Measured {direction} clearance for {sourceIds.Count} source element(s); {failCount} below minClearanceMm.",
                Response = new
                {
                    direction,
                    searchRadiusMm,
                    minClearanceMm,
                    sourceCount = sourceIds.Count,
                    failCount,
                    results
                }
            };
        }
    }

    /// <summary>
    /// Pillar 4: Native Revit AVF (SpatialFieldManager + AnalysisResultSchema) compliance heatmap / marker overlay.
    /// </summary>
    public class ShowAnalysisVisualizationEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Show Analysis Visualization";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            View view = ResolveTargetView(doc, Parameters);
            string schemaName = (Parameters["name"]?.Value<string>() ?? "MCP Compliance Analysis").Trim();
            string description = (Parameters["description"]?.Value<string>() ?? "Spatial code compliance analysis results").Trim();
            string unitLabel = (Parameters["unit"]?.Value<string>() ?? "m").Trim();
            string mode = (Parameters["mode"]?.Value<string>() ?? "markers").Trim().ToLowerInvariant();
            string styleName = (Parameters["styleName"]?.Value<string>() ?? $"MCP AVF - {mode}").Trim();
            bool clearExisting = Parameters["clearExisting"]?.Value<bool>() ?? true;
            bool showLegend = Parameters["showLegend"]?.Value<bool>() ?? true;
            bool dryRun = Parameters["dryRun"]?.Value<bool>() ?? false;

            double defaultZFt = (view.GenLevel?.Elevation ?? 0.0) + RouteAnalysisHelpers.MmToFeet(500.0);

            var ptsArr = Parameters["points"] as JArray;
            var faceElemIds = RouteAnalysisHelpers.ParseLongList(Parameters["faceElementIds"]);

            if ((ptsArr == null || ptsArr.Count == 0) && faceElemIds.Count == 0)
                throw new ArgumentException("Provide points[] ({x, y, z?, value}) and/or faceElementIds[] with samples.");

            var xyzList = new List<XYZ>();
            var valList = new List<double>();
            if (ptsArr != null)
            {
                foreach (var item in ptsArr)
                {
                    if (item is JObject obj)
                    {
                        var pt = RouteAnalysisHelpers.ParsePointMm(obj, defaultZFt);
                        double v = obj["value"]?.Value<double>() ?? 0.0;
                        xyzList.Add(pt);
                        valList.Add(v);
                    }
                }
            }

            if (xyzList.Count == 0)
                throw new ArgumentException("At least one valid point with numeric x, y, and value is required.");

            Color minColor = SpatialComplianceHelpers.ParseRgbColor(Parameters["minColor"], new Color(46, 160, 67));   // Green (Pass)
            Color midColor = SpatialComplianceHelpers.ParseRgbColor(Parameters["midColor"], new Color(245, 158, 11));  // Amber (Attention)
            Color maxColor = SpatialComplianceHelpers.ParseRgbColor(Parameters["maxColor"], new Color(220, 38, 38));   // Red (Fail)

            int primitiveCount = 0;
            int totalSamples = 0;
            int schemaIndex = -1;
            long styleIdVal = -1;

            using (var tx = new Transaction(doc, "MCP: Show Analysis Visualization"))
            {
                tx.Start();

                var sfm = SpatialFieldManager.GetSpatialFieldManager(view);
                if (sfm == null)
                    sfm = SpatialFieldManager.CreateSpatialFieldManager(view, 1);

                if (clearExisting)
                    sfm.Clear();

                sfm.ResultsVisibleInView = true;

                // Create or reuse AnalysisDisplayStyle
                var style = FindOrCreateDisplayStyle(doc, styleName, mode, minColor, midColor, maxColor, showLegend);
                styleIdVal = style.Id.GetValue();
                try { view.AnalysisDisplayStyleId = style.Id; } catch { }

                // Register AnalysisResultSchema
                var schema = new AnalysisResultSchema(schemaName, description);
                schema.SetUnits(new List<string> { unitLabel }, new List<double> { 1.0 });
                schema.CurrentUnits = 0;
                schema.AnalysisDisplayStyleId = style.Id;
                schemaIndex = sfm.RegisterResult(schema);

                if (mode == "surface" && faceElemIds.Count > 0)
                {
                    // Project samples onto top planar faces of specified elements via FieldDomainPointsByUV
                    var geomOpt = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
                    foreach (long fid in faceElemIds)
                    {
                        var elem = doc.GetElement(ElementIdExtensions.CreateId(fid));
                        if (elem == null) continue;
                        foreach (var solid in SpatialComplianceHelpers.ExtractSolids(elem, geomOpt))
                        {
                            foreach (Face face in solid.Faces)
                            {
                                var pf = face as PlanarFace;
                                if (pf == null || pf.FaceNormal.Z < 0.85) continue;

                                var uvPts = new List<UV>();
                                var uvVals = new List<ValueAtPoint>();
                                for (int i = 0; i < xyzList.Count; i++)
                                {
                                    var proj = pf.Project(xyzList[i]);
                                    if (proj != null && pf.IsInside(proj.UVPoint))
                                    {
                                        uvPts.Add(proj.UVPoint);
                                        uvVals.Add(new ValueAtPoint(new List<double> { valList[i] }));
                                    }
                                }

                                if (uvPts.Count > 0)
                                {
                                    int idx = sfm.AddSpatialFieldPrimitive(face, Transform.Identity);
                                    sfm.UpdateSpatialFieldPrimitive(idx, new FieldDomainPointsByUV(uvPts), new FieldValues(uvVals), schemaIndex);
                                    primitiveCount++;
                                    totalSamples += uvPts.Count;
                                }
                            }
                        }
                    }
                }

                // Default / fallback: XYZ spatial field primitive (works on any Floor Plan or 3D view!)
                if (primitiveCount == 0)
                {
                    int idx = sfm.AddSpatialFieldPrimitive();
                    var domain = new FieldDomainPointsByXYZ(xyzList);
                    var values = new FieldValues(valList.Select(v => new ValueAtPoint(new List<double> { v })).ToList());
                    sfm.UpdateSpatialFieldPrimitive(idx, domain, values, schemaIndex);
                    primitiveCount = 1;
                    totalSamples = xyzList.Count;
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
                    ? $"Validated AVF overlay '{schemaName}' with {totalSamples} sample(s) (dryRun rolled back)."
                    : $"Displayed AVF overlay '{schemaName}' in view '{view.Name}' ({totalSamples} sample(s), {primitiveCount} primitive(s)).",
                Response = new
                {
                    dryRun,
                    viewId = view.Id.GetValue(),
                    viewName = view.Name,
                    schemaName,
                    schemaIndex,
                    styleId = dryRun ? (long?)null : styleIdVal,
                    mode,
                    unit = unitLabel,
                    primitiveCount,
                    sampleCount = totalSamples,
                    minValue = valList.Min(),
                    maxValue = valList.Max()
                }
            };
        }

        private static View ResolveTargetView(Document doc, JObject parameters)
        {
            long? viewIdVal = parameters["viewId"]?.Value<long?>();
            if (viewIdVal.HasValue && viewIdVal.Value > 0)
            {
                var v = doc.GetElement(ElementIdExtensions.CreateId(viewIdVal.Value)) as View;
                if (v == null || v.IsTemplate)
                    throw new ArgumentException($"View {viewIdVal.Value} is invalid or a template.");
                return v;
            }

            if (parameters["levelId"] != null || parameters["levelName"] != null)
                return RouteAnalysisHelpers.ResolveFloorPlanView(doc, parameters);

            if (doc.ActiveView != null && !doc.ActiveView.IsTemplate)
                return doc.ActiveView;

            throw new ArgumentException("No valid active view. Provide viewId, levelId, or levelName.");
        }

        private static AnalysisDisplayStyle FindOrCreateDisplayStyle(
            Document doc,
            string styleName,
            string mode,
            Color minColor,
            Color midColor,
            Color maxColor,
            bool showLegend)
        {
            var existing = new FilteredElementCollector(doc)
                .OfClass(typeof(AnalysisDisplayStyle))
                .Cast<AnalysisDisplayStyle>()
                .FirstOrDefault(s => string.Equals(s.Name, styleName, StringComparison.OrdinalIgnoreCase));

            var colorSettings = new AnalysisDisplayColorSettings
            {
                MinColor = minColor,
                MaxColor = maxColor,
                ColorSettingsType = AnalysisDisplayStyleColorSettingsType.GradientColor
            };
            colorSettings.SetIntermediateColors(new List<AnalysisDisplayColorEntry>
            {
                new AnalysisDisplayColorEntry(midColor)
            });

            var legendSettings = new AnalysisDisplayLegendSettings
            {
                ShowLegend = showLegend,
                ShowDataName = true,
                ShowDataDescription = true,
                ShowUnits = true,
                NumberOfSteps = 5,
                Rounding = 0.1
            };

            if (existing != null)
            {
                existing.SetColorSettings(colorSettings);
                existing.SetLegendSettings(legendSettings);
                return existing;
            }

            if (mode == "surface")
            {
                var surfSettings = new AnalysisDisplayColoredSurfaceSettings
                {
                    ShowGridLines = false,
                    ShowContourLines = true,
                    Transparency = 20
                };
                return AnalysisDisplayStyle.CreateAnalysisDisplayStyle(doc, styleName, surfSettings, colorSettings, legendSettings);
            }
            else
            {
                var markerSettings = new AnalysisDisplayMarkersAndTextSettings
                {
                    MarkerType = AnalysisDisplayStyleMarkerType.Circle,
                    MarkerSize = 0.025,
                    TextLabelType = AnalysisDisplayStyleMarkerTextLabelType.ShowAll,
                    Rounding = 0.1
                };
                return AnalysisDisplayStyle.CreateAnalysisDisplayStyle(doc, styleName, markerSettings, colorSettings, legendSettings);
            }
        }
    }

    /// <summary>
    /// Clear AVF SpatialFieldManager overlays from a view or all views in the document.
    /// </summary>
    public class ClearAnalysisVisualizationEventHandler : RouteAnalysisEventHandlerBase
    {
        public override string GetName() => "Clear Analysis Visualization";

        protected override AIResult<object> ExecuteCore(UIApplication uiapp, UIDocument uiDoc, Document doc)
        {
            long? viewIdVal = Parameters["viewId"]?.Value<long?>();
            bool allViews = Parameters["allViews"]?.Value<bool>() ?? false;
            bool resetDisplayStyle = Parameters["resetDisplayStyle"]?.Value<bool>() ?? false;

            var targetViews = new List<View>();
            if (allViews)
            {
                targetViews = new FilteredElementCollector(doc)
                    .OfClass(typeof(View))
                    .Cast<View>()
                    .Where(v => !v.IsTemplate)
                    .ToList();
            }
            else if (viewIdVal.HasValue && viewIdVal.Value > 0)
            {
                var v = doc.GetElement(ElementIdExtensions.CreateId(viewIdVal.Value)) as View;
                if (v == null) throw new ArgumentException($"View {viewIdVal.Value} not found.");
                targetViews.Add(v);
            }
            else if (doc.ActiveView != null && !doc.ActiveView.IsTemplate)
            {
                targetViews.Add(doc.ActiveView);
            }

            int clearedCount = 0;
            var clearedViewNames = new List<string>();

            using (var tx = new Transaction(doc, "MCP: Clear Analysis Visualization"))
            {
                tx.Start();
                foreach (var v in targetViews)
                {
                    var sfm = SpatialFieldManager.GetSpatialFieldManager(v);
                    if (sfm != null)
                    {
                        sfm.Clear();
                        sfm.ResultsVisibleInView = false;
                        if (resetDisplayStyle)
                        {
                            try { v.AnalysisDisplayStyleId = ElementId.InvalidElementId; } catch { }
                        }
                        clearedCount++;
                        clearedViewNames.Add(v.Name);
                    }
                }
                tx.Commit();
            }

            return new AIResult<object>
            {
                Success = true,
                Message = $"Cleared analysis visualization from {clearedCount} view(s).",
                Response = new
                {
                    clearedCount,
                    clearedViews = clearedViewNames
                }
            };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI.Selection;
using Autodesk.Revit.DB.Plumbing;
using System.Windows.Interop;


namespace MLEI_Hydraulics
{
    public class AutoTag
    {
        /// <summary>Tags the selected pipes in the active view; vertical pipe tags go in the given direction.</summary>
        public static Result Run(ExternalCommandData commandData, VerticalTagDirection verticalDirection)
        {
            UIDocument uiDoc = commandData.Application.ActiveUIDocument;
            Document doc = uiDoc.Document;

            // Get current selection
            ICollection<ElementId> selectedIds =
                uiDoc.Selection.GetElementIds();

            if (selectedIds.Count == 0)
            {
                TaskDialog.Show("Auto Tag", "Please select one or more pipes first.");
                return Result.Cancelled;
            }

            // Filter selection to pipes only
            List<Pipe> pipes = selectedIds
                .Select(id => doc.GetElement(id))
                .OfType<Pipe>()
                .ToList();

            if (pipes.Count == 0)
            {
                TaskDialog.Show("Auto Tag", "No pipes found in the selection.");
                return Result.Cancelled;
            }

            int taggedCount = 0;

            List<FamilySymbol> pipeTagTypes = GetPipeTagTypes(doc);

            // Use the saved tag types; if one is missing in this project, let the user pick
            AutoTagSettings settings = AutoTagSettings.Load();
            if (IsTagMissing(pipeTagTypes, settings.Horizontal) ||
    IsTagMissing(pipeTagTypes, settings.Sloped) ||
    IsTagMissing(pipeTagTypes, settings.SlopedShort) ||
    IsTagMissing(pipeTagTypes, settings.Vertical) ||
    IsTagMissing(pipeTagTypes, settings.VerticalDomestic) ||
    IsTagMissing(pipeTagTypes, settings.VerticalSanitary) ||
    IsTagMissing(pipeTagTypes, settings.VerticalVent))
            {
                settings = ShowSettingsWindow(commandData, pipeTagTypes, settings);
                if (settings == null)
                    return Result.Cancelled;
            }

            using (Transaction trans = new Transaction(doc, "Auto Tag Pipes"))
            {
                trans.Start();

                FamilySymbol horizontalTagType = FindTagType(pipeTagTypes, settings.Horizontal);
                FamilySymbol slopedTagType = FindTagType(pipeTagTypes, settings.Sloped);
                FamilySymbol slopedShortTagType = FindTagType(pipeTagTypes, settings.SlopedShort);

                VerticalTypes vTypes = new VerticalTypes
                {
                    Other = FindTagType(pipeTagTypes, settings.Vertical),
                    Domestic = FindTagType(pipeTagTypes, settings.VerticalDomestic),
                    Sanitary = FindTagType(pipeTagTypes, settings.VerticalSanitary),
                    Vent = FindTagType(pipeTagTypes, settings.VerticalVent)
                };

                // A loaded but unused tag type can be inactive
                foreach (FamilySymbol s in new[] { horizontalTagType, slopedTagType, slopedShortTagType,
                                   vTypes.Other, vTypes.Domestic, vTypes.Sanitary, vTypes.Vent })
                    if (s != null && !s.IsActive) s.Activate();


                HashSet<ElementId> taggedPipeIds = new HashSet<ElementId>();

                var existingTags = new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .OfClass(typeof(IndependentTag))
                    .Cast<IndependentTag>();

                foreach (IndependentTag tag in existingTags)
                {
                    foreach (LinkElementId taggedId in tag.GetTaggedElementIds())
                    {
                        taggedPipeIds.Add(taggedId.HostElementId);
                    }
                }

                List<VPipe> verticalPipes = new List<VPipe>();

                foreach (Pipe pipe in pipes)
                {
                    if (taggedPipeIds.Contains(pipe.Id))
                        continue;

                    // get the location of the pipe
                    LocationCurve locationCurve =
                        pipe.Location as LocationCurve;

                    if (locationCurve == null)
                        continue;

                    // check the pipe length and only tag if the length is greater than the minimum setting
                    double minLength = UnitUtils.ConvertToInternalUnits(settings.MinimumPipeLength, UnitTypeId.Millimeters);
                    if (locationCurve.Curve.Length < minLength)
                    {
                        continue; // Skip this pipe if it's too short
                    }

                    Curve curve = locationCurve.Curve;

                    // get the pipe's diamter and calculate the offset for the tag

                    double diameter = pipe.Diameter; // Diameter in feet

                    // Find the perpendicular direction to the pipe's curve for the tag offset
                    Line line = curve as Line;

                    // Skip if the curve is not a line (e.g., if it's an arc)
                    if (line == null)
                        continue;

                    XYZ direction = (line.GetEndPoint(1)-line.GetEndPoint(0)).Normalize();
                    // separate horizontal, sloped, and vertical pipes
                    bool isVertical = Math.Abs(direction.Z) > 0.99;
                    double slopedLimitFt = UnitUtils.ConvertToInternalUnits(settings.SlopedLengthLimitMm, UnitTypeId.Millimeters);

                    bool isSloped = Math.Abs(direction.Z) > 0.001 && Math.Abs(direction.Z) < 0.99;



                    FamilySymbol selectedTagType = null;
                    if (!isVertical)
                    {
                        selectedTagType = isSloped
                            ? (curve.Length < slopedLimitFt ? slopedShortTagType : slopedTagType)
                            : horizontalTagType;

                        // (None) chosen for this pipe type: skip quietly
                        if (selectedTagType == null) continue;
                    }

                    // Midpoint of pipe
                    XYZ midPoint = curve.Evaluate(0.5, true);

                    // create a tag for vertical pipe

                    if (isVertical)
                    {
                        FamilySymbol vType = PickVerticalType(doc, pipe, vTypes);
                        if (vType == null) continue;   // nothing to tag with

                        verticalPipes.Add(new VPipe
                        {
                            Pipe = pipe,
                            Pt = midPoint,
                            R = midPoint.DotProduct(doc.ActiveView.RightDirection),
                            U = midPoint.DotProduct(doc.ActiveView.UpDirection),
                            TagType = vType
                        });
                        continue;
                    }

                    // Create a tag for horizontal and sloped pipe
                    try
                    {
                        IndependentTag tag = IndependentTag.Create(
                            doc,
                            doc.ActiveView.Id,
                            new Reference(pipe),
                            false,
                            TagMode.TM_ADDBY_CATEGORY,
                            TagOrientation.Horizontal,
                            midPoint);
                        tag.ChangeTypeId(selectedTagType.Id);
                        taggedCount++;

                        // Calculate tag offset based on pipe diameter and user-configured offset distance
                        // Convert offset from millimeters to internal units (feet)
                        double offsetInFeet = UnitUtils.ConvertToInternalUnits(settings.TagOffsetDistance, UnitTypeId.Millimeters);
                        double moveDistance = diameter + offsetInFeet;

                        // Screen axes of the active view (independent of how the pipe was drawn)
                        XYZ viewRight = doc.ActiveView.RightDirection;
                        XYZ viewUp = doc.ActiveView.UpDirection;

                        // Button direction as signs
                        int sx = (verticalDirection == VerticalTagDirection.UpRight ||
                                  verticalDirection == VerticalTagDirection.DownRight) ? 1 : -1;
                        int sy = (verticalDirection == VerticalTagDirection.UpRight ||
                                  verticalDirection == VerticalTagDirection.UpLeft) ? 1 : -1;

                        // How the pipe runs on screen (sign of the direction doesn't matter, we compare absolute values)
                        double alongRight = Math.Abs(direction.DotProduct(viewRight));
                        double alongUp = Math.Abs(direction.DotProduct(viewUp));

                        XYZ tagOffset;
                        if (alongRight >= alongUp)
                        {
                            // Pipe runs mostly left-right on screen: Up buttons = above, Down buttons = below
                            tagOffset = viewUp * (sy * moveDistance);
                        }
                        else
                        {
                            // Pipe runs mostly up-down on screen: Left buttons = left, Right buttons = right
                            tagOffset = viewRight * (sx * moveDistance);
                        }

                        tag.TagHeadPosition = midPoint + tagOffset;
                    }

                    catch
                    {
                        // Skip any pipe that fails to tag
                    }
                }
                // OLD:  ... verticalTagType, settings.VerticalDirection, ref taggedCount);
                PlaceVerticalTags(doc, doc.ActiveView, verticalPipes, verticalDirection, settings, ref taggedCount);
                trans.Commit();

                
            }

            return Result.Succeeded;
        }
        #region handle vertical pipes
        private class VPipe
        {
            public Pipe Pipe;
            public XYZ Pt;
            public double R;   // position along view right axis
            public double U;   // position along view up axis
            public FamilySymbol TagType;
        }
        private static void PlaceVerticalTags(Document doc, View view, List<VPipe> vPipes,VerticalTagDirection direction, AutoTagSettings settings, ref int taggedCount)
        {
            if (vPipes.Count == 0) return;

            XYZ right = view.RightDirection;
            XYZ up = view.UpDirection;
            double mm = view.Scale * UnitUtils.ConvertToInternalUnits(1, UnitTypeId.Millimeters); // 1 mm on paper, in model feet
            double groupDist = UnitUtils.ConvertToInternalUnits(500, UnitTypeId.Millimeters);      // cluster distance (model)
            double alignTol = UnitUtils.ConvertToInternalUnits(40, UnitTypeId.Millimeters);        // same row/column tolerance (model)

            // Tag size on paper. Adjust to your hex tag.
            const double tagWidthMm = 9.0;
            const double tagHeightMm = 10.4;   // hex pitch: points touch when stacked
            const double sideGapMm = 11.0;     // gap between pipes and the tag block, horizontally
            const double upDownGapMm = 3.0;    // gap between pipes and the tag block, vertically
            const double leaderStubMm = 3.0;

            double W = tagWidthMm * mm;
            double H = tagHeightMm * mm;

            int sx = (direction == VerticalTagDirection.UpRight || direction == VerticalTagDirection.DownRight) ? 1 : -1;
            int sy = (direction == VerticalTagDirection.UpRight || direction == VerticalTagDirection.UpLeft) ? 1 : -1;

            // Cluster pipes: within 500 mm in plan (chained)
            List<List<VPipe>> clusters = new List<List<VPipe>>();
            foreach (VPipe v in vPipes)
            {
                List<VPipe> merged = new List<VPipe> { v };
                for (int i = clusters.Count - 1; i >= 0; i--)
                {
                    bool near = clusters[i].Any(o => Math.Sqrt(Math.Pow(o.R - v.R, 2) + Math.Pow(o.U - v.U, 2)) <= groupDist);
                    if (near)
                    {
                        merged.AddRange(clusters[i]);
                        clusters.RemoveAt(i);
                    }
                }
                clusters.Add(merged);
            }

            foreach (List<VPipe> cluster in clusters)
            {
                int n = cluster.Count;

                // 1) Grid cell of each pipe, from its position in the view
                int[] col = GroupIndices(cluster.Select(c => c.R).ToList(), alignTol);   // 0 = leftmost
                int[] row = GroupIndices(cluster.Select(c => c.U).ToList(), alignTol);   // 0 = lowest

                // Two pipes in the same cell: push the later one along the vertical direction until free
                HashSet<(int, int)> used = new HashSet<(int, int)>();
                for (int i = 0; i < n; i++)
                {
                    while (!used.Add((col[i], row[i])))
                        row[i] += sy;
                }

                int minRow = row.Min(), minCol = col.Min();
                for (int i = 0; i < n; i++) { row[i] -= minRow; col[i] -= minCol; }
                int nRows = row.Max() + 1, nCols = col.Max() + 1;

                HashSet<(int, int)> occupied = new HashSet<(int, int)>();
                for (int i = 0; i < n; i++) occupied.Add((col[i], row[i]));

                // 2) Where the block sits, relative to the pipes
                double minR = cluster.Min(c => c.R), maxR = cluster.Max(c => c.R);
                double minU = cluster.Min(c => c.U), maxU = cluster.Max(c => c.U);

                double leftEdge = sx > 0 ? minR + sideGapMm * mm : maxR - sideGapMm * mm - nCols * W;
                double bottomEdge = sy > 0 ? maxU + upDownGapMm * mm : minU - upDownGapMm * mm - nRows * H;

                // 3) Tag centres (view coordinates) - same layout as the pipes
                double[] headR = new double[n], headU = new double[n];
                for (int i = 0; i < n; i++)
                {
                    headR[i] = leftEdge + (col[i] + 0.5) * W;
                    headU[i] = bottomEdge + (row[i] + 0.5) * H;
                }

                // 4) Create tags (no leader) and regenerate
                List<IndependentTag> tags = new List<IndependentTag>();
                foreach (VPipe v in cluster)
                {
                    IndependentTag t = IndependentTag.Create(doc, v.TagType.Id, view.Id, new Reference(v.Pipe),false, TagOrientation.Horizontal, v.Pt);
                    tags.Add(t);
                }
                doc.Regenerate();

                // 5) Leader tag: the one closest to its own pipe, with a free side facing that pipe
                int leaderIdx = -1;
                for (int pass = 0; pass < 2 && leaderIdx < 0; pass++)
                {
                    double best = double.MaxValue;
                    for (int i = 0; i < n; i++)
                    {
                        int side = cluster[i].R < headR[i] ? -1 : 1;
                        if (pass == 0 && occupied.Contains((col[i] + side, row[i]))) continue;

                        double dist = Math.Sqrt(Math.Pow(headR[i] - cluster[i].R, 2) + Math.Pow(headU[i] - cluster[i].U, 2));
                        if (dist < best) { best = dist; leaderIdx = i; }
                    }
                }

                tags[leaderIdx].HasLeader = true;
                tags[leaderIdx].LeaderEndCondition = LeaderEndCondition.Attached;
                doc.Regenerate();

                // 6) Move tags to their cells
                XYZ basePt = cluster[0].Pt;
                double baseR = cluster[0].R, baseU = cluster[0].U;
                List<XYZ> heads = new List<XYZ>();
                for (int i = 0; i < n; i++)
                {
                    XYZ head = basePt + right * (headR[i] - baseR) + up * (headU[i] - baseU);
                    heads.Add(head);
                    tags[i].TagHeadPosition = head;
                }
                doc.Regenerate();

                // 7) Leader elbow: short horizontal run into the tag edge that faces the pipe
                int leaderSide = cluster[leaderIdx].R < headR[leaderIdx] ? -1 : 1;
                XYZ elbow = heads[leaderIdx] + right * (leaderSide * (W / 2.0 + leaderStubMm * mm));
                tags[leaderIdx].SetLeaderElbow(new Reference(cluster[leaderIdx].Pipe), elbow);

                taggedCount += n;
            }
        }

        /// <summary>Groups sorted values: a gap bigger than tol starts a new group. Returns the group number per value (0 = smallest).</summary>
        private static int[] GroupIndices(List<double> values, double tol)
        {
            int n = values.Count;
            List<int> order = Enumerable.Range(0, n).OrderBy(i => values[i]).ToList();
            int[] result = new int[n];
            int g = 0;
            for (int k = 0; k < n; k++)
            {
                if (k > 0 && values[order[k]] - values[order[k - 1]] > tol) g++;
                result[order[k]] = g;
            }
            return result;
        }
        #endregion

        #region helper methods

        /// <summary>True when a tag type is chosen (not None) but doesn't exist in this project.</summary>
        private static bool IsTagMissing(IEnumerable<FamilySymbol> types, TagTypeRef r)
            => r == null || (!r.IsNone && FindTagType(types, r) == null);

        private static FamilySymbol FindTagType(IEnumerable<FamilySymbol> types, TagTypeRef r)
        {
            if (r == null) return null;
            return types.FirstOrDefault(x => x.FamilyName == r.FamilyName && x.Name == r.TypeName);
        }
        internal static List<FamilySymbol> GetPipeTagTypes(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Where(x => x.Category != null && x.Category.Id.Value == (int)BuiltInCategory.OST_PipeTags)
                .ToList();
        }

        /// <summary>Shows the settings window. Returns the saved choices, or null if cancelled.</summary>
        internal static AutoTagSettings ShowSettingsWindow(
            ExternalCommandData commandData, IEnumerable<FamilySymbol> pipeTagTypes, AutoTagSettings current)
        {
            AutoTagWindow window = new AutoTagWindow(
                pipeTagTypes.Select(s => new TagTypeRef(s.FamilyName, s.Name)),
                current);
            new WindowInteropHelper(window).Owner = commandData.Application.MainWindowHandle;

            if (window.ShowDialog() != true)
                return null;

            AutoTagSettings chosen = window.ChosenSettings;
            chosen.Save();
            return chosen;
        }
        private class VerticalTypes
        {
            public FamilySymbol Domestic, Sanitary, Vent, Other;
        }

        /// <summary>Chooses the vertical tag type from the pipe's system classification.
        /// Returns null when that classification is set to (None), so the pipe is not tagged.</summary>
        private static FamilySymbol PickVerticalType(Document doc, Pipe pipe, VerticalTypes t)
        {
            Parameter p = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM);
            ElementId id = p?.AsElementId();
            PipingSystemType st = (id != null && id != ElementId.InvalidElementId)
                ? doc.GetElement(id) as PipingSystemType
                : null;
            if (st == null) return t.Other;

            switch (st.SystemClassification)
            {
                case MEPSystemClassification.DomesticColdWater:
                case MEPSystemClassification.DomesticHotWater:
                    return t.Domestic;
                case MEPSystemClassification.Sanitary:
                    return t.Sanitary;
                case MEPSystemClassification.Vent:
                    return t.Vent;
                default:
                    return t.Other;
            }
        }
        #endregion
    }

}
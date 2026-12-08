using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MLEI_Hydraulics
{
    [Transaction(TransactionMode.Manual)]
    public class ElbowConvertCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDoc = commandData.Application.ActiveUIDocument;
            Document doc = uiDoc.Document;
            AutoTagSettings settings = AutoTagSettings.Load();
            double middleFt = UnitUtils.ConvertToInternalUnits(settings.ElbowMiddlePipeMm, UnitTypeId.Millimeters);

            // 1) Pre-selected elbows: convert them all in one undo step
            List<FamilyInstance> selected = uiDoc.Selection.GetElementIds()
                .Select(id => doc.GetElement(id))
                .OfType<FamilyInstance>()
                .Where(ElbowConvert.IsNinetyDegreePipeElbow)
                .ToList();

            if (selected.Count > 0)
            {
                List<string> report = new List<string>();
                int ok = 0;
                using (Transaction tx = new Transaction(doc, "Convert 90° elbows to 2x45°"))
                {
                    tx.Start();
                    foreach (FamilyInstance elbow in selected)
                    {
                        string error = ElbowConvert.TryConvert(doc, elbow, middleFt);
                        if (error == null) ok++;
                        else report.Add($"Elbow {elbow.Id.Value}: {error}");
                    }
                    tx.Commit();
                }
                ShowSummary(ok, report);
                return Result.Succeeded;
            }

            // 2) Nothing usable selected: pick one at a time, each click converts immediately, Esc ends
            int converted = 0;
            List<string> problems = new List<string>();
            while (true)
            {
                Reference r;
                try
                {
                    r = uiDoc.Selection.PickObject(ObjectType.Element, new ElbowFilter(),
                        "Pick a 90° pipe elbow to convert (Esc to finish)");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    break;
                }

                FamilyInstance elbow = doc.GetElement(r) as FamilyInstance;
                using (Transaction tx = new Transaction(doc, "Convert 90° elbow to 2x45°"))
                {
                    tx.Start();
                    string error = ElbowConvert.TryConvert(doc, elbow, middleFt);
                    tx.Commit();
                    if (error == null) converted++;
                    else TaskDialog.Show("Elbow convert", error);   // notify immediately, keep picking
                }
            }

            return Result.Succeeded;
        }

        private static void ShowSummary(int ok, List<string> problems)
        {
            string text = $"Converted: {ok}";
            if (problems.Count > 0)
                text += $"\nSkipped: {problems.Count}\n\n" + string.Join("\n", problems);
            TaskDialog.Show("Elbow convert", text);
        }
    }

    internal class ElbowFilter : ISelectionFilter
    {
        public bool AllowElement(Element e) => ElbowConvert.IsNinetyDegreePipeElbow(e);
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    internal static class ElbowConvert
    {
        private const double MinRemainingPipeMm = 20.0;   // shortest visible pipe we accept to leave behind
        private const double MinMiddleMm = 10.0;          // matches the lower limit in the settings window
        private const double MoveToleranceFt = 0.004;     // about 1.2 mm

        public static bool IsNinetyDegreePipeElbow(Element e)
        {
            FamilyInstance fi = e as FamilyInstance;
            if (fi == null || fi.Category == null) return false;
            if ((BuiltInCategory)fi.Category.Id.Value != BuiltInCategory.OST_PipeFitting) return false;

            MechanicalFitting mf = fi.MEPModel as MechanicalFitting;
            if (mf == null || mf.PartType != PartType.Elbow) return false;

            List<Connector> cons = ConnectorsOf(fi);
            if (cons.Count != 2) return false;

            // Connector Z axes point out of the fitting. A 90° elbow gives ~0.
            // Allow about ±10° so bends between a sloped pipe and a vertical pipe count too.
            double dot = cons[0].CoordinateSystem.BasisZ.DotProduct(cons[1].CoordinateSystem.BasisZ);
            return Math.Abs(dot) < 0.18;
        }


        /// <summary>Returns null on success, otherwise the reason it was skipped. Leaves the model untouched on failure.</summary>
        /// <summary>Where two pipe axes meet (or null if they don't lie in one plane).</summary>
        private static XYZ LineIntersection(XYZ p, XYZ u, XYZ q, XYZ v)
        {
            XYZ w0 = p - q;
            double b = u.DotProduct(v);
            double d = u.DotProduct(w0);
            double e = v.DotProduct(w0);
            double denom = 1.0 - b * b;
            if (denom < 1e-6) return null;                 // parallel

            double sc = (b * e - d) / denom;
            double tc = (e - b * d) / denom;
            XYZ a = p + u * sc;
            XYZ c = q + v * tc;
            if (a.DistanceTo(c) > 0.02) return null;       // axes don't meet (~6 mm tolerance)
            return (a + c) * 0.5;
        }

        /// <summary>Returns null on success, otherwise the reason it was skipped. Leaves the model untouched on failure.</summary>
        public static string TryConvert(Document doc, FamilyInstance elbow, double middleLengthFt)
        {
            List<Connector> cons = ConnectorsOf(elbow);
            Connector c1 = cons[0], c2 = cons[1];
            Pipe p1 = ConnectedPipe(c1), p2 = ConnectedPipe(c2);
            if (p1 == null || p2 == null)
                return "both sides of the elbow must be straight pipes.";
            if (Math.Abs(p1.Diameter - p2.Diameter) > 1e-6)
                return "the elbow joins two different pipe sizes.";

            XYZ n1 = c1.CoordinateSystem.BasisZ;   // points away from the elbow, along pipe 1
            XYZ n2 = c2.CoordinateSystem.BasisZ;
            XYZ o1 = c1.Origin, o2 = c2.Origin;

            // Virtual corner where the two pipe axes meet
            XYZ corner = LineIntersection(o1, n1, o2, n2);
            if (corner == null)
                return "the two pipes of this elbow don't meet in one plane.";

            // Real turn angle of this elbow (about 90°, e.g. 93° on a pipe with fall)
            double cosPhi = Math.Max(-1.0, Math.Min(1.0, n1.DotProduct(n2)));
            double deflection = Math.PI - Math.Acos(cosPhi);

            // Setback of this elbow, the bend radius it implies, and the setback of a half-angle bend
            double s = o1.DistanceTo(corner);
            double radius = s / Math.Tan(deflection / 2.0);
            double t = radius * Math.Tan(deflection / 4.0);

            // New bend corners: for 90° this is the same as before, d = (L + 2t) / sqrt(2)
            double k = 2.0 * Math.Cos(deflection / 2.0);
            double d = (middleLengthFt + 2.0 * t) / k;
            XYZ corner1 = corner + n1 * d;
            XYZ corner2 = corner + n2 * d;

            // Far side of each pipe: its connector, the fitting attached there, and where that fitting sits
            XYZ far1Before = FarConnector(p1, corner).Origin;
            XYZ far2Before = FarConnector(p2, corner).Origin;
            Element far1El = ConnectedOwner(FarConnector(p1, corner));
            Element far2El = ConnectedOwner(FarConnector(p2, corner));
            XYZ far1ElCenter = Center(far1El);
            XYZ far2ElCenter = Center(far2El);

            // Which end of each pipe's curve is the one at the elbow (so we never flip the curve)
            bool p1StartIsNear = StartIsNear(p1, o1);
            bool p2StartIsNear = StartIsNear(p2, o2);
            XYZ axisFar1 = AxisEnd(p1, !p1StartIsNear);
            XYZ axisFar2 = AxisEnd(p2, !p2StartIsNear);

            // Visible pipe left after the half-angle elbow takes its setback
            double left1 = (far1Before - corner1).DotProduct(n1) - t;
            double left2 = (far2Before - corner2).DotProduct(n2) - t;
            double minLeft = UnitUtils.ConvertToInternalUnits(MinRemainingPipeMm, UnitTypeId.Millimeters);
            double worst = Math.Min(left1, left2);

            if (worst < minLeft)
            {
                double maxMiddleFt = middleLengthFt + k * (worst - minLeft);
                double maxMiddleMm = UnitUtils.ConvertFromInternalUnits(maxMiddleFt, UnitTypeId.Millimeters);

                if (maxMiddleMm >= MinMiddleMm)
                    return $"not enough pipe length for the current middle pipe length. " +
                           $"A middle pipe of up to {Math.Floor(maxMiddleMm)} mm would fit - lower 'Middle pipe length' in Settings.";
                return "not enough pipe length to convert: the pipe next to this elbow is too short.";
            }

            ElementId systemTypeId = p1.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId();
            ElementId levelId = p1.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM).AsElementId();
            ElementId pipeTypeId = p1.GetTypeId();
            double diameter = p1.Diameter;

            using (SubTransaction st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    doc.Delete(elbow.Id);

                    SetCurve(p1, p1StartIsNear, corner1, axisFar1);
                    SetCurve(p2, p2StartIsNear, corner2, axisFar2);

                    Pipe middle = Pipe.Create(doc, systemTypeId, pipeTypeId, levelId, corner1, corner2);
                    middle.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(diameter);
                    doc.Regenerate();

                    doc.Create.NewElbowFitting(Nearest(p1, corner1), Nearest(middle, corner1));
                    doc.Create.NewElbowFitting(Nearest(middle, corner2), Nearest(p2, corner2));
                    doc.Regenerate();

                    if (!FarSideIntact(p1, far1Before, far1El, far1ElCenter) ||
                        !FarSideIntact(p2, far2Before, far2El, far2ElCenter))
                    {
                        st.RollBack();
                        return "converting would have moved or disconnected a neighbouring fitting, so nothing was changed.";
                    }

                    st.Commit();
                    return null;
                }
                catch (Exception ex)
                {
                    st.RollBack();
                    return "could not convert (" + ex.Message + "). Check the pipe type has a 45° elbow in its routing preferences.";
                }
            }
        }

        // ---------- helpers ----------

        private static List<Connector> ConnectorsOf(FamilyInstance fi)
        {
            ConnectorManager cm = fi.MEPModel?.ConnectorManager;
            return cm == null ? new List<Connector>() : cm.Connectors.Cast<Connector>().ToList();
        }

        private static Pipe ConnectedPipe(Connector c)
        {
            foreach (Connector r in c.AllRefs.Cast<Connector>())
            {
                if (r.Owner is Pipe p) return p;
            }
            return null;
        }

        /// <summary>The element (fitting or pipe) attached to this connector, or null.</summary>
        private static Element ConnectedOwner(Connector c)
        {
            foreach (Connector r in c.AllRefs.Cast<Connector>())
            {
                if (r.Owner != null && r.Owner.Id != c.Owner.Id) return r.Owner;
            }
            return null;
        }

        private static XYZ Center(Element e)
        {
            if (e == null) return null;
            BoundingBoxXYZ bb = e.get_BoundingBox(null);
            return bb == null ? null : (bb.Min + bb.Max) * 0.5;
        }

        /// <summary>The pipe connector farthest from the corner: the real usable end on the far side.</summary>
        private static Connector FarConnector(Pipe pipe, XYZ corner)
        {
            return pipe.ConnectorManager.Connectors.Cast<Connector>()
                .OrderByDescending(c => c.Origin.DistanceTo(corner))
                .First();
        }

        private static Connector Nearest(MEPCurve curve, XYZ point)
        {
            return curve.ConnectorManager.Connectors.Cast<Connector>()
                .OrderBy(c => c.Origin.DistanceTo(point))
                .First();
        }

        /// <summary>True when the start point of the pipe's curve is the end at the elbow.</summary>
        private static bool StartIsNear(Pipe pipe, XYZ elbowConnectorOrigin)
        {
            Curve curve = ((LocationCurve)pipe.Location).Curve;
            return curve.GetEndPoint(0).DistanceTo(elbowConnectorOrigin) <
                   curve.GetEndPoint(1).DistanceTo(elbowConnectorOrigin);
        }

        private static XYZ AxisEnd(Pipe pipe, bool start)
        {
            Curve curve = ((LocationCurve)pipe.Location).Curve;
            return curve.GetEndPoint(start ? 0 : 1);
        }

        /// <summary>Moves the near end of the pipe to newNear, keeping the curve's original direction.</summary>
        private static void SetCurve(Pipe pipe, bool startIsNear, XYZ newNear, XYZ farEnd)
        {
            ((LocationCurve)pipe.Location).Curve = startIsNear
                ? Line.CreateBound(newNear, farEnd)
                : Line.CreateBound(farEnd, newNear);
        }

        /// <summary>True when the pipe's far connector hasn't moved and is still attached to the same, unmoved fitting.</summary>
        private static bool FarSideIntact(Pipe pipe, XYZ farBefore, Element neighbour, XYZ neighbourCenterBefore)
        {
            try
            {
                Connector c = Nearest(pipe, farBefore);
                if (c.Origin.DistanceTo(farBefore) > MoveToleranceFt) return false;

                if (neighbour != null)
                {
                    if (!neighbour.IsValidObject) return false;

                    Element now = ConnectedOwner(c);
                    if (now == null || now.Id != neighbour.Id) return false;

                    XYZ centerNow = Center(neighbour);
                    if (centerNow != null && neighbourCenterBefore != null &&
                        centerNow.DistanceTo(neighbourCenterBefore) > MoveToleranceFt)
                        return false;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
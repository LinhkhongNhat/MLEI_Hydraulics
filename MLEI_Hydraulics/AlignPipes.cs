using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using System;

namespace MLEI_Hydraulics
{
    /// <summary>Pick a reference pipe, then a second pipe. The second pipe is moved onto the reference line
    /// (same slope) or to the crossing point (different slopes). Nothing is trimmed, extended or connected.</summary>
    [Transaction(TransactionMode.Manual)]
    public class AlignPipesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
            => AlignPipes.Run(commandData, false);
    }

    /// <summary>Same as Align pipes, then the second pipe is trimmed or extended to the intersection point.
    /// No fittings are created.</summary>
    [Transaction(TransactionMode.Manual)]
    public class AlignPipesTrimCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
            => AlignPipes.Run(commandData, true);
    }

    internal class PipePickFilter : ISelectionFilter
    {
        public bool AllowElement(Element e) => e is Pipe;
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    internal static class AlignPipes
    {
        private const double ParallelSin = 1e-3;     // |sin(angle)| below this = treated as same slope
        private const double MinLengthFt = 0.01;     // about 3 mm, shortest pipe we leave behind

        public static Result Run(ExternalCommandData commandData, bool trim)
        {
            UIDocument uiDoc = commandData.Application.ActiveUIDocument;
            Document doc = uiDoc.Document;

            Pipe reference, target;
            try
            {
                Reference r1 = uiDoc.Selection.PickObject(ObjectType.Element, new PipePickFilter(),
                    "Pick the reference pipe");
                Reference r2 = uiDoc.Selection.PickObject(ObjectType.Element, new PipePickFilter(),
                    "Pick the pipe to align");
                reference = doc.GetElement(r1) as Pipe;
                target = doc.GetElement(r2) as Pipe;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            if (reference == null || target == null) return Result.Cancelled;

            if (reference.Id == target.Id)
            {
                TaskDialog.Show("Align pipes", "Pick two different pipes.");
                return Result.Cancelled;
            }

            if (target.Pinned)
            {
                TaskDialog.Show("Align pipes", "The second pipe is pinned. Unpin it and try again.");
                return Result.Cancelled;
            }

            Line refLine = (reference.Location as LocationCurve)?.Curve as Line;
            Line tgtLine = (target.Location as LocationCurve)?.Curve as Line;
            if (refLine == null || tgtLine == null)
            {
                TaskDialog.Show("Align pipes", "Both pipes must be straight.");
                return Result.Cancelled;
            }

            XYZ p = refLine.GetEndPoint(0), u = refLine.Direction;
            XYZ q = tgtLine.GetEndPoint(0), v = tgtLine.Direction;
            XYZ w0 = p - q;

            XYZ move;
            XYZ meet = null;   // where the two axes cross after the move (null when parallel)

            if (u.CrossProduct(v).GetLength() < ParallelSin)
            {
                // Same slope: slide the pipe sideways onto the reference line
                move = w0 - u * w0.DotProduct(u);
            }
            else
            {
                // Different slopes: closest points between the two infinite axes,
                // then move the second pipe so its axis passes through the reference axis
                double b = u.DotProduct(v);
                double d = u.DotProduct(w0);
                double e = v.DotProduct(w0);
                double denom = 1.0 - b * b;
                double sc = (b * e - d) / denom;   // along reference
                double tc = (e - b * d) / denom;   // along second pipe
                XYZ onRef = p + u * sc;
                XYZ onTgt = q + v * tc;
                move = onRef - onTgt;
                meet = onRef;
            }

            XYZ s0 = tgtLine.GetEndPoint(0) + move;
            XYZ s1 = tgtLine.GetEndPoint(1) + move;

            string note = null;
            if (trim)
            {
                if (meet == null)
                {
                    note = "The pipes have the same slope, so there is no intersection. The pipe was aligned only.";
                }
                else if (s0.DistanceTo(meet) <= s1.DistanceTo(meet))
                {
                    s0 = meet;   // end nearest the crossing is trimmed or extended to it
                }
                else
                {
                    s1 = meet;
                }
            }

            if (s0.DistanceTo(s1) < MinLengthFt)
            {
                TaskDialog.Show("Align pipes", "The pipe would become too short, so nothing was changed.");
                return Result.Cancelled;
            }

            using (Transaction tx = new Transaction(doc, trim ? "Align pipes + trim/extend" : "Align pipes"))
            {
                tx.Start();
                try
                {
                    ((LocationCurve)target.Location).Curve = Line.CreateBound(s0, s1);
                    tx.Commit();
                }
                catch (Exception ex)
                {
                    tx.RollBack();
                    TaskDialog.Show("Align pipes", "Could not move the pipe: " + ex.Message);
                    return Result.Failed;
                }
            }

            if (note != null) TaskDialog.Show("Align pipes", note);
            return Result.Succeeded;
        }
    }
}
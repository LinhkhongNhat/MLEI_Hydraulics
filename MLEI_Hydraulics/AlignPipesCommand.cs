using System;
using System.Collections.Generic;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace MLEI_Hydraulics
{
    /// <summary>Align only: pipes are aligned and joined with a union or elbow, ends are left where they are.</summary>
    [Transaction(TransactionMode.Manual)]
    public class AlignPipesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
            => AlignPipes.Run(commandData, false);
    }

    /// <summary>Align, then trim/extend both pipes so they meet exactly, then connect.</summary>
    [Transaction(TransactionMode.Manual)]
    public class AlignPipesTrimCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
            => AlignPipes.Run(commandData, true);
    }

    public static class AlignPipes
    {
        // Two directions closer than this (cross product length) count as parallel (~0.06 degrees)
        private const double ParallelTolerance = 1e-3;

        public static Result Run(ExternalCommandData commandData, bool trimExtend)
        {
            UIDocument uiDoc = commandData.Application.ActiveUIDocument;
            Document doc = uiDoc.Document;

            Pipe reference;
            Pipe target;
            try
            {
                Reference r1 = uiDoc.Selection.PickObject(
                    ObjectType.Element, new PipeFilter(), "Select the REFERENCE pipe (stays in place)");
                reference = doc.GetElement(r1) as Pipe;

                Reference r2 = uiDoc.Selection.PickObject(
                    ObjectType.Element, new PipeFilter(), "Select the pipe to ALIGN to the reference");
                target = doc.GetElement(r2) as Pipe;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }

            if (reference == null || target == null)
                return Result.Cancelled;

            if (reference.Id == target.Id)
            {
                TaskDialog.Show("Align Pipes", "Please pick two different pipes.");
                return Result.Cancelled;
            }

            Line line1 = (reference.Location as LocationCurve)?.Curve as Line;
            Line line2 = (target.Location as LocationCurve)?.Curve as Line;
            if (line1 == null || line2 == null)
            {
                TaskDialog.Show("Align Pipes", "Both pipes must be straight pipes.");
                return Result.Cancelled;
            }

            XYZ p1 = line1.GetEndPoint(0);
            XYZ d1 = line1.Direction.Normalize();
            XYZ p2 = line2.GetEndPoint(0);
            XYZ d2 = line2.Direction.Normalize();

            bool parallel = d1.CrossProduct(d2).GetLength() < ParallelTolerance;

            XYZ meet = null;   // where the two centre lines cross (non-parallel only)
            XYZ move = parallel
                ? MoveOntoLine(p1, d1, p2)
                : MoveToIntersect(p1, d1, p2, d2, out meet);

            string note;

            using (Transaction tx = new Transaction(doc, trimExtend ? "Align Pipes (trim/extend)" : "Align Pipes"))
            {
                tx.Start();

                if (move.GetLength() > 1e-6)
                    ElementTransformUtils.MoveElement(doc, target.Id, move);

                doc.Regenerate();

                // Align only: the move above is all that happens. No trim, no fitting, no connection.
                note = trimExtend
                    ? TrimExtendAndConnect(doc, reference, target, parallel, meet)
                    : null;

                tx.Commit();
            }

            if (note != null)
                TaskDialog.Show("Align Pipes", note);

            return Result.Succeeded;
        }

        #region geometry

        /// <summary>Parallel pipes: slide pipe 2 sideways onto the infinite line of pipe 1.</summary>
        private static XYZ MoveOntoLine(XYZ p1, XYZ d1, XYZ p2)
        {
            double t = (p2 - p1).DotProduct(d1);
            XYZ foot = p1 + d1 * t;
            return foot - p2;
        }

        /// <summary>
        /// Non-parallel pipes: shortest translation that makes the two centre lines cross.
        /// Only translates, so the slope of pipe 2 is untouched. 'meet' is the crossing point.
        /// </summary>
        private static XYZ MoveToIntersect(XYZ p1, XYZ d1, XYZ p2, XYZ d2, out XYZ meet)
        {
            XYZ w0 = p1 - p2;
            double b = d1.DotProduct(d2);
            double d = d1.DotProduct(w0);
            double e = d2.DotProduct(w0);
            double denom = 1.0 - b * b;      // d1 and d2 are unit vectors

            double t = (b * e - d) / denom;
            double s = (e - b * d) / denom;

            XYZ q1 = p1 + d1 * t;
            XYZ q2 = p2 + d2 * s;
            meet = q1;                        // after the move, pipe 2's line passes through q1 too
            return q1 - q2;
        }

        #endregion

        #region connect

        /// <summary>Align only: moves the second pipe onto the reference. No trimming, no fitting, no connecting.</summary>
        private static string ConnectOnly(Document doc, Pipe reference, Pipe target, bool parallel)
        {
            Connector c1, c2;
            if (!ClosestFreePair(reference, target, out c1, out c2))
                return "Pipes were aligned, but there is no free pipe end left to connect.";

            try
            {
                if (parallel) doc.Create.NewUnionFitting(c1, c2);
                else doc.Create.NewElbowFitting(c1, c2);
                return null;
            }
            catch (Exception ex)
            {
                return "Pipes were aligned, but the fitting could not be created:\n" + ex.Message;
            }
        }

        /// <summary>Align + trim/extend: both pipe ends are moved to one meeting point, then connected.</summary>
        private static string TrimExtendAndConnect(Document doc, Pipe reference, Pipe target, bool parallel, XYZ meet)
        {
            Connector c1, c2;
            XYZ point;

            if (parallel)
            {
                // Same line: the target end nearest the reference is moved onto the reference end
                if (!ClosestFreePair(reference, target, out c1, out c2))
                    return "Pipes were aligned, but there is no free pipe end left to trim/extend.";
                point = c1.Origin;
            }
            else
            {
                // Different directions: each pipe's free end nearest the crossing point goes to the crossing point
                point = meet;
                c1 = NearestFreeEnd(reference, point);
                c2 = NearestFreeEnd(target, point);
                if (c1 == null || c2 == null)
                    return "Pipes were aligned, but there is no free pipe end left to trim/extend.";
            }

            // Work out both new lines first, so a problem with one pipe doesn't leave the other half-changed
            Line newRef = null;
            Line newTarget;
            string error;

            if (!parallel && !TryMoveEnd(reference, c1, point, out newRef, out error))
                return "Pipes were aligned, but not trimmed/extended. Reference pipe: " + error;

            if (!TryMoveEnd(target, c2, point, out newTarget, out error))
                return "Pipes were aligned, but not trimmed/extended. Second pipe: " + error;

            if (newRef != null) ((LocationCurve)reference.Location).Curve = newRef;
            ((LocationCurve)target.Location).Curve = newTarget;
            doc.Regenerate();

            // Ends have moved: get fresh connectors at the meeting point
            c1 = NearestFreeEnd(reference, point);
            c2 = NearestFreeEnd(target, point);
            if (c1 == null || c2 == null)
                return "Pipes were trimmed/extended, but the connectors could not be found to connect them.";

            try
            {
                if (parallel) c1.ConnectTo(c2);               // end to end, no fitting needed
                else doc.Create.NewElbowFitting(c1, c2);       // elbow at the crossing point
                return null;
            }
            catch (Exception ex)
            {
                return "Pipes were trimmed/extended, but they could not be connected:\n" + ex.Message;
            }
        }

        /// <summary>
        /// Builds the pipe's new line with the end at 'c' moved to 'newPoint'.
        /// Fails if the pipe would become too short or flip direction.
        /// </summary>
        private static bool TryMoveEnd(Pipe pipe, Connector c, XYZ newPoint, out Line newLine, out string error)
        {
            newLine = null;
            error = null;

            Line line = (Line)((LocationCurve)pipe.Location).Curve;
            XYZ s = line.GetEndPoint(0);
            XYZ e = line.GetEndPoint(1);

            bool moveStart = c.Origin.DistanceTo(s) <= c.Origin.DistanceTo(e);
            XYZ fixedPt = moveStart ? e : s;
            XYZ oldMoving = moveStart ? s : e;

            XYZ oldDir = (oldMoving - fixedPt).Normalize();
            XYZ newVec = newPoint - fixedPt;

            double minLength = UnitUtils.ConvertToInternalUnits(20, UnitTypeId.Millimeters);
            if (newVec.GetLength() < minLength || newVec.DotProduct(oldDir) <= 0)
            {
                error = "trimming would make the pipe too short.";
                return false;
            }

            newLine = moveStart
                ? Line.CreateBound(newPoint, fixedPt)
                : Line.CreateBound(fixedPt, newPoint);
            return true;
        }

        #endregion

        #region helpers

        private static List<Connector> FreeEnds(Pipe pipe)
        {
            List<Connector> result = new List<Connector>();
            foreach (Connector c in pipe.ConnectorManager.Connectors)
            {
                if (c.ConnectorType == ConnectorType.End && !c.IsConnected)
                    result.Add(c);
            }
            return result;
        }

        private static Connector NearestFreeEnd(Pipe pipe, XYZ point)
        {
            Connector best = null;
            double bestDist = double.MaxValue;
            foreach (Connector c in FreeEnds(pipe))
            {
                double dist = c.Origin.DistanceTo(point);
                if (dist < bestDist) { bestDist = dist; best = c; }
            }
            return best;
        }

        private static bool ClosestFreePair(Pipe a, Pipe b, out Connector ca, out Connector cb)
        {
            ca = null; cb = null;
            double bestDist = double.MaxValue;
            foreach (Connector x in FreeEnds(a))
                foreach (Connector y in FreeEnds(b))
                {
                    double dist = x.Origin.DistanceTo(y.Origin);
                    if (dist < bestDist) { bestDist = dist; ca = x; cb = y; }
                }
            return ca != null;
        }

        private class PipeFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) => elem is Pipe;
            public bool AllowReference(Reference reference, XYZ position) => false;
        }

        #endregion
    }
}
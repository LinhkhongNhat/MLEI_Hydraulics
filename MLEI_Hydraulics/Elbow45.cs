using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MLEI_Hydraulics
{
    [Transaction(TransactionMode.Manual)]
    public class Elbow45UpCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
            => Elbow45.Run(commandData, +1);
    }

    [Transaction(TransactionMode.Manual)]
    public class Elbow45DownCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
            => Elbow45.Run(commandData, -1);
    }

    internal static class Elbow45
    {
        /// <param name="sign">+1 = slope up, -1 = slope down</param>
        public static Result Run(ExternalCommandData commandData, int sign)
        {
            UIDocument uiDoc = commandData.Application.ActiveUIDocument;
            Document doc = uiDoc.Document;
            AutoTagSettings settings = AutoTagSettings.Load();
            double lengthFt = UnitUtils.ConvertToInternalUnits(settings.Elbow45PipeMm, UnitTypeId.Millimeters);

            // Pick one pipe after another; each click creates immediately, Esc ends
            while (true)
            {
                Reference r;
                try
                {
                    r = uiDoc.Selection.PickObject(ObjectType.Element, new OpenEndPipeFilter(),
                        sign > 0 ? "Pick a pipe near its open end - 45° UP (Esc to finish)"
                                 : "Pick a pipe near its open end - 45° DOWN (Esc to finish)");
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    break;
                }

                Pipe pipe = doc.GetElement(r) as Pipe;
                if (pipe == null) continue;

                using (Transaction tx = new Transaction(doc, sign > 0 ? "Elbow 45 up" : "Elbow 45 down"))
                {
                    tx.Start();
                    string error = TryCreate(doc, pipe, r.GlobalPoint, sign, lengthFt);
                    tx.Commit();   // pipe is kept even if only the elbow failed
                    if (error != null)
                        TaskDialog.Show("Elbow 45", error);
                }
            }

            return Result.Succeeded;
        }

        /// <summary>Returns null on success, otherwise a message.</summary>
        private static string TryCreate(Document doc, Pipe pipe, XYZ pickPoint, int sign, double lengthFt)
        {
            // Open end closest to where the user clicked
            Connector open = pipe.ConnectorManager.Connectors.Cast<Connector>()
                .Where(c => !c.IsConnected)
                .OrderBy(c => c.Origin.DistanceTo(pickPoint))
                .FirstOrDefault();
            if (open == null)
                return "This pipe has no open end.";

            XYZ origin = open.Origin;
            XYZ outward = open.CoordinateSystem.BasisZ;          // points out of the pipe

            // Keep the plan direction of the pipe, tilt it 45° up or down
            XYZ horiz = new XYZ(outward.X, outward.Y, 0);
            if (horiz.GetLength() < 1e-3)
                return "The pipe is vertical, so the plan direction is undefined.";
            horiz = horiz.Normalize();

            double s = Math.Sqrt(0.5);
            XYZ dir = horiz * s + XYZ.BasisZ * (sign * s);
            XYZ end = origin + dir * lengthFt;

            ElementId systemTypeId = pipe.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId();
            ElementId levelId = pipe.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM).AsElementId();

            Pipe created = Pipe.Create(doc, systemTypeId, pipe.GetTypeId(), levelId, origin, end);
            created.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(pipe.Diameter);
            doc.Regenerate();

            try
            {
                Connector newStart = created.ConnectorManager.Connectors.Cast<Connector>()
                    .OrderBy(c => c.Origin.DistanceTo(origin)).First();
                doc.Create.NewElbowFitting(open, newStart);
                return null;
            }
            catch (Exception ex)
            {
                return "The 45° pipe was created, but the elbow could not be added (" + ex.Message +
                       "). Check the pipe type has a 45° elbow in its routing preferences.";
            }
        }
    }

    internal class OpenEndPipeFilter : ISelectionFilter
    {
        public bool AllowElement(Element e)
        {
            Pipe p = e as Pipe;
            return p != null && p.ConnectorManager.Connectors.Cast<Connector>().Any(c => !c.IsConnected);
        }
        public bool AllowReference(Reference r, XYZ p) => false;
    }
}
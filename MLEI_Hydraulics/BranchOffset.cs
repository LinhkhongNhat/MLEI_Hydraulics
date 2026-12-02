using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace MLEI_Hydraulics
{
    public static class BranchOffset
    {
        public const double DefaultOffsetMm = 130;

        public static Result Run(ExternalCommandData commandData, double offsetMm)
        {
            UIDocument uiDoc = commandData.Application.ActiveUIDocument;
            Document doc = uiDoc.Document;

            // 1. Use the current selection if it has pipes, otherwise ask the user to pick
            List<Pipe> pipes = uiDoc.Selection.GetElementIds()
                .Select(id => doc.GetElement(id))
                .OfType<Pipe>()
                .ToList();

            if (pipes.Count == 0)
            {
                try
                {
                    IList<Reference> picked = uiDoc.Selection.PickObjects(
                        ObjectType.Element,
                        new PipeSelectionFilter(),
                        "Select pipes, then press Finish");

                    pipes = picked.Select(r => doc.GetElement(r)).OfType<Pipe>().ToList();
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }
            }

            if (pipes.Count == 0)
            {
                TaskDialog.Show("Branch Offset", "No pipes selected.");
                return Result.Cancelled;
            }
            pipes = pipes.Where(p => !IsVertical(p)).ToList();
            if (pipes.Count == 0)
            {
                TaskDialog.Show("Branch Offset", "Only vertical pipes were selected. Vertical pipes are not moved.");
                return Result.Cancelled;
            }

            // 2. Find the whole connected branch
            HashSet<ElementId> branchIds = CollectBranch(pipes);


            // Pinned elements cannot be moved, so stop before changing anything
            List<Element> pinned = branchIds
                .Select(id => doc.GetElement(id))
                .Where(e => e.Pinned)
                .ToList();
            if (pinned.Count > 0)
            {
                TaskDialog.Show("Branch Offset",
                    $"{pinned.Count} element(s) in the branch are pinned. Unpin them and try again.");
                return Result.Cancelled;
            }

            XYZ move = new XYZ(0, 0, UnitUtils.ConvertToInternalUnits(offsetMm, UnitTypeId.Millimeters));

            using (Transaction trans = new Transaction(doc, "Branch Offset"))
            {
                trans.Start();
                ElementTransformUtils.MoveElements(doc, branchIds.ToList(), move);
                trans.Commit();
            }

            return Result.Succeeded;
        }

        /// <summary>Walks through connectors, collecting pipes, flex pipes, fittings and accessories.</summary>
        private static HashSet<ElementId> CollectBranch(IEnumerable<Pipe> startPipes)
        {
            HashSet<ElementId> found = new HashSet<ElementId>();
            Queue<Element> queue = new Queue<Element>();

            foreach (Pipe p in startPipes)
            {
                if (found.Add(p.Id)) queue.Enqueue(p);
            }

            while (queue.Count > 0)
            {
                Element current = queue.Dequeue();
                ConnectorSet connectors = GetConnectors(current);
                if (connectors == null) continue;

                foreach (Connector c in connectors)
                {
                    foreach (Connector other in c.AllRefs)
                    {
                        Element owner = other.Owner;
                        if (owner == null || found.Contains(owner.Id)) continue;
                        if (!IsBranchMember(owner)) continue;

                        found.Add(owner.Id);
                        queue.Enqueue(owner);
                    }
                }
            }

            return found;
        }

        private static ConnectorSet GetConnectors(Element e)
        {
            if (e is MEPCurve curve) return curve.ConnectorManager?.Connectors;
            if (e is FamilyInstance fi) return fi.MEPModel?.ConnectorManager?.Connectors;
            return null;
        }

        /// <summary>
        /// Pipes and pipe fittings/accessories move with the branch.
        /// Fixtures and equipment are treated as the boundary and stay where they are.
        /// </summary>
        
        private static bool IsVertical(Pipe pipe)
        {
            Line line = (pipe.Location as LocationCurve)?.Curve as Line;
            if (line == null) return false;
            return Math.Abs(line.Direction.Z) > 0.99;
        }
        private static bool IsBranchMember(Element e)
        {
            if (e is Pipe p) return !IsVertical(p);
            if (e is FlexPipe) return true;
            if (e is FamilyInstance && e.Category != null)
            {
                long cat = e.Category.Id.Value;
                return cat == (long)BuiltInCategory.OST_PipeFitting
                    || cat == (long)BuiltInCategory.OST_PipeAccessory;
            }
            return false;
        }

        private class PipeSelectionFilter : ISelectionFilter
        {
            public bool AllowElement(Element elem) => elem is Pipe;
            public bool AllowReference(Reference reference, XYZ position) => false;
        }
    }
}
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using System.Collections.Generic;
using System.Linq;

namespace MLEI_Hydraulics
{
    [Transaction(TransactionMode.Manual)]
    public class SystemDisconnectCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uiDoc = commandData.Application.ActiveUIDocument;
            Document doc = uiDoc.Document;

            Element a = null, b = null;

            // 1) Exactly two connected elements already selected: use them
            List<Element> pre = uiDoc.Selection.GetElementIds()
                .Select(id => doc.GetElement(id))
                .Where(SystemDisconnect.HasConnectors)
                .ToList();

            if (pre.Count == 2 && SystemDisconnect.SharedPairs(pre[0], pre[1]).Count > 0)
            {
                a = pre[0];
                b = pre[1];
            }
            else
            {
                // 2) Otherwise pick them. The second pick only allows elements touching the first.
                try
                {
                    Reference r1 = uiDoc.Selection.PickObject(
                        ObjectType.Element,
                        new ConnectedElementFilter(null),
                        "Pick the first element (Esc to cancel)");
                    a = doc.GetElement(r1);

                    Reference r2 = uiDoc.Selection.PickObject(
                        ObjectType.Element,
                        new ConnectedElementFilter(a),
                        "Pick the element connected to it, on the other side of the cut");
                    b = doc.GetElement(r2);
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException)
                {
                    return Result.Cancelled;
                }
            }

            List<(Connector, Connector)> pairs = SystemDisconnect.SharedPairs(a, b);
            if (pairs.Count == 0)
            {
                TaskDialog.Show("System Disconnect", "These two elements are not connected to each other.");
                return Result.Cancelled;
            }

            using (Transaction tx = new Transaction(doc, "System Disconnect"))
            {
                tx.Start();
                foreach ((Connector c1, Connector c2) in pairs)
                {
                    c1.DisconnectFrom(c2);
                }
                doc.Regenerate();
                tx.Commit();
            }

            // Report which system each side belongs to now
            string sysA = SystemDisconnect.SystemName(pairs[0].Item1);
            string sysB = SystemDisconnect.SystemName(pairs[0].Item2);

            string text = $"Disconnected {a.Id.Value} from {b.Id.Value}.";
            if (sysA != null && sysB != null)
            {
                text += (sysA == sysB)
                    ? $"\n\nBoth sides are still in system \"{sysA}\". They are probably still joined through another path (a loop), so nothing was split."
                    : $"\n\nSide 1: {sysA}\nSide 2: {sysB}";
            }
            TaskDialog.Show("System Disconnect", text);

            return Result.Succeeded;
        }
    }

    internal class ConnectedElementFilter : ISelectionFilter
    {
        private readonly Element _first;
        public ConnectedElementFilter(Element first) { _first = first; }

        public bool AllowElement(Element e)
        {
            if (!SystemDisconnect.HasConnectors(e)) return false;
            if (_first == null) return true;
            return e.Id != _first.Id && SystemDisconnect.SharedPairs(_first, e).Count > 0;
        }

        public bool AllowReference(Reference r, XYZ p) => false;
    }

    internal static class SystemDisconnect
    {
        public static ConnectorSet GetConnectors(Element e)
        {
            if (e is MEPCurve curve) return curve.ConnectorManager?.Connectors;
            if (e is FamilyInstance fi) return fi.MEPModel?.ConnectorManager?.Connectors;
            return null;
        }

        public static bool HasConnectors(Element e)
        {
            ConnectorSet cs = e == null ? null : GetConnectors(e);
            return cs != null && cs.Size > 0;
        }

        /// <summary>Every connector pair where a connector of a is attached to a connector of b.</summary>
        public static List<(Connector, Connector)> SharedPairs(Element a, Element b)
        {
            List<(Connector, Connector)> result = new List<(Connector, Connector)>();
            ConnectorSet cs = GetConnectors(a);
            if (cs == null || a.Id == b.Id) return result;

            foreach (Connector c in cs)
            {
                foreach (Connector other in c.AllRefs)
                {
                    if (other.Owner != null && other.Owner.Id == b.Id)
                        result.Add((c, other));
                }
            }
            return result;
        }

        public static string SystemName(Connector c)
        {
            try { return c.MEPSystem?.Name; }
            catch { return null; }
        }
    }
}
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>What the New Type button learned about the selected family.</summary>
    internal class FamilyInfo
    {
        /// <summary>Null when the selection is usable, otherwise the message to show the user.</summary>
        public string Problem;

        public Family Family;

        /// <summary>The type that was picked (or the type of the picked instance). Used as the base for new types.</summary>
        public FamilySymbol SelectedSymbol;
        public string FamilyName;
        public BuiltInCategory Category = BuiltInCategory.INVALID;
        public string CategoryName = "(none)";

        /// <summary>How the family was reached: instance in a view, type, or family (Project Browser).</summary>
        public string SelectedVia;

        /// <summary>Types of this family already loaded in the model, sorted.</summary>
        public List<string> TypeNames = new List<string>();

        public bool IsOk => Problem == null;

        /// <summary>Key used later to find this family in the catalogue (category + family name).</summary>
        public string CatalogueKey => Category + " | " + FamilyName;

        public static FamilyInfo Fail(string problem) => new FamilyInfo { Problem = problem };
    }

    internal static class FamilyRecogniser
    {
        /// <summary>
        /// Accepts an instance in a view, a type, or a family (e.g. picked in the Project Browser).
        /// Exactly one loadable family must be involved.
        /// </summary>
        public static FamilyInfo FromSelection(UIDocument uiDoc)
        {
            Document doc = uiDoc.Document;
            ICollection<ElementId> ids = uiDoc.Selection.GetElementIds();

            if (ids.Count == 0)
                return FamilyInfo.Fail(
                    "Select an instance in a view, or one type of the family in the Project Browser, then press New Type.");

            Dictionary<ElementId, Family> families = new Dictionary<ElementId, Family>();
            HashSet<string> via = new HashSet<string>();
            FamilySymbol pickedSymbol = null;

            foreach (ElementId id in ids)
            {
                Element e = doc.GetElement(id);
                Family fam = null;
                string how = null;

                if (e is FamilyInstance fi && fi.Symbol != null)
                {
                    fam = fi.Symbol.Family;
                    if (pickedSymbol == null) pickedSymbol = fi.Symbol;
                    how = "instance in a view";
                }
                else if (e is FamilySymbol fs)
                {
                    fam = fs.Family;
                    if (pickedSymbol == null) pickedSymbol = fs;
                    how = "type";
                }
                else if (e is Family f)
                {
                    fam = f;
                    how = "family";
                }

                if (fam == null) continue;
                families[fam.Id] = fam;
                via.Add(how);
            }

            if (families.Count == 0)
                return FamilyInfo.Fail(
                    "The selection does not contain a loadable family. " +
                    "Select an instance in a view, or one type of the family in the Project Browser.");

            if (families.Count > 1)
                return FamilyInfo.Fail(
                    "More than one family is selected (" +
                    string.Join(", ", families.Values.Select(x => x.Name).OrderBy(n => n)) +
                    "). Select one family and try again.");

            Family family = families.Values.First();

            if (family.IsInPlace)
                return FamilyInfo.Fail("\"" + family.Name + "\" is an in-place family. Only loadable families are supported.");

            FamilyInfo info = new FamilyInfo
            {
                Family = family,
                SelectedSymbol = pickedSymbol,
                FamilyName = family.Name,
                SelectedVia = string.Join(" + ", via)
            };

            Category cat = family.FamilyCategory;
            if (cat != null)
            {
                info.Category = cat.BuiltInCategory;
                info.CategoryName = cat.Name;
            }

            info.TypeNames = family.GetFamilySymbolIds()
                .Select(id => doc.GetElement(id))
                .OfType<FamilySymbol>()
                .Select(s => s.Name)
                .OrderBy(n => n)
                .ToList();

            return info;
        }
    }
}

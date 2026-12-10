using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MLEI_Hydraulics.Structural
{
    internal class CreateReport
    {
        public List<string> Created = new List<string>();
        public List<string> Skipped = new List<string>();
        public List<string> Failed = new List<string>();
    }

    /// <summary>One family that receives new types: the selected family, or its 3D / detail companion.</summary>
    internal class FamilyTarget
    {
        public Family Family;

        /// <summary>"3D" or "detail" when the family follows the naming rule, otherwise empty.</summary>
        public string Label = "";

        public List<FamilySymbol> Existing = new List<FamilySymbol>();
        public HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The existing type that new types are copied from.</summary>
        public FamilySymbol BaseSymbol;
    }

    /// <summary>The families involved in one run: the selected one, plus its companion when it is loaded.</summary>
    internal class PairContext
    {
        public List<FamilyTarget> Targets = new List<FamilyTarget>();

        /// <summary>Name of the companion family when it should exist but is not loaded in the model.</summary>
        public string MissingPartner;

        public FamilyTarget Primary => Targets[0];
        public bool IsPaired => Targets.Count > 1;
    }

    /// <summary>Works out what the library offers for a family pair, and creates the ticked types in both.</summary>
    internal static class TypeCreator
    {
        // ---------- which families take part ----------

        /// <summary>
        /// The selected family, plus its companion (-DET- and -MOD- swapped) when that one is loaded.
        /// A family outside the naming rule is handled on its own.
        /// </summary>
        public static PairContext BuildContext(Document doc, FamilyInfo info)
        {
            PairContext ctx = new PairContext();

            string token = FamilyNaming.TokenOf(info.FamilyName);
            ctx.Targets.Add(MakeTarget(doc, info.Family, FamilyNaming.LabelOf(token), info.SelectedSymbol, null));

            string partnerName = FamilyNaming.PartnerName(info.FamilyName);
            if (partnerName != null)
            {
                Family partner = new FilteredElementCollector(doc)
                    .OfClass(typeof(Family))
                    .Cast<Family>()
                    .FirstOrDefault(f => string.Equals(f.Name, partnerName, StringComparison.OrdinalIgnoreCase));

                if (partner != null && !partner.IsInPlace)
                {
                    string partnerToken = FamilyNaming.TokenOf(partnerName);
                    string preferredName = info.SelectedSymbol != null ? info.SelectedSymbol.Name : null;
                    ctx.Targets.Add(MakeTarget(doc, partner, FamilyNaming.LabelOf(partnerToken), null, preferredName));
                }
                else
                {
                    ctx.MissingPartner = partnerName;
                }
            }

            return ctx;
        }

        private static FamilyTarget MakeTarget(Document doc, Family family, string label,
            FamilySymbol preferred, string preferredName)
        {
            FamilyTarget t = new FamilyTarget { Family = family, Label = label };
            t.Existing = SymbolsOf(doc, family);
            foreach (FamilySymbol s in t.Existing) t.Names.Add(s.Name);

            if (preferred != null && preferred.IsValidObject) t.BaseSymbol = preferred;
            else if (preferredName != null)
                t.BaseSymbol = t.Existing.FirstOrDefault(s => string.Equals(s.Name, preferredName, StringComparison.OrdinalIgnoreCase));
            if (t.BaseSymbol == null) t.BaseSymbol = t.Existing.FirstOrDefault();

            return t;
        }

        // ---------- what the picker shows ----------

        /// <summary>
        /// One picker row per library type. A type is "available" while at least one of the families still
        /// lacks it. A type with the same values as an existing type under another name is flagged.
        /// Nothing can be created while a library column has no matching parameter in one of the families.
        /// </summary>
        public static List<PickerRow> BuildRows(LibraryFile lib, PairContext ctx)
        {
            bool blocked = false;

            if (ctx.MissingPartner != null)
                lib.Warn("The companion family '" + ctx.MissingPartner + "' is not loaded in this model. " +
                         "Types will only be created in '" + ctx.Primary.Family.Name + "'.");

            // Every library column must exist in every family, otherwise new types would silently keep
            // the copied value for that parameter.
            foreach (FamilyTarget t in ctx.Targets)
            {
                if (t.BaseSymbol == null)
                {
                    blocked = true;
                    lib.Warn("'" + t.Family.Name + "' has no types in the model, so there is nothing to copy. Load a type first.");
                    continue;
                }

                foreach (LibraryColumn col in lib.Columns)
                {
                    if (t.BaseSymbol.LookupParameter(col.ParameterName) == null)
                    {
                        blocked = true;
                        lib.Warn("'" + col.ParameterName + "' was not found as a type parameter of '" + t.Family.Name +
                                 "'. Make the library header match exactly, then press Reload.");
                    }
                }
            }

            List<PickerRow> rows = new List<PickerRow>();
            foreach (LibraryRow r in lib.Rows)
            {
                PickerRow pr = new PickerRow(r);

                if (blocked)
                {
                    pr.Status = "Blocked - see notes below";
                    pr.IsAvailable = false;
                    rows.Add(pr);
                    continue;
                }

                List<string> lacking = new List<string>();
                bool hasSome = false;
                string sameNote = null;

                foreach (FamilyTarget t in ctx.Targets)
                {
                    if (t.Names.Contains(r.Name))
                    {
                        hasSome = true;
                        continue;
                    }

                    pr.ToCreate.Add(t);
                    lacking.Add(t.Label);

                    FamilySymbol same = t.Existing.FirstOrDefault(s => SameValues(s, lib, r));
                    if (same != null)
                    {
                        pr.IsFlagged = true;
                        sameNote = "same as '" + same.Name + "'" + (ctx.IsPaired ? " in " + t.Label : "");
                    }
                }

                if (pr.ToCreate.Count == 0)
                {
                    pr.Status = ctx.IsPaired ? "Already in both" : "Already in model";
                    pr.IsAvailable = false;
                }
                else
                {
                    string where;
                    if (!ctx.IsPaired) where = "New";
                    else if (!hasSome) where = "New in both";
                    else where = "Missing in " + string.Join(", ", lacking);

                    pr.Status = sameNote == null ? where : where + " (" + sameNote + ")";
                }

                rows.Add(pr);
            }
            return rows;
        }

        // ---------- creation ----------

        /// <summary>
        /// Creates the ticked types in every family that lacks them. The whole run is one undo step.
        /// The families of one type are created together: if one fails, that type is rolled back in all of
        /// them and reported, and the other types still go ahead.
        /// </summary>
        public static CreateReport Create(Document doc, LibraryFile lib, IList<PickerRow> picks)
        {
            CreateReport report = new CreateReport();

            using (TransactionGroup group = new TransactionGroup(doc, "New Type"))
            {
                group.Start();
                try
                {
                    using (Transaction tx = new Transaction(doc, "Create types from library"))
                    {
                        tx.Start();

                        foreach (PickerRow row in picks)
                        {
                            if (row.ToCreate.Count == 0)
                            {
                                report.Skipped.Add(row.Name);
                                continue;
                            }

                            using (SubTransaction st = new SubTransaction(doc))
                            {
                                st.Start();
                                try
                                {
                                    foreach (FamilyTarget t in row.ToCreate)
                                        CreateOne(t, row, lib);

                                    st.Commit();

                                    foreach (FamilyTarget t in row.ToCreate) t.Names.Add(row.Name);

                                    string where = string.Join(" + ", row.ToCreate.Select(t => t.Label).Where(l => l.Length > 0));
                                    report.Created.Add(where.Length == 0 ? row.Name : row.Name + " (" + where + ")");
                                }
                                catch (Exception ex)
                                {
                                    st.RollBack();
                                    report.Failed.Add(row.Name + ": " + ex.Message);
                                }
                            }
                        }

                        tx.Commit();
                    }

                    if (report.Created.Count > 0) group.Assimilate();
                    else group.RollBack();
                }
                catch
                {
                    group.RollBack();
                    throw;
                }
            }

            return report;
        }

        private static void CreateOne(FamilyTarget target, PickerRow row, LibraryFile lib)
        {
            string prefix = target.Label.Length > 0 ? target.Label + ": " : "";
            try
            {
                FamilySymbol created = target.BaseSymbol.Duplicate(row.Name) as FamilySymbol;
                if (created == null)
                    throw new InvalidOperationException("Revit did not return a new type.");

                for (int i = 0; i < lib.Columns.Count; i++)
                    SetValue(created, lib.Columns[i], row.Source.Values[i]);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(prefix + ex.Message);
            }
        }

        public static void ShowReport(CreateReport report, LibraryFile lib)
        {
            StringBuilder sb = new StringBuilder();
            AppendList(sb, "Created", report.Created);
            if (report.Skipped.Count > 0) AppendList(sb, "Skipped (already in the model)", report.Skipped);
            if (report.Failed.Count > 0) AppendList(sb, "Failed", report.Failed, "\n");
            if (lib.Warnings.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Notes:");
                foreach (string w in lib.Warnings.Take(6)) sb.AppendLine("- " + w);
                if (lib.Warnings.Count > 6) sb.AppendLine("- ...");
            }
            TaskDialog.Show("New Type", sb.ToString().TrimEnd());
        }

        private static void AppendList(StringBuilder sb, string title, List<string> items, string separator = ", ")
        {
            sb.AppendLine(title + ": " + items.Count);
            if (items.Count == 0) return;
            sb.AppendLine(string.Join(separator, items.Take(12)) + (items.Count > 12 ? separator + "..." : ""));
            sb.AppendLine();
        }

        // ---------- helpers ----------

        private static List<FamilySymbol> SymbolsOf(Document doc, Family family)
        {
            return family.GetFamilySymbolIds()
                .Select(id => doc.GetElement(id))
                .OfType<FamilySymbol>()
                .OrderBy(s => s.Name)
                .ToList();
        }

        private static ForgeTypeId LengthUnit(LibraryColumn col)
        {
            switch (col.Unit)
            {
                case "MILLIMETERS": return UnitTypeId.Millimeters;
                case "CENTIMETERS": return UnitTypeId.Centimeters;
                case "METERS": return UnitTypeId.Meters;
                case "FEET": return UnitTypeId.Feet;
                case "INCHES": return UnitTypeId.Inches;
                default: throw new InvalidOperationException("Unsupported unit " + col.Unit);
            }
        }

        private static double ToInternal(LibraryColumn col, double value)
            => UnitUtils.ConvertToInternalUnits(value, LengthUnit(col));

        private static void SetValue(FamilySymbol symbol, LibraryColumn col, object value)
        {
            if (value == null) return;                         // empty cell: keep the copied value

            Parameter p = symbol.LookupParameter(col.ParameterName);
            if (p == null)
                throw new InvalidOperationException("parameter '" + col.ParameterName + "' was not found");

            if (p.IsReadOnly)
                throw new InvalidOperationException("parameter '" + col.ParameterName + "' is read-only");

            bool ok;
            switch (col.Kind)
            {
                case "LENGTH":
                    if (p.StorageType != StorageType.Double || !p.Definition.GetDataType().Equals(SpecTypeId.Length))
                        throw new InvalidOperationException("parameter '" + col.ParameterName + "' is not a length parameter");
                    ok = p.Set(ToInternal(col, (double)value));
                    break;

                case "NUMBER":
                case "INTEGER":
                    if (p.StorageType == StorageType.Integer) ok = p.Set((int)Math.Round((double)value));
                    else if (p.StorageType == StorageType.Double) ok = p.Set((double)value);
                    else throw new InvalidOperationException("parameter '" + col.ParameterName + "' is not a number parameter");
                    break;

                default:
                    if (p.StorageType != StorageType.String)
                        throw new InvalidOperationException("parameter '" + col.ParameterName + "' is not a text parameter");
                    ok = p.Set((string)value);
                    break;
            }

            if (!ok)
                throw new InvalidOperationException("could not set '" + col.ParameterName + "'");
        }

        /// <summary>Traceability columns (MLEI_CatalogueID, MLEI_CatalogueRelease) written onto every created type.</summary>
        private static bool IsStamp(LibraryColumn col)
            => col.ParameterName.StartsWith("MLEI_Catalogue", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when every value in the library row equals the existing type's value.</summary>
        private static bool SameValues(FamilySymbol symbol, LibraryFile lib, LibraryRow row)
        {
            int compared = 0;
            for (int i = 0; i < lib.Columns.Count; i++)
            {
                if (row.Values[i] == null) continue;      // empty library cell: nothing to compare
                if (IsStamp(lib.Columns[i])) continue;    // catalogue ID / release are not part of the "same values" test
                bool? match = ValueMatches(symbol.LookupParameter(lib.Columns[i].ParameterName), lib.Columns[i], row.Values[i]);
                if (match != true) return false;          // different, or cannot be compared: not "the same"
                compared++;
            }
            return compared > 0;
        }

        /// <summary>Null when there is nothing to compare (parameter missing or empty library cell).</summary>
        private static bool? ValueMatches(Parameter p, LibraryColumn col, object value)
        {
            if (p == null || value == null) return null;

            switch (col.Kind)
            {
                case "LENGTH":
                    if (p.StorageType != StorageType.Double) return false;
                    return Math.Abs(p.AsDouble() - ToInternal(col, (double)value)) < 1e-5;   // about 0.003 mm

                case "NUMBER":
                case "INTEGER":
                    if (p.StorageType == StorageType.Integer) return p.AsInteger() == (int)Math.Round((double)value);
                    if (p.StorageType == StorageType.Double) return Math.Abs(p.AsDouble() - (double)value) < 1e-9;
                    return false;

                default:
                    if (p.StorageType != StorageType.String) return false;
                    return string.Equals(p.AsString() ?? "", (string)value, StringComparison.Ordinal);
            }
        }
    }
}

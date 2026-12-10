using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>One parameter column of the library file, e.g. "FPT_LNTH_Thk Web##LENGTH##MILLIMETERS".</summary>
    internal class LibraryColumn
    {
        public string ParameterName;
        public string Kind;       // LENGTH, NUMBER, INTEGER or OTHER (text)
        public string Unit;       // MILLIMETERS, CENTIMETERS, METERS, FEET, INCHES (LENGTH only)
        public int FileIndex;     // position of the column in the file
    }

    /// <summary>One type (one line of the file).</summary>
    internal class LibraryRow
    {
        public string Name;
        public object[] Values;    // aligned with LibraryFile.Columns: double, string, or null when empty
        public string[] Display;   // the text as written in the file
    }

    /// <summary>The parsed library file. When Error is not null nothing else can be trusted.</summary>
    internal class LibraryFile
    {
        public string Path;
        public string Error;
        public List<LibraryColumn> Columns = new List<LibraryColumn>();
        public List<LibraryRow> Rows = new List<LibraryRow>();
        public List<string> Warnings = new List<string>();

        public void Warn(string text)
        {
            if (Warnings.Count < 25) Warnings.Add(text);
            else if (Warnings.Count == 25) Warnings.Add("(more warnings not shown)");
        }
    }

    /// <summary>
    /// Reads a Revit-style type catalogue: first line = header, first cell empty, then
    /// "Parameter name##TYPE##UNIT" cells; every other line = type name followed by its values.
    /// Accepts UTF-8 or UTF-16, and comma, semicolon or tab separators (Excel uses the
    /// regional list separator when saving CSV). The file may be open in Excel while we read it.
    /// </summary>
    internal static class LibraryReader
    {
        private static readonly string[] LengthUnits = { "MILLIMETERS", "CENTIMETERS", "METERS", "FEET", "INCHES" };

        // Characters Revit does not allow in type names
        private static readonly char[] BadNameChars = { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };

        public static string DefaultFolder =>
            System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MLEI_Hydraulics", "StructuralLibrary");

        public static string ResolveFolder(string saved) =>
            string.IsNullOrWhiteSpace(saved) ? DefaultFolder : saved;

        /// <summary>File name the library is expected to have: the family name with -DET-/-MOD- replaced by -LIB-.</summary>
        public static string ExpectedFileName(string familyName) =>
            FamilyNaming.LibraryName(familyName) + ".txt";

        /// <summary>
        /// The library file for a family. Uses the -LIB- name; falls back to a file named exactly like the
        /// family (for families outside the naming rule). Returns the expected path when neither exists.
        /// </summary>
        public static string FindLibraryPath(string folder, string familyName)
        {
            string preferred = System.IO.Path.Combine(folder, ExpectedFileName(familyName));
            if (File.Exists(preferred)) return preferred;

            string legacy = System.IO.Path.Combine(folder, familyName + ".txt");
            return File.Exists(legacy) ? legacy : preferred;
        }

        public static void EnsureFolder(string folder)
        {
            try { Directory.CreateDirectory(folder); }
            catch { /* not essential: the user can still pick another folder */ }
        }

        public static LibraryFile Read(string path)
        {
            LibraryFile lib = new LibraryFile { Path = path };

            if (!File.Exists(path))
            {
                lib.Error = "No library file found. Expected:\n" + path;
                return lib;
            }

            List<string> lines = new List<string>();
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader reader = new StreamReader(fs, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Trim().Length > 0) lines.Add(line);
                    }
                }
            }
            catch (Exception ex)
            {
                lib.Error = "Could not read the library file:\n" + path + "\n" + ex.Message;
                return lib;
            }

            if (lines.Count < 2)
            {
                lib.Error = "The library file needs a header line and at least one type line:\n" + path;
                return lib;
            }

            char delim = DetectDelimiter(lines[0]);

            // ---- header ----
            string[] head = lines[0].Split(delim);
            HashSet<string> seenParams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int j = 1; j < head.Length; j++)
            {
                string cell = Clean(head[j]);
                if (cell.Length == 0) continue;

                string[] parts = cell.Split(new[] { "##" }, StringSplitOptions.None);
                string name = parts[0].Trim();
                string kind = parts.Length > 1 ? parts[1].Trim().ToUpperInvariant() : "OTHER";
                string unit = parts.Length > 2 ? parts[2].Trim().ToUpperInvariant() : "";

                if (name.Length == 0) continue;

                if (!seenParams.Add(name))
                {
                    lib.Warn("Column '" + name + "' appears twice. The second one is ignored.");
                    continue;
                }

                bool supported =
                    (kind == "LENGTH" && LengthUnits.Contains(unit)) ||
                    kind == "NUMBER" || kind == "INTEGER" || kind == "OTHER";

                if (!supported)
                {
                    lib.Warn("Column '" + name + "' (" + kind + (unit.Length > 0 ? " / " + unit : "") +
                             ") is not supported yet and is ignored.");
                    continue;
                }

                lib.Columns.Add(new LibraryColumn { ParameterName = name, Kind = kind, Unit = unit, FileIndex = j });
            }

            if (lib.Columns.Count == 0)
            {
                lib.Error = "No usable parameter columns were found in the header line of:\n" + path;
                return lib;
            }

            // ---- rows ----
            HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 1; i < lines.Count; i++)
            {
                string[] cells = lines[i].Split(delim);
                string typeName = Clean(cells[0]);
                if (typeName.Length == 0) continue;

                if (typeName.IndexOfAny(BadNameChars) >= 0)
                {
                    lib.Warn("'" + typeName + "' contains a character Revit does not allow in type names. Skipped.");
                    continue;
                }
                if (!seenNames.Add(typeName))
                {
                    lib.Warn("'" + typeName + "' appears more than once. Only the first one is used.");
                    continue;
                }

                LibraryRow row = new LibraryRow
                {
                    Name = typeName,
                    Values = new object[lib.Columns.Count],
                    Display = new string[lib.Columns.Count]
                };

                for (int c = 0; c < lib.Columns.Count; c++)
                {
                    LibraryColumn col = lib.Columns[c];
                    string text = col.FileIndex < cells.Length ? Clean(cells[col.FileIndex]) : "";
                    row.Display[c] = text;
                    if (text.Length == 0) continue;

                    if (col.Kind == "OTHER")
                    {
                        row.Values[c] = text;
                    }
                    else if (TryNumber(text, delim, out double number))
                    {
                        row.Values[c] = number;
                    }
                    else
                    {
                        lib.Warn(typeName + ": '" + text + "' is not a number for " + col.ParameterName + ". Left empty.");
                    }
                }

                lib.Rows.Add(row);
            }

            if (lib.Rows.Count == 0)
                lib.Error = "No types were found in:\n" + path;

            return lib;
        }

        private static string Clean(string s) => (s ?? "").Trim().Trim('"').Trim();

        /// <summary>The header starts with an empty first cell, so its first character is the separator.</summary>
        private static char DetectDelimiter(string header)
        {
            char[] options = { ',', ';', '\t' };
            if (header.Length > 0 && options.Contains(header[0])) return header[0];

            char best = ',';
            int bestCount = -1;
            foreach (char o in options)
            {
                int n = header.Count(ch => ch == o);
                if (n > bestCount) { best = o; bestCount = n; }
            }
            return best;
        }

        private static bool TryNumber(string text, char delim, out double value)
        {
            string t = text.Replace(" ", "");
            // When the separator is not a comma, a comma inside a cell is a decimal comma
            if (delim != ',') t = t.Replace(',', '.');
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}

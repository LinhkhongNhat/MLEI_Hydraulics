using System;
using System.IO;
using System.Text;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>
    /// Local usage log for New Type, one tab-separated line per run:
    /// time (UTC), user, Revit version, model, family, library file, kind, details.
    /// Saved in %LocalAppData%\MLEI\NewType\usage.log. Never throws.
    /// </summary>
    internal static class UsageLog
    {
        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MLEI", "NewType", "usage.log");

        public static void Write(string kind, string revitVersion, string model, string family,
            string libraryFile, string details)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string line = string.Join("\t",
                    DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    Clean(Environment.UserName),
                    "Revit " + Clean(revitVersion),
                    Clean(model),
                    Clean(family),
                    Clean(libraryFile),
                    Clean(kind),
                    Clean(details));
                File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Logging must never get in the way of the command
            }
        }

        /// <summary>Library file name plus its last-modified time, so a log line shows which version was used.</summary>
        public static string Describe(LibraryFile lib)
        {
            try
            {
                if (lib == null || string.IsNullOrEmpty(lib.Path)) return "";
                string name = Path.GetFileName(lib.Path);
                return File.Exists(lib.Path)
                    ? name + " (modified " + File.GetLastWriteTimeUtc(lib.Path).ToString("yyyy-MM-dd HH:mm") + " UTC)"
                    : name;
            }
            catch
            {
                return "";
            }
        }

        private static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}

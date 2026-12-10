using System;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>
    /// The family naming rule used in the project template:
    ///   ...-DET-...  2D detail family
    ///   ...-MOD-...  3D model family
    ///   ...-LIB-...  library file (.txt) shared by both
    /// Everything else in the name is identical, so the companion family and the library are found by name.
    /// </summary>
    internal static class FamilyNaming
    {
        public const string DetailToken = "-DET-";
        public const string ModelToken = "-MOD-";
        public const string LibraryToken = "-LIB-";

        /// <summary>The -DET- or -MOD- token found in the name, or null when the name does not follow the rule.</summary>
        public static string TokenOf(string familyName)
        {
            if (string.IsNullOrEmpty(familyName)) return null;
            if (familyName.IndexOf(DetailToken, StringComparison.OrdinalIgnoreCase) >= 0) return DetailToken;
            if (familyName.IndexOf(ModelToken, StringComparison.OrdinalIgnoreCase) >= 0) return ModelToken;
            return null;
        }

        /// <summary>Short word used in the picker: "detail", "3D", or empty for a family outside the rule.</summary>
        public static string LabelOf(string token)
        {
            if (token == DetailToken) return "detail";
            if (token == ModelToken) return "3D";
            return "";
        }

        /// <summary>Library name for a family: the same name with -LIB-, or the family name itself outside the rule.</summary>
        public static string LibraryName(string familyName)
        {
            string token = TokenOf(familyName);
            return token == null ? familyName : Swap(familyName, token, LibraryToken);
        }

        /// <summary>Name of the companion family (-DET- becomes -MOD- and the other way round), or null.</summary>
        public static string PartnerName(string familyName)
        {
            string token = TokenOf(familyName);
            if (token == null) return null;
            return Swap(familyName, token, token == DetailToken ? ModelToken : DetailToken);
        }

        private static string Swap(string name, string from, string to)
        {
            int i = name.IndexOf(from, StringComparison.OrdinalIgnoreCase);
            return name.Substring(0, i) + to + name.Substring(i + from.Length);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using System.Xml.Serialization;

namespace MLEI_Hydraulics
{
    public enum VerticalTagDirection
    {
        UpRight,
        UpLeft,
        DownRight,
        DownLeft
    }

    public class TagTypeRef
    {
        public string FamilyName { get; set; }
        public string TypeName { get; set; }

        // Get-only, so it is not written to the XML file
        public bool IsNone => string.IsNullOrEmpty(FamilyName);

        public static TagTypeRef None() => new TagTypeRef("", "");

        public TagTypeRef() { }
        public TagTypeRef(string familyName, string typeName)
        {
            FamilyName = familyName;
            TypeName = typeName;
        }

        public override string ToString() => IsNone ? "(None)" : $"{FamilyName} : {TypeName}";
    }

    public class AutoTagSettings
    {


        public double BranchOffsetMm { get; set; } = 130;
        public double ElbowMiddlePipeMm { get; set; } = 50.0;   // short pipe between the two 45° elbows
        public TagTypeRef Horizontal { get; set; } = new TagTypeRef("AN_PIPE ANNOTATIONS", "SIZE");
        public TagTypeRef Sloped { get; set; } = new TagTypeRef("AN_PIPE ANNOTATIONS", "SIZE_GRADE"); // long: system + size + slope
        public TagTypeRef SlopedShort { get; set; } = new TagTypeRef("AN_PIPE ANNOTATIONS", "SIZE");  // short: system + size
        public double SlopedLengthLimitMm { get; set; } = 1800.0;
        public TagTypeRef Vertical { get; set; } = new TagTypeRef("AN_HEXTAG", "COMMENT DOWN");

        // Vertical pipe tags by system classification
        public TagTypeRef VerticalDomestic { get; set; } = new TagTypeRef("AN_HEXTAG", "COMMENT DOWN"); // cold + hot water
        public TagTypeRef VerticalSanitary { get; set; } = new TagTypeRef("AN_HEXTAG", "COMMENT DOWN");
        public TagTypeRef VerticalVent { get; set; } = new TagTypeRef("AN_HEXTAG", "COMMENT DOWN");

        // Configurable parameters
        public double MinimumPipeLength { get; set; } = 2000.0; // in millimeters
        public double TagOffsetDistance { get; set; } = 20.0; // in millimeters

        public double Elbow45PipeMm { get; set; } = 500.0;   // length of the 45° pipe created by Elbow 45 up/down

        public AutoTagSettings Clone() => (AutoTagSettings)MemberwiseClone();


        // %AppData%\MLEI_Hydraulics\AutoTagSettings.xml
        private static string FilePath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MLEI_Hydraulics");
                return Path.Combine(dir, "AutoTagSettings.xml");
            }
        }

        /// <summary>Loads the last saved choices, or the defaults if there is no usable file.</summary>
        public static AutoTagSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    XmlSerializer serializer = new XmlSerializer(typeof(AutoTagSettings));
                    using (FileStream stream = File.OpenRead(FilePath))
                    {
                        AutoTagSettings loaded = serializer.Deserialize(stream) as AutoTagSettings;
                        if (loaded != null &&
                            loaded.Horizontal != null &&
                            loaded.Sloped != null &&
                            loaded.Vertical != null)
                        {
                            // Ensure new properties have defaults if missing
                            if (loaded.MinimumPipeLength <= 0)
                                loaded.MinimumPipeLength = 2000.0;
                            if (loaded.TagOffsetDistance < 0)
                                loaded.TagOffsetDistance = 20.0;
                            if (loaded.Elbow45PipeMm <= 0)
                                loaded.Elbow45PipeMm = 500.0;
                            if (loaded.SlopedShort == null)
                                loaded.SlopedShort = new TagTypeRef("AN_PIPE ANNOTATIONS", "SIZE");
                            if (loaded.SlopedLengthLimitMm <= 0)
                                loaded.SlopedLengthLimitMm = 1800.0;
                            if (loaded.VerticalDomestic == null) loaded.VerticalDomestic = loaded.Vertical;
                            if (loaded.VerticalSanitary == null) loaded.VerticalSanitary = loaded.Vertical;
                            if (loaded.VerticalVent == null) loaded.VerticalVent = loaded.Vertical;

                            return loaded;
                        }
                    }
                }
            }
            catch
            {
                // Missing, locked or corrupted file: fall back to the defaults
            }

            return new AutoTagSettings();
        }

        /// <summary>Saves the choices. Never throws: remembering is a convenience, not a requirement.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                XmlSerializer serializer = new XmlSerializer(typeof(AutoTagSettings));
                using (FileStream stream = File.Create(FilePath))
                {
                    serializer.Serialize(stream, this);
                }
            }
            catch
            {
                // Ignore: tagging should still go ahead if the file can't be written
            }
        }
    }
}

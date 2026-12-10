using System;
using System.IO;
using System.Xml.Serialization;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>
    /// Settings for the Structural panel only. Saved per Windows user in
    /// %AppData%\MLEI_Hydraulics\StructuralSettings.xml, separate from the annotation and modeling settings.
    /// </summary>
    public class StructuralSettings
    {
        /// <summary>Folder with the library files (one .txt per family). Empty = the default folder.</summary>
        public string LibraryFolder { get; set; } = "";

        public StructuralSettings Clone() => (StructuralSettings)MemberwiseClone();

        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MLEI_Hydraulics", "StructuralSettings.xml");

        /// <summary>Loads the saved settings, or the defaults if there is no usable file.</summary>
        public static StructuralSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    XmlSerializer serializer = new XmlSerializer(typeof(StructuralSettings));
                    using (FileStream stream = File.OpenRead(FilePath))
                    {
                        StructuralSettings loaded = serializer.Deserialize(stream) as StructuralSettings;
                        if (loaded != null)
                        {
                            if (loaded.LibraryFolder == null) loaded.LibraryFolder = "";
                            return loaded;
                        }
                    }
                }
            }
            catch
            {
                // Missing, locked or corrupted file: fall back to the defaults
            }
            return new StructuralSettings();
        }

        /// <summary>Saves the settings. Never throws: remembering is a convenience, not a requirement.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                XmlSerializer serializer = new XmlSerializer(typeof(StructuralSettings));
                using (FileStream stream = File.Create(FilePath))
                {
                    serializer.Serialize(stream, this);
                }
            }
            catch
            {
                // Ignore: the tool should still work if the file can't be written
            }
        }
    }
}

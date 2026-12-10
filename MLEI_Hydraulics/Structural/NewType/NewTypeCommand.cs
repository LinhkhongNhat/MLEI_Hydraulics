using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>
    /// New Type: select one instance (or one type in the Project Browser) of a family, pick sizes from the
    /// library file named after the family, and create them as new types in one undo step.
    /// The button stays enabled all the time: if nothing suitable is selected the user gets a clear message.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    public class NewTypeCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                UIDocument uiDoc = commandData.Application.ActiveUIDocument;
                Document doc = uiDoc.Document;

                FamilyInfo info = FamilyRecogniser.FromSelection(uiDoc);
                if (!info.IsOk)
                {
                    TaskDialog.Show("New Type", info.Problem);
                    return Result.Cancelled;
                }

                // Library folder: the saved one, or a default folder under %AppData% that we create for the user
                StructuralSettings settings = StructuralSettings.Load();
                string folder = LibraryReader.ResolveFolder(settings.LibraryFolder);
                if (string.IsNullOrWhiteSpace(settings.LibraryFolder))
                    LibraryReader.EnsureFolder(folder);

                // The selected family, plus its -DET- / -MOD- companion when that one is loaded
                PairContext ctx = TypeCreator.BuildContext(doc, info);
                string companionText = null;
                if (ctx.IsPaired)
                    companionText = "Also creates the same types in: " + ctx.Targets[1].Family.Name +
                                    " (" + ctx.Targets[1].Label + ")";
                else if (ctx.MissingPartner != null)
                    companionText = "Companion family not loaded in this model: " + ctx.MissingPartner;

                NewTypePickerWindow window = new NewTypePickerWindow(
                    info.FamilyName,
                    companionText,
                    folder,
                    lib => TypeCreator.BuildRows(lib, ctx),
                    newFolder =>
                    {
                        StructuralSettings latest = StructuralSettings.Load();
                        latest.LibraryFolder = newFolder;
                        latest.Save();
                    });
                new WindowInteropHelper(window).Owner = commandData.Application.MainWindowHandle;

                string revit = commandData.Application.Application.VersionNumber;
                bool confirmed = window.ShowDialog() == true;

                // A family without a library file is a request for the BIM lead: keep a record of it
                if (window.Library != null && window.Library.Error != null)
                    UsageLog.Write("no-library", revit, doc.Title, info.FamilyName, "", window.Library.Error);

                if (!confirmed)
                    return Result.Cancelled;

                CreateReport report = TypeCreator.Create(doc, window.Library, window.SelectedRows);
                UsageLog.Write("run", revit, doc.Title, info.FamilyName, UsageLog.Describe(window.Library),
                    "created " + report.Created.Count + ": " + string.Join("; ", report.Created) +
                    " | skipped " + report.Skipped.Count + ": " + string.Join("; ", report.Skipped) +
                    " | failed " + report.Failed.Count + ": " + string.Join("; ", report.Failed));
                TypeCreator.ShowReport(report, window.Library);

                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}

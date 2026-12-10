using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>The Settings button of the Structural panel.</summary>
    [Transaction(TransactionMode.Manual)]
    public class StructuralSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            StructuralSettingsWindow window = new StructuralSettingsWindow(StructuralSettings.Load());
            new WindowInteropHelper(window).Owner = commandData.Application.MainWindowHandle;

            if (window.ShowDialog() != true)
                return Result.Cancelled;

            window.ChosenSettings.Save();
            return Result.Succeeded;
        }
    }
}

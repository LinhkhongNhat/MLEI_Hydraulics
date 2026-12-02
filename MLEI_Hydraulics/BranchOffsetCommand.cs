using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace MLEI_Hydraulics
{
    [Transaction(TransactionMode.Manual)]
    public class BranchOffsetCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    => BranchOffset.Run(commandData, AutoTagSettings.Load().BranchOffsetMm);
    }
}
using System;
using Autodesk.Revit.UI;
using System.Windows.Media.Imaging;

namespace MLEI_Hydraulics
{
    public class App : IExternalApplication
    {
        private const string TabName = "MLEI_HYD";
        private const string ResPath = "pack://application:,,,/MLEI_Hydraulics;component/Resources/";

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                application.CreateRibbonTab(TabName);
            }
            catch (Exception)
            {
                // Tab already exists, ignore the exception
            }

            string asm = typeof(App).Assembly.Location;

            // Panels appear left to right in the order they are created
            RibbonPanel sheetPanel = application.CreateRibbonPanel(TabName, "Sheet");
            RibbonPanel annotationPanel = application.CreateRibbonPanel(TabName, "Annotation");
            RibbonPanel modelingPanel = application.CreateRibbonPanel(TabName, "Modeling");
            RibbonPanel structuralPanel = application.CreateRibbonPanel(TabName, "Structural");

            BuildStructuralPanel(structuralPanel, asm);
            BuildSheetPanel(sheetPanel, asm);
            BuildAnnotationPanel(annotationPanel, asm);
            BuildModelingPanel(modelingPanel, asm);

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }

        #region Sheet panel
        private static void BuildSheetPanel(RibbonPanel panel, string asm)
        {
            PushButtonData hydraulicsData = new PushButtonData(
                "HydraulicsCommand",
                "Hydraulics",
                asm,
                "MLEI_Hydraulics.HydraulicsCommand")
            {
                ToolTip = "Run the Hydraulics command",
                LargeImage = Icon("MLEI_Logo.png")
            };
            panel.AddItem(hydraulicsData);
        }
        #endregion

        #region Annotation panel
        private static void BuildAnnotationPanel(RibbonPanel panel, string asm)
        {
            // Settings
            PushButtonData tagSettings = new PushButtonData("AutoTagSettings", "Settings", asm, "MLEI_Hydraulics.AutoTagSettingsCommand")
            {
                ToolTip = "Choose the tag type for horizontal, sloped and vertical pipes (or (None) to skip that pipe type), " +
              "the minimum pipe length to tag, the tag offset distance and the branch offset.",
                LargeImage = new BitmapImage(new Uri("pack://application:,,,/MLEI_Hydraulics;component/Resources/AutoTagSettings.png"))
            };

            PushButtonData tagUpLeft = new PushButtonData("AutoTagUpLeft", "Tag up-left", asm, "MLEI_Hydraulics.AutoTagUpLeft")
            {
                ToolTip = "Auto tag the selected pipes.\n" +
                        "Pipes running left-right on screen: tag above the pipe.\n" +
                        "Pipes running up-down on screen: tag on the left of the pipe.\n" +
                        "Vertical pipes (risers): tag up and to the left."
            };

            PushButtonData tagDownLeft = new PushButtonData("AutoTagDownLeft", "Tag down-left", asm, "MLEI_Hydraulics.AutoTagDownLeft")
            {
                ToolTip = "Auto tag the selected pipes.\n" +
                        "Pipes running left-right on screen: tag below the pipe.\n" +
                        "Pipes running up-down on screen: tag on the left of the pipe.\n" +
                        "Vertical pipes (risers): tag down and to the left."
            };

            PushButtonData tagUpRight = new PushButtonData("AutoTagUpRight", "Tag up-right", asm, "MLEI_Hydraulics.AutoTagUpRight")
            {
                ToolTip = "Auto tag the selected pipes.\n" +
                        "Pipes running left-right on screen: tag above the pipe.\n" +
                        "Pipes running up-down on screen: tag on the right of the pipe.\n" +
                        "Vertical pipes (risers): tag up and to the right."
            };

            PushButtonData tagDownRight = new PushButtonData("AutoTagDownRight", "Tag down-right", asm, "MLEI_Hydraulics.AutoTagDownRight")
            {
                ToolTip = "Auto tag the selected pipes.\n" +
                        "Pipes running left-right on screen: tag below the pipe.\n" +
                        "Pipes running up-down on screen: tag on the right of the pipe.\n" +
                        "Vertical pipes (risers): tag down and to the right."
            };

            panel.AddItem(tagSettings);
            panel.AddStackedItems(tagUpLeft, tagDownLeft);
            panel.AddStackedItems(tagUpRight, tagDownRight);
        }
        #endregion

        #region Modeling panel
        private static void BuildModelingPanel(RibbonPanel panel, string asm)
        {
            // Branch offset
            PushButtonData branchOffset = new PushButtonData(
                "BranchOffset",
                "Branch Offset",
                asm,
                "MLEI_Hydraulics.BranchOffsetCommand")
            {
                ToolTip = "Select pipes, then lift the whole connected branch by the distance set in Settings."
                // LargeImage = Icon("BranchOffset.png")
            };

            // Convert 90 degree elbows to two 45 degree elbows
            PushButtonData elbowConvert = new PushButtonData(
                "ElbowConvert",
                "Elbow\nconvert",
                asm,
                "MLEI_Hydraulics.ElbowConvertCommand")
            {
                ToolTip = "Convert 90° pipe elbows into two 45° elbows. Select elbows first, or pick them one by one."
            };

            // Align pipes (stacked pair)
            PushButtonData alignData = new PushButtonData(
                "AlignPipes",
                "Align pipes",
                asm,
                "MLEI_Hydraulics.AlignPipesCommand")
            {
                ToolTip = "Pick a reference pipe, then a second pipe. The second pipe is moved onto the reference " +
                          "line (same slope) or to a crossing point (different slopes). " +
                          "Nothing is trimmed, extended or connected."
            };

            PushButtonData alignTrimData = new PushButtonData(
                "AlignPipesTrim",
                "Align + trim/extend",
                asm,
                "MLEI_Hydraulics.AlignPipesTrimCommand")
            {
                ToolTip = "Same as Align pipes, then the second pipe is trimmed or extended to meet the " +
                          "reference pipe at the intersection point. No fittings are created."
            };

            PushButtonData elbow45Up = new PushButtonData("Elbow45Up", "Elbow 45 up", asm, "MLEI_Hydraulics.Elbow45UpCommand")
            { ToolTip = "Pick the open end of a pipe. A 45° pipe going up (100% slope) is added with an elbow." };

            PushButtonData elbow45Down = new PushButtonData("Elbow45Down", "Elbow 45 down", asm, "MLEI_Hydraulics.Elbow45DownCommand")
            { ToolTip = "Pick the open end of a pipe. A 45° pipe going down (100% slope) is added with an elbow." };


            PushButtonData modelingSettings = new PushButtonData("ModelingSettings","Settings",asm,"MLEI_Hydraulics.ModelingSettingsCommand")
            {
                ToolTip = "Settings for branch offset, elbow convert and elbow 45 up/down.",
                LargeImage = Icon("AutoTagSettings.png")   // reuse the gear icon if you like
            };

            PushButtonData systemDisconnect = new PushButtonData("SystemDisconnect","System\nDisconnect",asm,"MLEI_Hydraulics.SystemDisconnectCommand")
            {
                ToolTip = "Pick two connected elements. The connection between them is cut so the pipes " +
              "on each side become separate systems. Changing the system type on one side " +
              "no longer affects the other."
            };

            panel.AddItem(modelingSettings);
            panel.AddItem(branchOffset);
            panel.AddItem(elbowConvert);
            panel.AddStackedItems(alignData, alignTrimData);
            panel.AddStackedItems(elbow45Up, elbow45Down);
            panel.AddItem(systemDisconnect);
        }
        #endregion

        #region Structural panel
        private static void BuildStructuralPanel(RibbonPanel panel, string asm)
        {
            PushButtonData structuralSettings = new PushButtonData("StructuralSettings","Settings",asm,"MLEI_Hydraulics.Structural.StructuralSettingsCommand")
            {
                ToolTip = "Settings for the Structural tools (library folder for New Type).",
                LargeImage = Icon("AutoTagSettings.png")   // reuses the gear icon, like the Modeling settings
            };

            PushButtonData newType = new PushButtonData(
                "NewType",
                "New\nType",
                asm,
                "MLEI_Hydraulics.Structural.NewTypeCommand")
            {
                ToolTip = "Select an instance in a view, or one type in the Project Browser, then add new types from the MLEI library."
                // LargeImage = Icon("NewType.png")
            };
            panel.AddItem(structuralSettings);
            panel.AddItem(newType);
        }
        #endregion
        private static BitmapImage Icon(string fileName)
        {
            return new BitmapImage(new Uri(ResPath + fileName));
        }
    }
}

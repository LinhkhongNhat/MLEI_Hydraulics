using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Panel = System.Windows.Controls.Panel;
using TextBox = System.Windows.Controls.TextBox;

namespace MLEI_Hydraulics
{
    /// <summary>Settings for the Modeling panel: branch offset, elbow convert, elbow 45 up/down.</summary>
    public class ModelingSettingsWindow : Window
    {
        private readonly AutoTagSettings _current;

        private TextBox _offsetBox;
        private TextBox _elbowMiddleBox;
        private TextBox _elbow45Box;
        private Button _okButton;

        /// <summary>The choices made in the window. Only valid when ShowDialog() returns true.</summary>
        public AutoTagSettings ChosenSettings { get; private set; }

        public ModelingSettingsWindow(AutoTagSettings current)
        {
            _current = current;

            Title = "MLEI Modeling Settings";
            Width = 450;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            StackPanel root = new StackPanel { Margin = new Thickness(16) };

            AddHeader(root, "Branch offset");
            AddSettingRow(root, "Lift distance (mm, negative lowers)",
                out _offsetBox, current.BranchOffsetMm.ToString("0.##", CultureInfo.CurrentCulture));

            AddHeader(root, "Elbow convert");
            AddSettingRow(root, "Middle pipe length between the two 45° elbows - mm (10 to 2000)",
                out _elbowMiddleBox, current.ElbowMiddlePipeMm.ToString("0.##", CultureInfo.CurrentCulture));

            AddHeader(root, "Elbow 45 up / down");
            AddSettingRow(root, "Length of the new 45° pipe - mm (100 to 10000)",
                out _elbow45Box, current.Elbow45PipeMm.ToString("0.##", CultureInfo.CurrentCulture));

            root.Children.Add(BuildButtons());

            Content = root;
            UpdateOkState();
        }

        private static void AddHeader(Panel parent, string text)
        {
            parent.Children.Add(new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 10, 0, 6)
            });
        }

        private void AddSettingRow(Panel parent, string label, out TextBox textBox, string initialValue)
        {
            parent.Children.Add(new TextBlock
            {
                Text = label,
                Margin = new Thickness(0, 4, 0, 4)
            });

            textBox = new TextBox
            {
                Text = initialValue,
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(4)
            };
            textBox.TextChanged += (s, e) => UpdateOkState();
            parent.Children.Add(textBox);
        }

        private StackPanel BuildButtons()
        {
            _okButton = new Button
            {
                Content = "OK",
                Width = 80,
                IsDefault = true,
                Margin = new Thickness(0, 8, 8, 0)
            };
            _okButton.Click += (s, e) =>
            {
                ChosenSettings = ReadSettings();
                DialogResult = true;
            };

            Button cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true, Margin = new Thickness(0, 8, 0, 0) };

            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { _okButton, cancel }
            };
        }

        private static bool TryParse(TextBox box, out double value)
        {
            string text = box.Text.Trim();
            return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private bool InputsAreValid()
        {
            return TryParse(_offsetBox, out double offset) && Math.Abs(offset) > 0 && Math.Abs(offset) <= 10000
                && TryParse(_elbowMiddleBox, out double middle) && middle >= 10 && middle <= 2000
                && TryParse(_elbow45Box, out double len45) && len45 >= 100 && len45 <= 10000;
        }

        private void UpdateOkState()
        {
            if (_okButton == null || _offsetBox == null || _elbowMiddleBox == null || _elbow45Box == null)
                return;

            _okButton.IsEnabled = InputsAreValid();
        }

        private AutoTagSettings ReadSettings()
        {
            TryParse(_offsetBox, out double offset);
            TryParse(_elbowMiddleBox, out double middle);
            TryParse(_elbow45Box, out double len45);

            // Start from the saved settings so the annotation values are carried over untouched
            AutoTagSettings result = _current.Clone();
            result.BranchOffsetMm = offset;
            result.ElbowMiddlePipeMm = middle;
            result.Elbow45PipeMm = len45;
            return result;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class ModelingSettingsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            ModelingSettingsWindow window = new ModelingSettingsWindow(AutoTagSettings.Load());
            new WindowInteropHelper(window).Owner = commandData.Application.MainWindowHandle;

            if (window.ShowDialog() != true)
                return Result.Cancelled;

            window.ChosenSettings.Save();
            return Result.Succeeded;
        }
    }
}

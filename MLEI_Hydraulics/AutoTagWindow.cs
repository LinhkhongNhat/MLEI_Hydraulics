using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Globalization;

namespace MLEI_Hydraulics
{
    public class AutoTagWindow : Window
    {
        private TextBox _offsetBox;

        private ComboBox _horizontalBox;
        private ComboBox _slopedBox;
        private ComboBox _verticalBox;
        private TextBox _minimumLengthBox;
        private TextBox _tagOffsetBox;
        private Button _okButton;

        /// <summary>The choices made in the window. Only valid when ShowDialog() returns true.</summary>
        public AutoTagSettings ChosenSettings { get; private set; }

        public AutoTagWindow(IEnumerable<TagTypeRef> tagTypes, AutoTagSettings current)
        {
            Title = "MLEI Tool Settings";
            Width = 450;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            List<TagTypeRef> types = tagTypes
                .OrderBy(t => t.FamilyName)
                .ThenBy(t => t.TypeName)
                .ToList();

            StackPanel root = new StackPanel { Margin = new Thickness(16) };

            _horizontalBox = AddTagRow(root, "Horizontal pipes", types, current.Horizontal);
            _slopedBox = AddTagRow(root, "Sloped pipes", types, current.Sloped);
            _verticalBox = AddTagRow(root, "Vertical pipes", types, current.Vertical);
            _offsetBox = AddOffsetRow(root, current.BranchOffsetMm);



            // Add minimum pipe length setting
            AddSettingRow(root, "Min. Length (minimum pipe length for auto tag) - mm",
                out _minimumLengthBox,
                current.MinimumPipeLength.ToString("0.##", CultureInfo.CurrentCulture));

            // Add tag offset distance setting
            AddSettingRow(root, "Tag Offset Distance (distance from pipe) - mm",
                out _tagOffsetBox,
                current.TagOffsetDistance.ToString("0.##", CultureInfo.CurrentCulture));

            root.Children.Add(BuildButtons());

            Content = root;
            UpdateOkState();
        }

        private TextBox AddOffsetRow(Panel parent, double valueMm)
        {
            parent.Children.Add(new TextBlock
            {
                Text = "Branch Offset: lift distance (mm, negative lowers)",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 4)
            });

            TextBox box = new TextBox
            {
                Text = valueMm.ToString("0.##", CultureInfo.CurrentCulture),
                Padding = new Thickness(2),
                Margin = new Thickness(0, 0, 0, 12)
            };
            box.TextChanged += (s, e) => UpdateOkState();
            parent.Children.Add(box);
            return box;
        }

        private bool TryReadOffset(out double mm)
        {
            return TryParseMm(_offsetBox.Text, out mm) && Math.Abs(mm) > 0 && Math.Abs(mm) <= 10000;
        }

        private bool TryReadMinLength(out double mm)
        {
            return TryParseMm(_minimumLengthBox.Text, out mm) && mm > 0 && mm <= 100000;
        }

        private bool TryReadTagOffset(out double mm)
        {
            // 0 is allowed (tag right at the pipe edge)
            return TryParseMm(_tagOffsetBox.Text, out mm) && mm >= 0 && mm <= 10000;
        }


        private ComboBox AddTagRow(Panel parent, string label, List<TagTypeRef> types, TagTypeRef preferred)
        {
            parent.Children.Add(new TextBlock
            {
                Text = label,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });

            ComboBox box = new ComboBox
            {
                ItemsSource = types,   // shown as "Family : Type" through TagTypeRef.ToString()
                Margin = new Thickness(0, 0, 0, 12)
            };

            // Preselect the saved choice if the project has it, otherwise leave empty
            if (preferred != null)
            {
                box.SelectedItem = types.FirstOrDefault(
                    t => t.FamilyName == preferred.FamilyName && t.TypeName == preferred.TypeName);
            }

            box.SelectionChanged += (s, e) => UpdateOkState();
            parent.Children.Add(box);
            return box;
        }

        private StackPanel BuildButtons()
        {
            _okButton = new Button
            {
                Content = "OK",
                Width = 80,
                IsDefault = true,
                Margin = new Thickness(0, 4, 8, 0)
            };
            _okButton.Click += (s, e) =>
            {
                ChosenSettings = ReadSettings();
                DialogResult = true;
            };

            Button cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true, Margin = new Thickness(0, 4, 0, 0) };

            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { _okButton, cancel }
            };
        }

        private void UpdateOkState()
        {
            if (_okButton == null || _horizontalBox == null || _slopedBox == null ||
                _verticalBox == null || _offsetBox == null ||
                _minimumLengthBox == null || _tagOffsetBox == null)
                return;

            _okButton.IsEnabled =
                _horizontalBox.SelectedItem != null &&
                _slopedBox.SelectedItem != null &&
                _verticalBox.SelectedItem != null &&
                TryReadOffset(out _) &&
                TryReadMinLength(out _) &&
                TryReadTagOffset(out _);
        }

        private static bool TryParseMm(string text, out double value)
        {
            text = (text ?? "").Trim();
            return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }


        private void AddSettingRow(Panel parent, string label, out TextBox textBox, string initialValue)
        {
            parent.Children.Add(new TextBlock
            {
                Text = label,
                FontWeight = FontWeights.Normal,
                Margin = new Thickness(0, 8, 0, 4)
            });

            textBox = new TextBox
            {
                Text = initialValue,
                Margin = new Thickness(0, 0, 0, 12),
                Padding = new Thickness(4)
            };
            textBox.TextChanged += (s, e) => UpdateOkState();
            parent.Children.Add(textBox);
        }



        private AutoTagSettings ReadSettings()
        {
            TryReadOffset(out double branchMm);
            TryReadMinLength(out double minLengthMm);
            TryReadTagOffset(out double tagOffsetMm);

            return new AutoTagSettings
            {
                Horizontal = (TagTypeRef)_horizontalBox.SelectedItem,
                Sloped = (TagTypeRef)_slopedBox.SelectedItem,
                Vertical = (TagTypeRef)_verticalBox.SelectedItem,
                BranchOffsetMm = branchMm,
                MinimumPipeLength = minLengthMm,
                TagOffsetDistance = tagOffsetMm
            };
        }
    }
}
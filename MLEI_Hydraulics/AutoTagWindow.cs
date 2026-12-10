using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace MLEI_Hydraulics
{
    /// <summary>Annotation settings only: tag types, minimum pipe length, tag offset.</summary>
    public class AutoTagWindow : Window
    {
        private readonly AutoTagSettings _current;

        private ComboBox _horizontalBox;
        private ComboBox _slopedBox;
        private ComboBox _verticalBox;
        private ComboBox _verticalDomesticBox, _verticalSanitaryBox, _verticalVentBox;
        private ComboBox _slopedShortBox; 
        private TextBox _slopedLimitBox;
        private TextBox _minimumLengthBox;
        private TextBox _tagOffsetBox;
        private Button _okButton;


        /// <summary>The choices made in the window. Only valid when ShowDialog() returns true.</summary>
        public AutoTagSettings ChosenSettings { get; private set; }


        public AutoTagWindow(IEnumerable<TagTypeRef> tagTypes, AutoTagSettings current)
        {
            _current = current;

            Title = "MLEI Annotation Settings";
            Width = 450;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            List<TagTypeRef> types = tagTypes
                .OrderBy(t => t.FamilyName)
                .ThenBy(t => t.TypeName)
                .ToList();
            types.Insert(0, TagTypeRef.None());

            StackPanel root = new StackPanel { Margin = new Thickness(16) };

            AddHeader(root, "Auto tag - tag types (optional: leave empty to keep the saved choice)");
            _horizontalBox = AddTagRow(root, "Horizontal pipes", types, current.Horizontal);

            AddHeader(root, "Vertical pipes - tag by system classification");
            _verticalDomesticBox = AddTagRow(root, "Domestic cold / hot water", types, current.VerticalDomestic);
            _verticalSanitaryBox = AddTagRow(root, "Sanitary", types, current.VerticalSanitary);
            _verticalVentBox = AddTagRow(root, "Vent", types, current.VerticalVent);
            _verticalBox = AddTagRow(root, "Other systems (fallback)", types, current.Vertical);

            AddHeader(root, "Sloped pipes");
            _slopedShortBox = AddTagRow(root, "Shorter than the limit (system + size)", types, current.SlopedShort);
            AddSettingRow(root, "Length limit between the two sloped tags - mm",
                out _slopedLimitBox, current.SlopedLengthLimitMm.ToString("0.##", CultureInfo.CurrentCulture));
            _slopedBox = AddTagRow(root, "Equal or longer than the limit (system + size + slope)", types, current.Sloped);
            AddSettingRow(root, "Min. Length (minimum pipe length for auto tag) - mm",
                out _minimumLengthBox, current.MinimumPipeLength.ToString("F0", CultureInfo.CurrentCulture));
            AddSettingRow(root, "Tag Offset Distance (distance from pipe) - mm",
                out _tagOffsetBox, current.TagOffsetDistance.ToString("F1", CultureInfo.CurrentCulture));

            root.Children.Add(BuildButtons());

            MaxHeight = SystemParameters.WorkArea.Height - 40;
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = root
            };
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
                ItemsSource = types,
                Margin = new Thickness(0, 0, 0, 10)
            };

            if (preferred != null)
            {
                box.SelectedItem = preferred.IsNone
                    ? types.First(t => t.IsNone)
                    : types.FirstOrDefault(
                        t => t.FamilyName == preferred.FamilyName && t.TypeName == preferred.TypeName);
            }

            parent.Children.Add(box);
            return box;
        }

        private void AddSettingRow(Panel parent, string label, out TextBox textBox, string initialValue)
        {
            parent.Children.Add(new TextBlock
            {
                Text = label,
                FontWeight = FontWeights.Normal,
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
            return TryParse(_minimumLengthBox, out double minLength) && minLength > 0
                && TryParse(_tagOffsetBox, out double tagOffset) && tagOffset >= 0
                && TryParse(_slopedLimitBox, out double slopedLimit) && slopedLimit > 0;
        }

        private void UpdateOkState()
        {
            if (_okButton == null || _minimumLengthBox == null || _tagOffsetBox == null || _slopedLimitBox == null)
                return;

            _okButton.IsEnabled = InputsAreValid();
        }

        private AutoTagSettings ReadSettings()
        {
            TryParse(_minimumLengthBox, out double minLength);
            TryParse(_tagOffsetBox, out double tagOffset);
            TryParse(_slopedLimitBox, out double slopedLimit);

            // Start from the saved settings so the modeling values (branch offset, elbow lengths) are carried over untouched
            AutoTagSettings result = _current.Clone();
            result.Horizontal = _horizontalBox.SelectedItem as TagTypeRef ?? _current.Horizontal;
            result.Sloped = _slopedBox.SelectedItem as TagTypeRef ?? _current.Sloped;
            result.SlopedShort = _slopedShortBox.SelectedItem as TagTypeRef ?? _current.SlopedShort;
            result.Vertical = _verticalBox.SelectedItem as TagTypeRef ?? _current.Vertical;
            result.VerticalDomestic = _verticalDomesticBox.SelectedItem as TagTypeRef ?? _current.VerticalDomestic;
            result.VerticalSanitary = _verticalSanitaryBox.SelectedItem as TagTypeRef ?? _current.VerticalSanitary;
            result.VerticalVent = _verticalVentBox.SelectedItem as TagTypeRef ?? _current.VerticalVent;
            result.MinimumPipeLength = minLength;
            result.TagOffsetDistance = tagOffset;
            result.SlopedLengthLimitMm = slopedLimit;
            return result;
        }
    }
}

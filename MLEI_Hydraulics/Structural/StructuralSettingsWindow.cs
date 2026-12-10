using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>Settings for the Structural panel. Pure WPF, no Revit API.</summary>
    internal class StructuralSettingsWindow : Window
    {
        private readonly StructuralSettings _current;
        private readonly TextBox _folderBox;

        /// <summary>The choices made in the window. Only valid when ShowDialog() returns true.</summary>
        public StructuralSettings ChosenSettings { get; private set; }

        public StructuralSettingsWindow(StructuralSettings current)
        {
            _current = current;

            Title = "MLEI Structural Settings";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            StackPanel root = new StackPanel { Margin = new Thickness(16) };

            root.Children.Add(new TextBlock
            {
                Text = "New Type",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 6)
            });
            root.Children.Add(new TextBlock
            {
                Text = "Library folder (one .txt library file per family is read from here)",
                Margin = new Thickness(0, 4, 0, 4)
            });

            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _folderBox = new TextBox { Text = current.LibraryFolder ?? "", Padding = new Thickness(4) };
            Button browse = new Button { Content = "Browse...", Width = 80, Margin = new Thickness(8, 0, 0, 0) };
            browse.Click += OnBrowse;
            Grid.SetColumn(_folderBox, 0);
            Grid.SetColumn(browse, 1);
            row.Children.Add(_folderBox);
            row.Children.Add(browse);
            root.Children.Add(row);

            root.Children.Add(new TextBlock
            {
                Text = "Leave empty to use the default folder:\n" + LibraryReader.DefaultFolder,
                Foreground = System.Windows.Media.Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 10)
            });

            Button ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 8, 8, 0) };
            ok.Click += (s, e) =>
            {
                StructuralSettings result = _current.Clone();
                result.LibraryFolder = _folderBox.Text.Trim();
                ChosenSettings = result;
                DialogResult = true;
            };
            Button cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true, Margin = new Thickness(0, 8, 0, 0) };

            root.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { ok, cancel }
            });

            Content = root;
        }

        private void OnBrowse(object sender, RoutedEventArgs e)
        {
            OpenFolderDialog dialog = new OpenFolderDialog { Title = "Choose the library folder" };
            string start = string.IsNullOrWhiteSpace(_folderBox.Text) ? LibraryReader.DefaultFolder : _folderBox.Text.Trim();
            if (Directory.Exists(start)) dialog.InitialDirectory = start;

            if (dialog.ShowDialog(this) == true)
                _folderBox.Text = dialog.FolderName;
        }
    }
}

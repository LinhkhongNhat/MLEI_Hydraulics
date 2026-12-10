using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Win32;

namespace MLEI_Hydraulics.Structural
{
    /// <summary>One line of the picker list.</summary>
    internal class PickerRow : INotifyPropertyChanged
    {
        public LibraryRow Source { get; }
        public string Name => Source.Name;
        public string[] Values => Source.Display;

        public string Status { get; set; } = "";

        /// <summary>False when the type already exists in the model (greyed out, cannot be ticked).</summary>
        public bool IsAvailable { get; set; } = true;

        /// <summary>True when an existing type has the same values under another name.</summary>
        public bool IsFlagged { get; set; }

        /// <summary>The families (3D and/or detail) that do not have this type yet and will get it.</summary>
        public List<FamilyTarget> ToCreate { get; } = new List<FamilyTarget>();

        private bool _isChecked;
        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public PickerRow(LibraryRow source) { Source = source; }
    }

    /// <summary>
    /// Lists the types in the library file for the selected family. Existing types are greyed out.
    /// This window does not touch the Revit API: the rows are prepared by the caller.
    /// </summary>
    internal class NewTypePickerWindow : Window
    {
        private readonly string _familyName;
        private readonly string _companionText;
        private readonly Func<LibraryFile, List<PickerRow>> _buildRows;
        private readonly Action<string> _saveFolder;
        private string _folder;

        private readonly ObservableCollection<PickerRow> _rows = new ObservableCollection<PickerRow>();
        private readonly ICollectionView _view;
        private readonly GridView _grid = new GridView();

        private TextBox _folderBox;
        private TextBox _searchBox;
        private TextBlock _statusText;
        private TextBlock _countText;
        private Button _okButton;

        /// <summary>The library that is currently loaded.</summary>
        public LibraryFile Library { get; private set; }

        /// <summary>The ticked types. Only valid when ShowDialog() returns true.</summary>
        public List<PickerRow> SelectedRows { get; private set; } = new List<PickerRow>();

        public NewTypePickerWindow(string familyName, string companionText, string folder,
            Func<LibraryFile, List<PickerRow>> buildRows, Action<string> saveFolder)
        {
            _familyName = familyName;
            _companionText = companionText;
            _folder = folder;
            _buildRows = buildRows;
            _saveFolder = saveFolder;

            Title = "New Type - " + familyName;
            Width = 900;
            Height = 640;
            MinWidth = 640;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            _view = CollectionViewSource.GetDefaultView(_rows);
            _view.Filter = o => MatchesSearch((PickerRow)o);

            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // family + folder
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // search
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });   // list
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // status
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // buttons

            // ---- family + library folder ----
            StackPanel header = new StackPanel();
            header.Children.Add(new TextBlock
            {
                Text = "Family: " + familyName,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, string.IsNullOrEmpty(companionText) ? 8 : 2)
            });
            if (!string.IsNullOrEmpty(companionText))
            {
                header.Children.Add(new TextBlock
                {
                    Text = companionText,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 8)
                });
            }

            Grid folderRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            folderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock folderLabel = new TextBlock { Text = "Library folder", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            _folderBox = new TextBox { IsReadOnly = true, Padding = new Thickness(4), VerticalContentAlignment = VerticalAlignment.Center };
            Button browse = MakeButton("Browse...", OnBrowse, 80);
            Button reload = MakeButton("Reload", (s, e) => Load(), 70);
            Button open = MakeButton("Open folder", OnOpenFolder, 90);
            Grid.SetColumn(folderLabel, 0);
            Grid.SetColumn(_folderBox, 1);
            Grid.SetColumn(browse, 2);
            Grid.SetColumn(reload, 3);
            Grid.SetColumn(open, 4);
            folderRow.Children.Add(folderLabel);
            folderRow.Children.Add(_folderBox);
            folderRow.Children.Add(browse);
            folderRow.Children.Add(reload);
            folderRow.Children.Add(open);
            header.Children.Add(folderRow);
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // ---- search + select buttons ----
            DockPanel searchRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            Button selectNone = MakeButton("Select none", (s, e) => SelectNone(), 90);
            Button selectAll = MakeButton("Select all new", (s, e) => SelectAllNew(), 100);
            DockPanel.SetDock(selectNone, Dock.Right);
            DockPanel.SetDock(selectAll, Dock.Right);
            searchRow.Children.Add(selectNone);
            searchRow.Children.Add(selectAll);
            TextBlock searchLabel = new TextBlock { Text = "Search", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(searchLabel, Dock.Left);
            searchRow.Children.Add(searchLabel);
            _searchBox = new TextBox { Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0) };
            _searchBox.TextChanged += (s, e) => _view.Refresh();
            searchRow.Children.Add(_searchBox);
            Grid.SetRow(searchRow, 1);
            root.Children.Add(searchRow);

            // ---- list ----
            ListView list = new ListView
            {
                View = _grid,
                ItemsSource = _rows,
                SelectionMode = SelectionMode.Single,
                ItemContainerStyle = BuildItemStyle()
            };
            Grid.SetRow(list, 2);
            root.Children.Add(list);

            // ---- status ----
            _statusText = new TextBlock { TextWrapping = TextWrapping.Wrap };
            ScrollViewer statusScroll = new ScrollViewer
            {
                MaxHeight = 90,
                Margin = new Thickness(0, 8, 0, 0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _statusText
            };
            Grid.SetRow(statusScroll, 3);
            root.Children.Add(statusScroll);

            // ---- buttons ----
            DockPanel buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            Button cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
            _okButton = new Button { Content = "Create types", Width = 100, IsDefault = true, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
            _okButton.Click += (s, e) =>
            {
                SelectedRows = _rows.Where(r => r.IsChecked && r.IsAvailable).ToList();
                DialogResult = true;
            };
            DockPanel.SetDock(cancel, Dock.Right);
            DockPanel.SetDock(_okButton, Dock.Right);
            buttons.Children.Add(cancel);
            buttons.Children.Add(_okButton);
            _countText = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            buttons.Children.Add(_countText);
            Grid.SetRow(buttons, 4);
            root.Children.Add(buttons);

            Content = root;
            Loaded += (s, e) => Load();
        }

        // ---------- loading ----------

        private void Load()
        {
            _folderBox.Text = _folder;
            Library = LibraryReader.Read(LibraryReader.FindLibraryPath(_folder, _familyName));

            foreach (PickerRow r in _rows) r.PropertyChanged -= OnRowChanged;
            _rows.Clear();

            string problem = Library.Error;
            if (problem == null)
            {
                try
                {
                    foreach (PickerRow r in _buildRows(Library))
                    {
                        r.PropertyChanged += OnRowChanged;
                        _rows.Add(r);
                    }
                }
                catch (Exception ex)
                {
                    problem = "Could not prepare the list: " + ex.Message;
                }
            }

            RebuildColumns();
            ShowStatus(problem);
            UpdateCount();
        }

        private void RebuildColumns()
        {
            _grid.Columns.Clear();

            FrameworkElementFactory box = new FrameworkElementFactory(typeof(CheckBox));
            box.SetBinding(CheckBox.IsCheckedProperty, new Binding("IsChecked") { Mode = BindingMode.TwoWay });
            box.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);

            _grid.Columns.Add(new GridViewColumn { Header = "", Width = 34, CellTemplate = new DataTemplate { VisualTree = box } });
            _grid.Columns.Add(new GridViewColumn { Header = "Type", Width = 140, DisplayMemberBinding = new Binding("Name") });
            _grid.Columns.Add(new GridViewColumn { Header = "Status", Width = 290, DisplayMemberBinding = new Binding("Status") });

            if (Library == null) return;
            for (int i = 0; i < Library.Columns.Count; i++)
            {
                _grid.Columns.Add(new GridViewColumn
                {
                    Header = Library.Columns[i].ParameterName.Replace("_", "__"),   // a single _ would be eaten as a keyboard shortcut marker
                    Width = 130,
                    DisplayMemberBinding = new Binding("Values[" + i + "]")
                });
            }
        }

        private void ShowStatus(string problem)
        {
            if (problem != null)
            {
                _statusText.Text = problem +
                    "\n\nPut a text file named \"" + LibraryReader.ExpectedFileName(_familyName) + "\" in the library folder " +
                    "(or press Browse to pick another folder), then press Reload.";
                return;
            }

            int fresh = _rows.Count(r => r.IsAvailable && !r.IsFlagged);
            int flagged = _rows.Count(r => r.IsFlagged);
            int existing = _rows.Count(r => !r.IsAvailable);

            string text = _rows.Count + " types in " + Path.GetFileName(Library.Path) + ": " +
                          fresh + " new, " + flagged + " with the same values as an existing type, " +
                          existing + " already in the model.";
            if (Library.Warnings.Count > 0)
                text += "\n" + string.Join("\n", Library.Warnings.Take(5).Select(w => "- " + w)) +
                        (Library.Warnings.Count > 5 ? "\n- ..." : "");
            _statusText.Text = text;
        }

        // ---------- list behaviour ----------

        private static Style BuildItemStyle()
        {
            Style style = new Style(typeof(ListViewItem));

            // Existing types: disabled, so they are greyed out and cannot be ticked
            DataTrigger unavailable = new DataTrigger { Binding = new Binding("IsAvailable"), Value = false };
            unavailable.Setters.Add(new Setter(UIElement.IsEnabledProperty, false));
            style.Triggers.Add(unavailable);

            // Same values under another name: shown in orange
            DataTrigger flagged = new DataTrigger { Binding = new Binding("IsFlagged"), Value = true };
            flagged.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.DarkOrange));
            style.Triggers.Add(flagged);

            return style;
        }

        /// <summary>All typed words must appear in the type name, in any order.</summary>
        private bool MatchesSearch(PickerRow row)
        {
            string text = _searchBox == null ? "" : _searchBox.Text;
            string[] words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return words.All(w => row.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void OnRowChanged(object sender, PropertyChangedEventArgs e) => UpdateCount();

        private void UpdateCount()
        {
            if (_okButton == null || _countText == null) return;
            int n = _rows.Count(r => r.IsChecked);
            _countText.Text = n + " selected";
            _okButton.IsEnabled = n > 0;
        }

        /// <summary>Ticks the types that are visible, available and not flagged as duplicates by value.</summary>
        private void SelectAllNew()
        {
            foreach (PickerRow r in _view.Cast<PickerRow>())
            {
                if (r.IsAvailable && !r.IsFlagged) r.IsChecked = true;
            }
        }

        private void SelectNone()
        {
            foreach (PickerRow r in _rows) r.IsChecked = false;
        }

        // ---------- folder buttons ----------

        private void OnBrowse(object sender, RoutedEventArgs e)
        {
            OpenFolderDialog dialog = new OpenFolderDialog { Title = "Choose the library folder" };
            if (Directory.Exists(_folder)) dialog.InitialDirectory = _folder;

            if (dialog.ShowDialog(this) != true) return;

            _folder = dialog.FolderName;
            _saveFolder(_folder);
            Load();
        }

        private void OnOpenFolder(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _folder + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open the folder: " + ex.Message, Title);
            }
        }

        private static Button MakeButton(string text, RoutedEventHandler click, double width)
        {
            Button b = new Button { Content = text, Width = width, Margin = new Thickness(8, 0, 0, 0) };
            b.Click += click;
            return b;
        }
    }
}

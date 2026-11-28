using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NetworkScanner.Models;
using NetworkScanner.Services;
using NetworkScanner.ViewModels;

namespace NetworkScanner;

public partial class MainWindow : Window
{
    private static readonly string[] CustomFieldColumnNames = ["ColOwner", "ColLocation", "ColName"];

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        // Ctrl+F jumps to the search box.
        InputBindings.Add(new KeyBinding(
            new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }),
            Key.F,
            ModifierKeys.Control));

        if (DataContext is MainViewModel vm)
            vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var warnings = SafeFile.TakeWarnings();
        if (warnings.Count > 0)
        {
            MessageBox.Show(this, string.Join("\n\n", warnings), "Network Scanner — data file problem",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (!vm.ScanOnStartup && !DemoData.IsEnabled)
            return;

        try
        {
            await vm.StartScanCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            AppLog.Write("Startup scan failed", ex);
            vm.StatusText = $"Startup scan failed: {ex.Message}";
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsScanning))
            return;
        if (sender is not MainViewModel vm || vm.IsScanning)
            return;

        Dispatcher.BeginInvoke(AutosizeColumns);
    }

    private void AutosizeColumns()
    {
        HostsGrid.UpdateLayout();

        foreach (var column in HostsGrid.Columns)
            column.Width = DataGridLength.Auto;

        HostsGrid.UpdateLayout();
    }

    private void HostsGrid_OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit)
            return;
        if (e.Row.Item is not HostEntry host || DataContext is not MainViewModel vm)
            return;

        vm.PersistEditableFields(host);
    }

    private void ColumnMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem menu || menu.Tag is not string columnName)
            return;
        if (FindName(columnName) is not DataGridColumn column)
            return;

        column.Visibility = menu.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Dispatcher.BeginInvoke(AutosizeColumns);
    }

    private void ShowAllColumns_Click(object sender, RoutedEventArgs e)
    {
        ApplyColumnPreset(
            "ColIp", "ColOwner", "ColLocation", "ColName", "ColHostName", "ColNetBios",
            "ColMac", "ColVendor", "ColPing", "ColTtl", "ColOpenPorts", "ColAdvertised", "ColAlert");
    }

    /// <summary>One-shot: hides Owner, Location and Custom Name. Show all columns brings them back.</summary>
    private void HideCustomFields_Click(object sender, RoutedEventArgs e)
    {
        foreach (var pair in ColumnPairs())
        {
            if (!CustomFieldColumnNames.Contains(pair.ColumnName, StringComparer.Ordinal))
                continue;
            if (FindName(pair.ColumnName) is DataGridColumn column)
                column.Visibility = Visibility.Collapsed;
            pair.MenuItem.IsChecked = false;
        }

        Dispatcher.BeginInvoke(AutosizeColumns);
    }

    private void CompactLayout_Click(object sender, RoutedEventArgs e)
    {
        ApplyColumnPreset("ColIp", "ColOwner", "ColLocation", "ColName", "ColMac", "ColVendor");
    }

    private void ApplyColumnPreset(params string[] visibleColumns)
    {
        var visible = new HashSet<string>(visibleColumns, StringComparer.Ordinal);

        foreach (var pair in ColumnPairs())
        {
            var show = visible.Contains(pair.ColumnName);
            if (FindName(pair.ColumnName) is DataGridColumn column)
                column.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            pair.MenuItem.IsChecked = show;
        }

        Dispatcher.BeginInvoke(AutosizeColumns);
    }

    private IEnumerable<(string ColumnName, MenuItem MenuItem)> ColumnPairs()
    {
        yield return ("ColIp", MenuColIp);
        yield return ("ColOwner", MenuColOwner);
        yield return ("ColLocation", MenuColLocation);
        yield return ("ColName", MenuColName);
        yield return ("ColHostName", MenuColHostName);
        yield return ("ColNetBios", MenuColNetBios);
        yield return ("ColMac", MenuColMac);
        yield return ("ColVendor", MenuColVendor);
        yield return ("ColPing", MenuColPing);
        yield return ("ColTtl", MenuColTtl);
        yield return ("ColOpenPorts", MenuColOpenPorts);
        yield return ("ColAdvertised", MenuColAdvertised);
        yield return ("ColAlert", MenuColAlert);
    }

    private HostEntry? SelectedHost() =>
        HostsGrid.SelectedItem as HostEntry;

    private void CopyIp_Click(object sender, RoutedEventArgs e)
    {
        var host = SelectedHost();
        if (host is null || string.IsNullOrWhiteSpace(host.IpAddress))
            return;

        Clipboard.SetText(host.IpAddress);
    }

    private void CopyRow_Click(object sender, RoutedEventArgs e)
    {
        var host = SelectedHost();
        if (host is null || DataContext is not MainViewModel vm)
            return;

        ScanExportService.CopyHostsToClipboard([host], vm.MacChangeAlertsEnabled);
    }

    private void HostsGrid_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount > 1)
            return;

        var cell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell is null || cell.IsEditing || !IsEditableGridColumn(cell.Column))
            return;

        HostsGrid.CurrentCell = new DataGridCellInfo(cell);
        HostsGrid.BeginEdit(e);
    }

    private bool IsEditableGridColumn(DataGridColumn? column)
        => column == ColOwner || column == ColLocation || column == ColName;

    private void HostsGrid_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var cell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell?.Column != ColAlert)
            return;

        if (HostsGrid.SelectedItem is not HostEntry host || string.IsNullOrWhiteSpace(host.Alert))
            return;

        vm.AcknowledgeAlert(host);
        e.Handled = true;
    }

    private void HostsGridContextMenu_OnOpened(object sender, RoutedEventArgs e)
    {
        var host = SelectedHost();
        MenuClearAlert.IsEnabled = host is not null && !string.IsNullOrWhiteSpace(host.Alert);
    }

    private void ClearAlert_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
            return;

        var host = SelectedHost();
        if (host is null)
            return;

        vm.AcknowledgeAlert(host);
    }

    private static T? FindParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match)
                return match;
            child = VisualTreeHelper.GetParent(child);
        }

        return null;
    }
}
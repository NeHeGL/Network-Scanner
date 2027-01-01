using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NetworkScanner.Models;
using NetworkScanner.Services;
using NetworkScanner.ViewModels;

namespace NetworkScanner;

public partial class MainWindow : Window
{
    private readonly DataGridColumn[] _columns;
    private readonly MenuItem[] _columnMenus;

    // Positions in _columns (same order as the XAML).
    private const int IpCol = 0, OwnerCol = 1, LocationCol = 2, NameCol = 3, MacCol = 6, VendorCol = 7, AlertCol = 12;

    private readonly Dictionary<DataGridRow, HostEntry> _rows = [];

    public MainWindow()
    {
        InitializeComponent();

        _columns = [.. HostsGrid.Columns]; // taken before the user can drag them into another order
        _columnMenus =
        [
            MenuColIp, MenuColOwner, MenuColLocation, MenuColName, MenuColHostName, MenuColNetBios,
            MenuColMac, MenuColVendor, MenuColPing, MenuColTtl, MenuColOpenPorts, MenuColAdvertised, MenuColAlert
        ];

        HostsGrid.LoadingRow += OnLoadingRow;
        HostsGrid.UnloadingRow += OnUnloadingRow;
        HostsGrid.CellPointerPressed += OnCellPointerPressed;
        HostsGrid.CellEditEnded += OnCellEditEnded;

        // Ctrl+F (Cmd+F on a Mac) jumps to the search box.
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);

        Opened += OnOpened;
        Closing += (_, _) => HostsGrid.CommitEdit();

        if (DataContext is MainViewModel vm)
            vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private async void OnOpened(object? sender, EventArgs e)
    {
        Focus(); // so F5 and F1 work before anything has been clicked

        if (ViewModel is not { } vm)
            return;

        var warnings = SafeFile.TakeWarnings();
        if (warnings.Count > 0)
            await Dialogs.Show("Network Scanner — data file problem", string.Join("\n\n", warnings));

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

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == 0)
            return;

        SearchBox.Focus();
        SearchBox.SelectAll();
        e.Handled = true;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsScanning))
            return;
        if (sender is not MainViewModel vm || vm.IsScanning)
            return;

        AutosizeColumns();
    }

    /// <summary>Auto columns only ever grow, so reset them to measure the current contents again.</summary>
    private void AutosizeColumns() => Dispatcher.UIThread.Post(() =>
    {
        foreach (var column in _columns)
            column.Width = new DataGridLength(column.MinWidth);

        HostsGrid.UpdateLayout();

        foreach (var column in _columns)
            column.Width = DataGridLength.Auto;
    }, DispatcherPriority.Background);

    // ---- row colours ----

    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        var row = e.Row;
        Unwatch(row);
        if (row.DataContext is not HostEntry host)
            return;

        _rows[row] = host;
        host.PropertyChanged += OnRowHostChanged;
        row.Classes.Set("alt", row.Index % 2 == 1);
        SetRowClasses(row, host);
    }

    private void OnUnloadingRow(object? sender, DataGridRowEventArgs e) => Unwatch(e.Row);

    private void Unwatch(DataGridRow row)
    {
        if (_rows.Remove(row, out var host))
            host.PropertyChanged -= OnRowHostChanged;
    }

    private void OnRowHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(HostEntry.IsInactiveRow) or nameof(HostEntry.IsGateway)
            or nameof(HostEntry.IsLocalPc)))
            return;

        foreach (var (row, host) in _rows)
        {
            if (ReferenceEquals(host, sender))
                SetRowClasses(row, host);
        }
    }

    private static void SetRowClasses(DataGridRow row, HostEntry host)
    {
        row.Classes.Set("inactive", host.IsInactiveRow);
        row.Classes.Set("gateway", host.IsGateway && !host.IsInactiveRow);
        row.Classes.Set("localpc", host.IsLocalPc && !host.IsInactiveRow);
    }

    // ---- cells ----

    private void OnCellPointerPressed(object? sender, DataGridCellPointerPressedEventArgs e)
    {
        if (e.Row.DataContext is not HostEntry host)
            return;

        HostsGrid.SelectedItem = host; // so the right-click menu acts on the clicked row

        if (!e.PointerPressedEventArgs.GetCurrentPoint(HostsGrid).Properties.IsLeftButtonPressed)
            return;

        var column = e.Column;
        if (column == _columns[OwnerCol] || column == _columns[LocationCol] || column == _columns[NameCol])
        {
            // One click starts editing. Posted so the grid has made this cell current first.
            Dispatcher.UIThread.Post(() =>
            {
                HostsGrid.CurrentColumn = column;
                HostsGrid.BeginEdit();
            });
        }
        else if (column == _columns[AlertCol] && !string.IsNullOrWhiteSpace(host.Alert))
        {
            ViewModel?.AcknowledgeAlert(host);
        }
    }

    private void OnCellEditEnded(object? sender, DataGridCellEditEndedEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Commit && e.Row.DataContext is HostEntry host)
            ViewModel?.PersistEditableFields(host);
    }

    // ---- column menu ----

    private void ColumnMenu_Click(object? sender, RoutedEventArgs e)
    {
        for (var i = 0; i < _columnMenus.Length; i++)
            _columns[i].IsVisible = _columnMenus[i].IsChecked;

        AutosizeColumns();
    }

    private void ShowAllColumns_Click(object? sender, RoutedEventArgs e) => ShowColumns(_ => true);

    private void CompactLayout_Click(object? sender, RoutedEventArgs e) =>
        ShowColumns(i => i is IpCol or OwnerCol or LocationCol or NameCol or MacCol or VendorCol);

    /// <summary>One-shot: hides Owner, Location and Custom Name. Show all columns brings them back.</summary>
    private void HideCustomFields_Click(object? sender, RoutedEventArgs e) =>
        ShowColumns(i => _columnMenus[i].IsChecked && i is not (OwnerCol or LocationCol or NameCol));

    private void ShowColumns(Func<int, bool> visible)
    {
        for (var i = 0; i < _columns.Length; i++)
        {
            var show = visible(i);
            _columns[i].IsVisible = show;
            _columnMenus[i].IsChecked = show;
        }

        AutosizeColumns();
    }

    // ---- row menu ----

    private HostEntry? SelectedHost() => HostsGrid.SelectedItem as HostEntry;

    private async void CopyIp_Click(object? sender, RoutedEventArgs e)
    {
        var host = SelectedHost();
        if (host is null || string.IsNullOrWhiteSpace(host.IpAddress) || Clipboard is null)
            return;

        await Clipboard.SetTextAsync(host.IpAddress);
    }

    private async void CopyRow_Click(object? sender, RoutedEventArgs e)
    {
        var host = SelectedHost();
        if (host is null || ViewModel is not { } vm || Clipboard is null)
            return;

        await ScanExportService.CopyHostsToClipboardAsync(Clipboard, [host], vm.MacChangeAlertsEnabled);
    }

    private async void Forget_Click(object? sender, RoutedEventArgs e)
    {
        var host = SelectedHost();
        if (host is null || ViewModel is not { } vm || !MainViewModel.CanForget(host))
            return;

        HostsGrid.CommitEdit();

        var name = string.IsNullOrWhiteSpace(host.CustomName) ? host.IpAddress : host.CustomName;
        var message = $"Are you sure you want to forget \"{name}\" ({host.MacAddress})?\n\n" +
                      "Its Owner, Location, Custom Name and last-seen history will be deleted.";
        if (host.Status == "Alive")
            message += "\n\nThis device shows as online. If it still answers, the next scan will list it again.";

        if (await Dialogs.Confirm("Forget device", message, "Forget"))
            vm.ForgetDevice(host);
    }

    private void HostsGridContextMenu_OnOpening(object? sender, CancelEventArgs e)
    {
        MenuClearAlert.IsEnabled = !string.IsNullOrWhiteSpace(SelectedHost()?.Alert);
        MenuForget.IsEnabled = SelectedHost() is { } host && MainViewModel.CanForget(host);
    }

    private void ClearAlert_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedHost() is { } host)
            ViewModel?.AcknowledgeAlert(host);
    }
}

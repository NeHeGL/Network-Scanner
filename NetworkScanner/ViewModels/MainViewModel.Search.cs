using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Threading;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetworkScanner.Models;

namespace NetworkScanner.ViewModels;

/// <summary>Search box: filters the grid to rows where any column contains the text.</summary>
public partial class MainViewModel
{
    /// <summary>Every HostEntry property shown in a column; rows re-filter when these change.</summary>
    private static readonly string[] SearchableProperties =
    [
        nameof(HostEntry.IpAddress), nameof(HostEntry.Owner), nameof(HostEntry.Location),
        nameof(HostEntry.CustomName), nameof(HostEntry.HostName), nameof(HostEntry.NetBiosName),
        nameof(HostEntry.MacAddress), nameof(HostEntry.Vendor), nameof(HostEntry.ResponseTimeMs),
        nameof(HostEntry.Ttl), nameof(HostEntry.OpenPorts), nameof(HostEntry.Advertised),
        nameof(HostEntry.Alert)
    ];

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _searchSummary = "";

    public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

    private void InitializeSearch()
    {
        HostsView.Filter = item => item is HostEntry host && MatchesSearch(host);

        // The grid's view does not re-filter by itself when a row's values change mid-scan.
        Hosts.CollectionChanged += OnHostsCollectionChanged;
        ((INotifyCollectionChanged)HostsView).CollectionChanged += (_, _) => UpdateSearchSummary();
    }

    private readonly HashSet<HostEntry> _searchWatched = [];
    private bool _searchRefreshQueued;

    private void OnHostsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var host in _searchWatched)
                host.PropertyChanged -= OnSearchedValueChanged;
            _searchWatched.Clear();
            return;
        }

        foreach (HostEntry host in e.OldItems ?? Array.Empty<HostEntry>())
        {
            if (_searchWatched.Remove(host))
                host.PropertyChanged -= OnSearchedValueChanged;
        }

        foreach (HostEntry host in e.NewItems ?? Array.Empty<HostEntry>())
        {
            if (_searchWatched.Add(host))
                host.PropertyChanged += OnSearchedValueChanged;
        }
    }

    private void OnSearchedValueChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!HasSearchText || _searchRefreshQueued || !SearchableProperties.Contains(e.PropertyName))
            return;

        // Many values change at once; refresh the view a single time for all of them.
        _searchRefreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _searchRefreshQueued = false;
            RefreshView();
        }, DispatcherPriority.Background);
    }

    /// <summary>Not allowed while a cell is being edited, so it waits for the next change then.</summary>
    private void RefreshView()
    {
        if (!HostsView.IsEditingItem)
            HostsView.Refresh();
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchText));
        RefreshView();
        UpdateSearchSummary();
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    /// <summary>Rows currently visible in the grid (after search).</summary>
    public int VisibleHostCount => HostsView.Cast<object>().Count();

    private void UpdateSearchSummary()
    {
        SearchSummary = HasSearchText
            ? $"{VisibleHostCount} of {Hosts.Count} match"
            : "";
    }

    private bool MatchesSearch(HostEntry host)
    {
        var query = SearchText.Trim();
        if (query.Length == 0)
            return true;

        foreach (var value in SearchableValues(host))
        {
            if (value.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // Let MACs match regardless of separators: "04d9f5", "04-D9-F5" and "04:d9:f5" all find 04:D9:F5:...
        var compactQuery = StripMacSeparators(query);
        return compactQuery.Length >= 2 &&
               compactQuery.All(Uri.IsHexDigit) &&
               StripMacSeparators(host.MacAddress).Contains(compactQuery, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> SearchableValues(HostEntry host)
    {
        yield return host.IpAddress;
        yield return host.Owner;
        yield return host.Location;
        yield return host.CustomName;
        yield return host.HostName;
        yield return host.NetBiosName;
        yield return host.MacAddress;
        yield return host.Vendor;
        yield return host.ResponseTimeMs.ToString(CultureInfo.InvariantCulture);
        yield return host.Ttl.ToString(CultureInfo.InvariantCulture);
        yield return host.OpenPorts;
        yield return host.Advertised;
        yield return host.Alert;
    }

    private static string StripMacSeparators(string value) =>
        new(value.Where(c => c is not (':' or '-' or '.' or ' ')).ToArray());
}

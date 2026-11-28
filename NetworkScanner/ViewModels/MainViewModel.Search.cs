using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetworkScanner.Models;

namespace NetworkScanner.ViewModels;

/// <summary>Search box: filters the grid to rows where any column contains the text.</summary>
public partial class MainViewModel
{
    /// <summary>Every HostEntry property shown in a column; rows re-filter live when these change.</summary>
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

        // Re-filter rows whose values change mid-scan (e.g. a host name arrives after the row was added).
        if (HostsView is ICollectionViewLiveShaping live && live.CanChangeLiveFiltering)
        {
            foreach (var property in SearchableProperties)
                live.LiveFilteringProperties.Add(property);
            live.IsLiveFiltering = true;
        }

        ((INotifyCollectionChanged)HostsView).CollectionChanged += (_, _) => UpdateSearchSummary();
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchText));
        HostsView.Refresh();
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

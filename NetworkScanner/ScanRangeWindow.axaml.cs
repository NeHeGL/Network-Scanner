using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NetworkScanner;

public partial class ScanRangeWindow : Window
{
    public ScanRangeWindow() : this("", null)
    {
    }

    public ScanRangeWindow(string currentRange, string? detectedCidr)
    {
        InitializeComponent();
        RangeBox.Text = currentRange;
        DetectedHint.Text = string.IsNullOrWhiteSpace(detectedCidr)
            ? ""
            : $"This PC's detected subnet: {detectedCidr}";
        Opened += (_, _) =>
        {
            RangeBox.Focus();
            RangeBox.SelectAll();
        };
    }

    public string RangeText => RangeBox.Text ?? "";

    public bool UseDetectedNetwork { get; private set; }

    private void Ok_OnClick(object? sender, RoutedEventArgs e) => Close(true);

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => Close(false);

    private void UseDetected_OnClick(object? sender, RoutedEventArgs e)
    {
        UseDetectedNetwork = true;
        Close(true);
    }
}

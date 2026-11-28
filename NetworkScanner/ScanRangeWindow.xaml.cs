using System.Windows;

namespace NetworkScanner;

public partial class ScanRangeWindow : Window
{
    public ScanRangeWindow(string currentRange, string? detectedCidr)
    {
        InitializeComponent();
        RangeBox.Text = currentRange;
        RangeBox.SelectAll();
        RangeBox.Focus();
        DetectedHint.Text = string.IsNullOrWhiteSpace(detectedCidr)
            ? ""
            : $"This PC's detected subnet: {detectedCidr}";
    }

    public string RangeText => RangeBox.Text;

    public bool UseDetectedNetwork { get; private set; }

    private void Ok_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void UseDetected_OnClick(object sender, RoutedEventArgs e)
    {
        UseDetectedNetwork = true;
        DialogResult = true;
        Close();
    }
}
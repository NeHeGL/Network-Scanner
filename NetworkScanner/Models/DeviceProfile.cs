using System.Text.Json.Serialization;

namespace NetworkScanner.Models;

/// <summary>Owner, location, and custom name per MAC in device-custom.json.</summary>
public sealed class DeviceProfile
{
    public string Owner { get; set; } = "";
    public string Location { get; set; } = "";
    public string CustomName { get; set; } = "";

    /// <summary>Legacy JSON field; migrated to <see cref="CustomName"/> on load.</summary>
    [JsonPropertyName("DisplayName")]
    public string? DisplayName { get; set; }

    public void NormalizeLegacy()
    {
        if (string.IsNullOrWhiteSpace(CustomName) && !string.IsNullOrWhiteSpace(DisplayName))
            CustomName = DisplayName.Trim();
        DisplayName = null;
    }
}
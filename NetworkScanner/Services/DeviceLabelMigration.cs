using NetworkScanner.Models;

namespace NetworkScanner.Services;

public static class DeviceLabelMigration
{
    public static void MigrateFromMac(string fromMac, HostEntry host, DeviceProfileStore profiles)
    {
        if (!ArpTableService.IsResolvedMac(fromMac) || !ArpTableService.IsResolvedMac(host.MacAddress))
            return;

        if (MacAddressHelper.AreEqual(fromMac, host.MacAddress))
            return;

        if (!profiles.HasSavedProfile(host.MacAddress))
        {
            profiles.CopyProfile(fromMac, host.MacAddress);
            profiles.ApplyToHost(host);
        }
    }
}
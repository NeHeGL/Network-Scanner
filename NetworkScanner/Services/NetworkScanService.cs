using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetworkScanner.Models;

namespace NetworkScanner.Services;

public sealed class NetworkScanService
{
    private const int ResidualArpRefreshMs = 1500;
    private const int QuietStartStaggerMs = 35;
    private const int QuietProgressReportMs = 250;
    private const int QuietPingTimeoutMs = 700;
    private const int LatePassCount = 20;
    private const int LatePassPauseMs = 4000;
    private const int LatePassPingTimeoutMs = 1500;

    private static readonly int[] ProbePorts =
    [
        21, 22, 23, 25, 53, 80, 110, 135, 139, 143, 443, 445, 465, 587,
        993, 995, 1433, 3306, 3389, 5000, 5353, 5900, 8000, 8080, 8443, 3074
    ];

    public event Action<HostEntry>? HostUpdated;
    public event Action<int, int>? ProgressChanged;
    /// <summary>Percent complete (0–100) and what Deep scan is doing.</summary>
    public event Action<double, string>? ResidualProgress;
    public event Action<string>? QuietHostAbandoned;
    public event Action? BackgroundWorkCompleted;

    public int ResidualListenSeconds { get; set; } = 10;
    public bool DeepQuietScanEnabled { get; set; } = true;

    public async Task ScanAsync(
        IReadOnlyList<IPAddress> targets,
        int maxParallelism,
        CancellationToken cancellationToken)
    {
        var completed = 0;
        var total = targets.Count;
        var pingByIp = new ConcurrentDictionary<string, HostEntry>(StringComparer.OrdinalIgnoreCase);
        var discovered = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var macs = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxParallelism,
            CancellationToken = cancellationToken
        };

        // Phase 1: fast ICMP sweep (triggers ARP on most hosts).
        await Parallel.ForEachAsync(targets, options, async (ip, ct) =>
        {
            var entry = await PingProbeAsync(ip);
            pingByIp[ip.ToString()] = entry;
            var done = Interlocked.Increment(ref completed);
            ProgressChanged?.Invoke(done, total);

            if (entry.Status == "Alive")
                TryPublishAlive(ip.ToString(), entry, null, discovered, pingByIp, macs);
        });

        // Phase 2: quick ARP pass (no long global wait).
        await ArpTableService.PrimeArpAsync(targets, timeoutMs: 200, maxParallelism: 80, cancellationToken);
        await Task.Delay(450, cancellationToken);
        await ArpTableService.RefreshArpIntoAsync(macs, cancellationToken);
        LocalInterfaceMacResolver.FillMissingLocalMacs(macs, targets);

        foreach (var ip in targets)
        {
            var ipText = ip.ToString();
            if (discovered.ContainsKey(ipText))
                continue;

            pingByIp.TryGetValue(ipText, out var pingEntry);
            macs.TryGetValue(ipText, out var mac);
            if (pingEntry?.Status == "Alive")
                continue;

            if (!ArpTableService.IsResolvedMac(mac))
                continue;

            var stub = new HostEntry
            {
                IpAddress = ipText,
                MacAddress = mac!,
                Vendor = MacVendorLookup.Lookup(mac),
                Status = "Alive",
                ResponseTimeMs = -1
            };
            TryPublishAlive(ipText, stub, null, discovered, pingByIp, macs);
        }

        // Background: deep enrichment for known hosts + residual discovery for slow/sleeping devices.
        _ = RunBackgroundWorkAsync(targets, pingByIp, macs, discovered, maxParallelism, cancellationToken);
    }

    private void TryPublishAlive(
        string ipText,
        HostEntry entry,
        string? macOverride,
        ConcurrentDictionary<string, byte> discovered,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs)
    {
        if (!discovered.TryAdd(ipText, 0))
            return;

        if (macOverride is not null)
            entry.MacAddress = macOverride;
        else if (string.IsNullOrWhiteSpace(entry.MacAddress) && macs.TryGetValue(ipText, out var mac))
            entry.MacAddress = mac;

        pingByIp.TryGetValue(ipText, out var pingEntry);
        if (pingEntry is not null && pingEntry.ResponseTimeMs >= 0)
            entry.ResponseTimeMs = pingEntry.ResponseTimeMs;
        if (pingEntry is not null && pingEntry.Ttl >= 0)
            entry.Ttl = pingEntry.Ttl;

        if (string.IsNullOrWhiteSpace(entry.Vendor) && ArpTableService.IsResolvedMac(entry.MacAddress))
            entry.Vendor = MacVendorLookup.Lookup(entry.MacAddress);

        entry.Status = "Alive";
        HostUpdated?.Invoke(entry);
    }

    private async Task RunBackgroundWorkAsync(
        IReadOnlyList<IPAddress> targets,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs,
        ConcurrentDictionary<string, byte> discovered,
        int maxParallelism,
        CancellationToken cancellationToken)
    {
        try
        {
            var advertisedByIp = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var collect = CollectAdvertisementsAsync(advertisedByIp, discovered, cancellationToken);
            var enrich = EnrichOutstandingHostsAsync(
                targets, pingByIp, macs, discovered, advertisedByIp, maxParallelism, cancellationToken);
            var residual = DeepQuietScanEnabled
                ? RunResidualDiscoveryAsync(targets, pingByIp, macs, discovered, advertisedByIp, cancellationToken)
                : Task.CompletedTask;
            await Task.WhenAll(collect, enrich, residual);
        }
        catch (OperationCanceledException)
        {
            // Stop requested.
        }
        catch
        {
            // Background work best-effort.
        }
        finally
        {
            BackgroundWorkCompleted?.Invoke();
        }
    }

    private async Task CollectAdvertisementsAsync(
        ConcurrentDictionary<string, string> advertisedByIp,
        ConcurrentDictionary<string, byte> discovered,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await MulticastDiscoveryService.CollectAsync(
                TimeSpan.FromSeconds(2.5),
                cancellationToken);
            foreach (var pair in result)
                advertisedByIp[pair.Key] = pair.Value;
            PublishAdvertisementsForAlive(result, discovered);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // mDNS/SSDP listen is optional.
        }
    }

    private void PublishAdvertisementsForAlive(
        IReadOnlyDictionary<string, string> advertisedByIp,
        ConcurrentDictionary<string, byte> discovered)
    {
        foreach (var pair in advertisedByIp)
        {
            if (string.IsNullOrWhiteSpace(pair.Value) || !discovered.ContainsKey(pair.Key))
                continue;

            HostUpdated?.Invoke(new HostEntry
            {
                IpAddress = pair.Key,
                Advertised = pair.Value,
                Status = "" // text only: the default "Unknown" would mark an online row as not online
            });
        }
    }

    private async Task EnrichOutstandingHostsAsync(
        IReadOnlyList<IPAddress> targets,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs,
        ConcurrentDictionary<string, byte> discovered,
        ConcurrentDictionary<string, string> advertisedByIp,
        int maxParallelism,
        CancellationToken cancellationToken)
    {
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Min(maxParallelism, 40),
            CancellationToken = cancellationToken
        };

        await Parallel.ForEachAsync(targets, options, async (ip, ct) =>
        {
            if (!discovered.ContainsKey(ip.ToString()))
                return;

            await EnrichHostAndNotifyAsync(ip, pingByIp, macs, advertisedByIp, ct);
        });
    }

    private async Task EnrichHostAndNotifyAsync(
        IPAddress ip,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs,
        ConcurrentDictionary<string, string> advertisedByIp,
        CancellationToken cancellationToken)
    {
        var ipString = ip.ToString();
        pingByIp.TryGetValue(ipString, out var pingEntry);
        macs.TryGetValue(ipString, out var mac);
        mac ??= "";

        var hostName = await ResolveHostNameAsync(ip, cancellationToken);
        var netBios = await NetBiosService.GetNameAsync(ipString, cancellationToken);
        var openPorts = await ScanPortsAsync(ip, cancellationToken);
        advertisedByIp.TryGetValue(ipString, out var advertised);

        HostUpdated?.Invoke(new HostEntry
        {
            IpAddress = ipString,
            MacAddress = mac,
            Vendor = MacVendorLookup.Lookup(mac),
            HostName = hostName,
            NetBiosName = netBios,
            Status = "Alive",
            OpenPorts = openPorts,
            Advertised = advertised ?? "",
            ResponseTimeMs = pingEntry?.ResponseTimeMs ?? -1,
            Ttl = pingEntry?.Ttl ?? -1
        });
    }

    private async Task RunResidualDiscoveryAsync(
        IReadOnlyList<IPAddress> targets,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs,
        ConcurrentDictionary<string, byte> discovered,
        ConcurrentDictionary<string, string> advertisedByIp,
        CancellationToken cancellationToken)
    {
        var quietIps = new List<IPAddress>();
        foreach (var ip in targets)
        {
            if (!discovered.ContainsKey(ip.ToString()))
                quietIps.Add(ip);
        }

        if (quietIps.Count == 0)
        {
            ResidualProgress?.Invoke(100, "Finishing details…");
            return;
        }

        var durationMs = Math.Clamp(ResidualListenSeconds, 5, 30) * 1000;
        var probeIntervalMs = Math.Min(2000, Math.Max(800, durationMs / 4));
        var abandoned = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        // The first round of tries fills the first half of the bar, the late passes the second.
        var expectedMs = (double)(quietIps.Count * QuietStartStaggerMs + durationMs);
        var started = Environment.TickCount64;

        void ReportNow()
        {
            var stillTrying = CountStillTrying(quietIps, discovered, abandoned);
            if (stillTrying == 0)
                return;

            var percent = Math.Min(50, (Environment.TickCount64 - started) * 50 / expectedMs);
            ResidualProgress?.Invoke(percent, $"Deep scan: {stillTrying} address(es) remaining…");
        }

        ReportNow();

        using var probeGate = new SemaphoreSlim(48, 48);

        var arpLoop = ArpResidualRefreshLoopAsync(
            targets, pingByIp, macs, discovered, quietIps, abandoned, advertisedByIp, cancellationToken);

        var watches = new List<Task>(quietIps.Count);
        for (var i = 0; i < quietIps.Count; i++)
        {
            var startDelayMs = i * QuietStartStaggerMs;
            watches.Add(WatchQuietIpAsync(
                quietIps[i],
                startDelayMs,
                durationMs,
                probeIntervalMs,
                abandoned,
                discovered,
                pingByIp,
                macs,
                advertisedByIp,
                probeGate,
                ReportNow,
                cancellationToken));
        }

        var reporter = ResidualProgressReporterAsync(ReportNow, quietIps, discovered, abandoned, cancellationToken);

        await Task.WhenAll(watches.Append(arpLoop).Append(reporter));

        await RunLatePassesAsync(
            targets, pingByIp, macs, discovered, quietIps, advertisedByIp, cancellationToken);
    }

    /// <summary>
    /// Power-saving Wi-Fi devices (appliances, locks) can ignore several probes in a row and
    /// still be connected, so silent addresses get a few more widely spaced tries.
    /// </summary>
    private async Task RunLatePassesAsync(
        IReadOnlyList<IPAddress> targets,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs,
        ConcurrentDictionary<string, byte> discovered,
        IReadOnlyList<IPAddress> quietIps,
        ConcurrentDictionary<string, string> advertisedByIp,
        CancellationToken cancellationToken)
    {
        for (var pass = 0; pass < LatePassCount; pass++)
        {
            var silent = quietIps.Where(ip => !discovered.ContainsKey(ip.ToString())).ToList();
            if (silent.Count == 0)
                break;

            ResidualProgress?.Invoke(
                50 + pass * 50.0 / LatePassCount,
                $"Deep scan: extra try {pass + 1} of {LatePassCount} for sleeping devices…");

            await Task.Delay(LatePassPauseMs, cancellationToken);
            await ArpTableService.PrimeArpAsync(silent, LatePassPingTimeoutMs, maxParallelism: 48, cancellationToken);
            await ArpTableService.RefreshArpIntoAsync(macs, cancellationToken);
            PromoteDiscoveredFromArp(targets, pingByIp, macs, discovered, advertisedByIp, cancellationToken);
        }

        ResidualProgress?.Invoke(100, "Finishing details…");
    }

    private async Task ArpResidualRefreshLoopAsync(
        IReadOnlyList<IPAddress> targets,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs,
        ConcurrentDictionary<string, byte> discovered,
        IReadOnlyList<IPAddress> quietIps,
        ConcurrentDictionary<string, byte> abandoned,
        ConcurrentDictionary<string, string> advertisedByIp,
        CancellationToken cancellationToken)
    {
        while (CountStillTrying(quietIps, discovered, abandoned) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await ArpTableService.RefreshArpIntoAsync(macs, cancellationToken);
            LocalInterfaceMacResolver.FillMissingLocalMacs(macs, targets);
            PromoteDiscoveredFromArp(targets, pingByIp, macs, discovered, advertisedByIp, cancellationToken);

            await Task.Delay(ResidualArpRefreshMs, cancellationToken);
        }
    }

    private void PromoteDiscoveredFromArp(
        IReadOnlyList<IPAddress> targets,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs,
        ConcurrentDictionary<string, byte> discovered,
        ConcurrentDictionary<string, string> advertisedByIp,
        CancellationToken cancellationToken)
    {
        foreach (var ip in targets)
        {
            var ipText = ip.ToString();
            if (discovered.ContainsKey(ipText))
                continue;

            pingByIp.TryGetValue(ipText, out var pingEntry);
            macs.TryGetValue(ipText, out var mac);
            var pingAlive = pingEntry?.Status == "Alive";
            var arpAlive = ArpTableService.IsResolvedMac(mac);
            if (!pingAlive && !arpAlive)
                continue;

            TryPublishAlive(ipText, pingEntry ?? new HostEntry { IpAddress = ipText }, mac, discovered, pingByIp, macs);
            _ = EnrichHostAndNotifyAsync(ip, pingByIp, macs, advertisedByIp, cancellationToken);
        }
    }

    private async Task WatchQuietIpAsync(
        IPAddress ip,
        int startDelayMs,
        int durationMs,
        int probeIntervalMs,
        ConcurrentDictionary<string, byte> abandoned,
        ConcurrentDictionary<string, byte> discovered,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        ConcurrentDictionary<string, string> macs,
        ConcurrentDictionary<string, string> advertisedByIp,
        SemaphoreSlim probeGate,
        Action reportProgress,
        CancellationToken cancellationToken)
    {
        var ipText = ip.ToString();
        if (discovered.ContainsKey(ipText))
            return;

        if (startDelayMs > 0)
            await Task.Delay(startDelayMs, cancellationToken);

        if (discovered.ContainsKey(ipText))
            return;

        var watchEnd = Environment.TickCount64 + durationMs;

        try
        {
            while (Environment.TickCount64 < watchEnd)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (discovered.ContainsKey(ipText))
                    return;

                await probeGate.WaitAsync(cancellationToken);
                try
                {
                    await ProbeSilentHostAsync(ip, pingByIp, cancellationToken);
                    await ArpTableService.RefreshArpIntoAsync(macs, cancellationToken);
                    macs.TryGetValue(ipText, out var mac);
                    if (ArpTableService.IsResolvedMac(mac))
                    {
                        pingByIp.TryGetValue(ipText, out var pingEntry);
                        TryPublishAlive(ipText, pingEntry ?? new HostEntry { IpAddress = ipText }, mac, discovered, pingByIp, macs);
                        _ = EnrichHostAndNotifyAsync(ip, pingByIp, macs, advertisedByIp, cancellationToken);
                        reportProgress();
                        return;
                    }

                    pingByIp.TryGetValue(ipText, out var pingEntryAfter);
                    if (pingEntryAfter?.Status == "Alive")
                    {
                        TryPublishAlive(ipText, pingEntryAfter, null, discovered, pingByIp, macs);
                        _ = EnrichHostAndNotifyAsync(ip, pingByIp, macs, advertisedByIp, cancellationToken);
                        reportProgress();
                        return;
                    }
                }
                finally
                {
                    probeGate.Release();
                }

                if (discovered.ContainsKey(ipText))
                {
                    reportProgress();
                    return;
                }

                var waitMs = (int)Math.Min(probeIntervalMs, watchEnd - Environment.TickCount64);
                if (waitMs <= 0)
                    break;

                await Task.Delay(waitMs, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Best-effort per-address watch.
        }

        if (discovered.ContainsKey(ipText))
        {
            reportProgress();
            return;
        }

        if (abandoned.TryAdd(ipText, 0))
        {
            QuietHostAbandoned?.Invoke(ipText);
            reportProgress();
        }
    }

    private static async Task ResidualProgressReporterAsync(
        Action reportProgress,
        IReadOnlyList<IPAddress> quietIps,
        ConcurrentDictionary<string, byte> discovered,
        ConcurrentDictionary<string, byte> abandoned,
        CancellationToken cancellationToken)
    {
        while (CountStillTrying(quietIps, discovered, abandoned) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            reportProgress();
            await Task.Delay(QuietProgressReportMs, cancellationToken);
        }
    }

    private static int CountStillTrying(
        IReadOnlyList<IPAddress> quietIps,
        ConcurrentDictionary<string, byte> discovered,
        ConcurrentDictionary<string, byte> abandoned)
    {
        var count = 0;
        foreach (var ip in quietIps)
        {
            var ipText = ip.ToString();
            if (discovered.ContainsKey(ipText))
                continue;
            if (abandoned.ContainsKey(ipText))
                continue;
            count++;
        }

        return count;
    }

    private static async Task ProbeSilentHostAsync(
        IPAddress ip,
        ConcurrentDictionary<string, HostEntry> pingByIp,
        CancellationToken cancellationToken)
    {
        var ipText = ip.ToString();
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(ip, QuietPingTimeoutMs);
            if (reply.Status == IPStatus.Success)
            {
                pingByIp.AddOrUpdate(
                    ipText,
                    _ => new HostEntry
                    {
                        IpAddress = ipText,
                        Status = "Alive",
                        ResponseTimeMs = reply.RoundtripTime,
                        Ttl = reply.Options?.Ttl ?? -1
                    },
                    (_, existing) =>
                    {
                        existing.Status = "Alive";
                        existing.ResponseTimeMs = reply.RoundtripTime;
                        if (reply.Options?.Ttl is int ttl)
                            existing.Ttl = ttl;
                        return existing;
                    });
                return;
            }
        }
        catch
        {
            // Continue with L2/L4 nudge.
        }

        _ = await IsTcpPortOpenAsync(ip, 5353, 900, cancellationToken);
    }

    private static async Task<HostEntry> PingProbeAsync(IPAddress ip)
    {
        var entry = new HostEntry
        {
            IpAddress = ip.ToString(),
            Status = "No response"
        };

        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(ip, 900);
            if (reply.Status == IPStatus.Success)
            {
                entry.Status = "Alive";
                entry.ResponseTimeMs = reply.RoundtripTime;
                entry.Ttl = reply.Options?.Ttl ?? -1;
            }
        }
        catch
        {
            // Host may still answer ARP even when ICMP is blocked.
        }

        return entry;
    }

    private static async Task<string> ResolveHostNameAsync(IPAddress ip, CancellationToken cancellationToken)
    {
        try
        {
            var task = Dns.GetHostEntryAsync(ip);
            var completed = await Task.WhenAny(task, Task.Delay(2500, cancellationToken));
            if (completed != task)
            {
                // Observe the abandoned lookup so a late failure is not reported as unobserved.
                _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return "";
            }

            var entry = await task;
            if (entry.HostName.Equals(ip.ToString(), StringComparison.OrdinalIgnoreCase))
                return "";

            var alias = entry.Aliases.FirstOrDefault(a =>
                !a.Equals(entry.HostName, StringComparison.OrdinalIgnoreCase));
            return string.IsNullOrWhiteSpace(alias) ? entry.HostName : $"{entry.HostName} ({alias})";
        }
        catch
        {
            return "";
        }
    }

    private static async Task<string> ScanPortsAsync(IPAddress ip, CancellationToken cancellationToken)
    {
        var open = new List<int>();
        foreach (var port in ProbePorts)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            if (await IsTcpPortOpenAsync(ip, port, 300, cancellationToken))
                open.Add(port);
        }

        return open.Count == 0 ? "" : string.Join(", ", open);
    }

    private static async Task<bool> IsTcpPortOpenAsync(
        IPAddress ip,
        int port,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeoutMs);

            // The linked token enforces the timeout, so awaiting directly never leaves an
            // abandoned connect task to fault later (which flooded app.log).
            await client.ConnectAsync(ip, port, cts.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}
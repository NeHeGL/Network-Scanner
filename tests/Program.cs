// Checks for the Bonjour and UPnP listening behind the Advertised column.
using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using NetworkScanner.Services;
var t = typeof(MulticastDiscoveryService);
object? Call(string n, params object[] a) => t.GetMethod(n, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, a);
int failed = 0;
void Check(string what, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failed++; }

var m = new List<byte>();
void U16(int v) { m.Add((byte)(v >> 8)); m.Add((byte)v); }
byte[] N(string n) { var b = new List<byte>(); foreach (var l in n.Split('.')) { b.Add((byte)Encoding.UTF8.GetByteCount(l)); b.AddRange(Encoding.UTF8.GetBytes(l)); } b.Add(0); return b.ToArray(); }
void Header(int an) { m.Clear(); U16(0); U16(0x8400); U16(0); U16(an); U16(0); U16(0); }
void Rec(byte[] owner, int type, byte[] data) { m.AddRange(owner); U16(type); U16(1); U16(0); U16(120); U16(data.Length); m.AddRange(data); }
(List<string> services, List<string> hints) Parse(byte[] d) {
    var map = new ConcurrentDictionary<string, HashSet<string>>();
    var s = (List<string>)Call("ParseMdns", "10.0.0.5", d, map)!;
    return (s, map.TryGetValue("10.0.0.5", out var h) ? h.ToList() : new());
}

Header(1); Rec(N("_services._dns-sd._udp.local"), 12, N("_ipp._tcp.local"));
var r = Parse(m.ToArray());
Check("service list reply names the service", r.services.SequenceEqual(new[] { "_ipp._tcp.local" }) && r.hints.Contains("_ipp._tcp"));

// Compressed, as real devices send it: the owner is at offset 12, the target points back to it
Header(3);
Rec(N("_ipp._tcp.local"), 12, new byte[] { 6, (byte)'O', (byte)'f', (byte)'f', (byte)'i', (byte)'c', (byte)'e', 0xC0, 12 });
Rec(N("x.local"), 33, new byte[] { 0, 0, 0, 0, 2, 119 }.Concat(N("printer.local")).ToArray());
Rec(N("printer.local"), 1, new byte[] { 10, 0, 0, 5 });
r = Parse(m.ToArray());
Check("instance name with compression", r.hints.Contains("_ipp._tcp Office"));
Check("host name from SRV/A", r.hints.Contains("printer.local"));

Header(1); Rec(N("_airplay._tcp.local"), 12, N("Living Room.v2._airplay._tcp.local"));
Check("names with spaces and dots", Parse(m.ToArray()).hints.Contains("_airplay._tcp Living Room.v2"));

// A name pointing at itself must not loop
Header(1); m.AddRange(new byte[] { 0xC0, 12 }); U16(12); U16(1); U16(0); U16(1); U16(0);
Check("self-pointing name is ignored", Parse(m.ToArray()).hints.Count == 0);

var rnd = new Random(1); int threw = 0;
Header(2); Rec(N("_ipp._tcp.local"), 12, N("A._ipp._tcp.local")); Rec(N("h.local"), 1, new byte[] { 1, 2, 3, 4 });
var baseMsg = m.ToArray();
for (var i = 0; i < 200_000; i++) {
    var d = baseMsg.Take(rnd.Next(1, baseMsg.Length + 1)).ToArray();
    for (var k = rnd.Next(6); k > 0; k--) d[rnd.Next(d.Length)] = (byte)rnd.Next(256);
    try { Parse(d); } catch { threw++; }
}
Check($"200,000 damaged replies, {threw} crashed the parser", threw == 0);

var q = Encoding.ASCII.GetString((byte[])Call("BuildSsdpSearch")!);
Check("UPnP request: CR LF lines and closing blank line", q.EndsWith("ssdp:all\r\n\r\n") && !q.Contains("\r\r"));

if (args.Contains("live"))
{
    var found = await MulticastDiscoveryService.CollectAsync(TimeSpan.FromSeconds(2.5), default);
    Console.WriteLine($"LIVE: {found.Count} devices with text; {found.Values.Count(v => v.Contains("_tcp ") || v.Contains("_udp "))} with a device name; " +
        $"{found.Values.Count(v => v.Contains("_tcp") || v.Contains("_udp"))} with Bonjour; {found.Values.Count(v => v.Contains("SSDP"))} with UPnP");
    using var cts = new CancellationTokenSource(300);
    try { await MulticastDiscoveryService.CollectAsync(TimeSpan.FromSeconds(2.5), cts.Token); Check("Stop cancels the listen", false); }
    catch (OperationCanceledException) { Check("Stop cancels the listen", true); }
}

Console.WriteLine("failed: " + failed);
return failed;

using System.Text.Json;
using Net50.TestKit;
using Net50.World;

var requested = args.Length > 0 ? args[0] : "all";
var profiles = new[]
{
    new Profile("lan", 0, 0, 0),
    new Profile("good50", 25, 3, 0),
    new Profile("jitter50", 25, 8, 0),
    new Profile("lossy50", 25, 5, 3)
};

var selected = requested == "all"
    ? profiles
    : profiles.Where(p => string.Equals(p.Name, requested, StringComparison.OrdinalIgnoreCase)).ToArray();
if (selected.Length == 0)
{
    Console.Error.WriteLine($"Unknown profile '{requested}'. Use one of: {string.Join(", ", profiles.Select(p => p.Name))}, all.");
    return 2;
}

var results = new List<SmokeResult>();
foreach (var profile in selected)
{
    var result = RunProfile(profile);
    results.Add(result);
    Console.WriteLine($"{result.Profile}: host={result.HostHp} guest={result.GuestHp} trace={result.TraceEntries} {(result.Passed ? "PASS" : "FAIL")}");
}

Console.WriteLine(JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
return results.All(r => r.Passed) ? 0 : 1;

static SmokeResult RunProfile(Profile profile)
{
    using var harness = new DualClientHarness(
        oneWayLatencyMs: profile.OneWayLatencyMs,
        jitterMs: profile.JitterMs,
        packetLossPercent: profile.PacketLossPercent,
        seed: 1337 + profile.OneWayLatencyMs + profile.JitterMs);

    var enemy = new EntityKey(0xABCDEF);
    harness.SeedHost(new EntitySnapshot
    {
        Key = enemy,
        SceneEpoch = 1,
        AuthorityEpoch = 1,
        SceneAuthorityId = 1,
        Tick = 1,
        Revision = 1,
        Hp = 100,
        MaxHp = 100,
        Flags = EntityFlags.Active
    });

    for (var i = 0; i < 4; i++)
    {
        harness.SendGuestAttack(enemy, damage: 10, reportedHp: 90 - i * 10);
        harness.Advance(8, 16);
    }

    harness.HostEnemies.TryGet(enemy, out var host);
    harness.GuestEnemies.TryGet(enemy, out var guest);
    return new SmokeResult(
        profile.Name,
        profile.OneWayLatencyMs,
        profile.JitterMs,
        profile.PacketLossPercent,
        host.Hp,
        guest.Hp,
        harness.Trace.Entries.Count,
        host.Hp == guest.Hp);
}

internal sealed record Profile(string Name, int OneWayLatencyMs, int JitterMs, int PacketLossPercent);

internal sealed record SmokeResult(
    string Profile,
    int OneWayLatencyMs,
    int JitterMs,
    int PacketLossPercent,
    int HostHp,
    int GuestHp,
    int TraceEntries,
    bool Passed);

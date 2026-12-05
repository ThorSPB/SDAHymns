// Reads a dotnet-trace file taken with GC allocation ticks and prints where the bytes come from (D25):
// the top types, and the top app or framework frames on the allocating stacks.
//   dotnet run -- TRACE.nettrace [TOP]
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

var path = args[0];
var top = args.Length > 1 ? int.Parse(args[1]) : 25;
var etlx = TraceLog.CreateFromEventPipeDataFile(path);
using var log = new TraceLog(etlx);
var byType = new Dictionary<string, long>();
var byFrame = new Dictionary<string, long>();
var byLeafApp = new Dictionary<string, long>();
long total = 0;
foreach (var e in log.Events)
{
    if (e is not GCAllocationTickTraceData tick)
    {
        continue;
    }

    var bytes = tick.AllocationAmount64;
    total += bytes;
    byType[tick.TypeName ?? "?"] = byType.GetValueOrDefault(tick.TypeName ?? "?") + bytes;
    var seen = new HashSet<string>();
    string? firstOurs = null;
    for (var frame = e.CallStack(); frame is not null; frame = frame.Caller)
    {
        var name = frame.CodeAddress.FullMethodName;
        if (string.IsNullOrEmpty(name))
        {
            continue;
        }

        var module = frame.CodeAddress.ModuleName;
        var key = $"{module}!{name}";
        if (seen.Add(key))
        {
            byFrame[key] = byFrame.GetValueOrDefault(key) + bytes;
        }

        if (firstOurs is null && module.StartsWith("SDAHymns", StringComparison.OrdinalIgnoreCase))
        {
            firstOurs = key;
        }
    }

    var leaf = firstOurs ?? "(no app frame)";
    byLeafApp[leaf] = byLeafApp.GetValueOrDefault(leaf) + bytes;
}

const double MB = 1024 * 1024;
Console.WriteLine($"sampled allocations: {total / MB:0.0} MB");
Console.WriteLine("\n== types");
foreach (var (k, v) in byType.OrderByDescending(x => x.Value).Take(top))
{
    Console.WriteLine($"{v / MB,8:0.0} MB  {k}");
}

Console.WriteLine("\n== first app frame on the stack");
foreach (var (k, v) in byLeafApp.OrderByDescending(x => x.Value).Take(top))
{
    Console.WriteLine($"{v / MB,8:0.0} MB  {k}");
}

Console.WriteLine("\n== any frame (inclusive)");
foreach (var (k, v) in byFrame.OrderByDescending(x => x.Value).Take(top * 2))
{
    Console.WriteLine($"{v / MB,8:0.0} MB  {(k.Length > 170 ? k[..170] : k)}");
}

using System;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dgr.Solver.Planning;

namespace Dgr.Ue5Probe
{
    internal static class Program
    {
        public static async Task<int> Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            string processName = "PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping";
            string discoveryPath = BridgeSession.DefaultDiscoveryPath();
            string? offsetsPath = null;
            int intervalMs = 250;
            bool onceMode = false;
            bool mockMode = false;
            bool diagMode = false;
            bool searchRadar = false;
            string? targetEnding = null;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--process":
                        if (i + 1 < args.Length) processName = args[++i];
                        break;
                    case "--discovery":
                        if (i + 1 < args.Length) discoveryPath = args[++i];
                        break;
                    case "--offsets":
                        if (i + 1 < args.Length) offsetsPath = args[++i];
                        break;
                    case "--interval-ms":
                        if (i + 1 < args.Length && int.TryParse(args[++i], out int ms)) intervalMs = ms;
                        break;
                    case "--once":
                        onceMode = true;
                        break;
                    case "--mock":
                        mockMode = true;
                        break;
                    case "--diag":
                        diagMode = true;
                        break;
                    case "--search-radar":
                        searchRadar = true;
                        break;
                    case "--target-ending":
                        if (i + 1 < args.Length) targetEnding = EndingRoutePlanner.NormalizeTargetEnding(args[++i]);
                        break;
                    case "--help":
                    case "-h":
                        Console.WriteLine(
                            "Dgr.Ue5Probe - Zero-Injection Read-Only UE 5.8 Telemetry Bridge for Drunken Goddess Reflux\n" +
                            "Usage:\n" +
                            "  Dgr.Ue5Probe [--discovery <path>] [--process <name>] [--interval-ms 250] [--offsets <json>] [--search-radar] [--target-ending <END_000..END_100|auto_next_unowned|none>]\n" +
                            "  Dgr.Ue5Probe --once        Read one live snapshot from the running UE 5.8 process and print JSON\n" +
                            "  Dgr.Ue5Probe --mock        Connect to discovery WS, send one verified mock snapshot, and exit"
                        );
                        return 0;
                }
            }

            using var reader = new Ue5MemoryReader(processName)
            {
                OffsetsPath = offsetsPath,
                EnableSearchRadar = searchRadar,
                TargetEnding = targetEnding ?? EndingRoutePlanner.TargetNone
            };

            if (diagMode)
            {
                Console.WriteLine(reader.RunDiagnostics());
                return 0;
            }

            if (onceMode)
            {
                var jsonOpts = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                if (!reader.TryAttach(out string status))
                {
                    Console.WriteLine(JsonSerializer.Serialize(new { ok = false, attached = false, processName, status }, jsonOpts));
                    return 0;
                }
                LiveSnapshot? snap = reader.TryReadSnapshot();
                Console.WriteLine(JsonSerializer.Serialize(new { ok = snap != null, attached = true, processName, status, snapshot = snap }, jsonOpts));
                return 0;
            }

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };

            using var session = new BridgeSession(discoveryPath, reader, intervalMs, cliForceSearchRadar: searchRadar, cliTargetEnding: targetEnding);
            await session.RunLoopAsync(cts.Token, mockMode);
            return 0;
        }
    }
}

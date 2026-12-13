using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Dgr.Ue5Probe;
using Dgr.Ue5Probe.Actuator;

namespace Dgr.Solver.Tests;

internal static partial class InProcessNativeTests
{
    private const ulong Left = 0x180000, Middle = 0x181000, Right = 0x182000;
    private static readonly AutopilotRuntimeConfig Joined = new()
    {
        BridgeMode = "soul_takeover", AllowModelAct = true, FemmeEnabled = true, AllowModelSpeak = true
    };

    private sealed class Stage : INativeStage
    {
        public bool SupportsFemme => true;
        public bool SupportsSubtitle => true;
        public readonly List<ulong> Chosen = new();
        public readonly List<string> Lines = new();
        public int Released, Hidden;
        public ulong Owner;
        public SubtitleState Display = SubtitleState.Opening;
        public FemmeResult Commit = FemmeResult.Confirmed;
        public FemmeWindow Held;
        public void Activate(ulong id, bool second = false) => Held = new()
        {
            Id = id, RemainingMs = 2000, First = Right, Second = second ? 0 : Left, Count = second ? 1 : 2
        };

        public FemmeResult Choose(FemmeOp op, ulong main, int timeout, ulong id, ulong glass, out FemmeWindow window)
        {
            window = Held;
            if (Held.Id == 0) return FemmeResult.Idle;
            if (op == FemmeOp.Poll) return FemmeResult.Waiting;
            Assert(op == FemmeOp.Disarm || id == Held.Id, "stale native window");
            Held = default;
            if (op != FemmeOp.Choose) { Released++; return FemmeResult.Fallback; }
            Assert(glass != 0 && (glass == window.First || glass == window.Second), "non-candidate passed to Select");
            Chosen.Add(glass);
            return Commit;
        }

        public SubtitleState Subtitle(SubtitleOp op, ulong dialogue, ulong lease, string? line)
        {
            if (op == SubtitleOp.Show)
            {
                if (Owner != 0) return SubtitleState.Busy;
                Owner = lease;
                Lines.Add(line!);
                return SubtitleState.Opening;
            }
            if (Owner != lease) return SubtitleState.Interrupted;
            if (op == SubtitleOp.Withdraw) { Owner = 0; Hidden++; }
            return Display;
        }
    }

    private static LiveSnapshot Board() => MakeSnap(focus: MakeFocus(), handles: new NativeActionHandles(
        MainGameSubsystemPtr: 0x10000, DirectorAscPtr: 0x20000, DialogueSubsystemPtr: 0x30000,
        ActiveMainGameStateClass: "GA_MainGameState_SelectGlassBartender_C",
        CupSlotActorPtrs: new Dictionary<int, ulong> { [2] = Right, [0] = Left, [1] = Middle })) with
    {
        CurrentActor = "femme",
        FemmeCups = [new(0, false, 1, null), new(1, true, 1, null), new(2, false, 1, 5)]
    };

    private static SubtitleRequest Line() => new(Guid.NewGuid().ToString(), "署名", "局内短句");
    private static JsonElement Wire(object obj) => JsonSerializer.SerializeToElement(obj, JsonSerializerOptions.Default);
    public static void SubtitleLifecycle()
    {
        var stage = new Stage();
        var reports = new List<string>();
        var sub = new SubtitleScheduler(stage, x => reports.Add(Wire(x).GetProperty("status").GetString()!));
        var s = Board();
        var first = Line();
        sub.Enqueue(first, Joined, 0);
        sub.Enqueue(first, Joined, 10);
        sub.Tick(s with { UiFocus = MakeFocus(dialogueWaitingNext: true) }, true, 300);
        Assert(stage.Lines.Count == 0 && reports.SequenceEqual(["accepted"]), "original dialogue must win");
        sub.Tick(s, true, 500);
        sub.Tick(s, true, 540);
        Assert(stage.Lines.Single() == "署名：局内短句" && reports.Count == 1, "opening is not display");
        stage.Display = SubtitleState.Visible;
        sub.Tick(s, true, 600);
        sub.Enqueue(Line(), Joined, 750);
        Assert(reports.SequenceEqual(["accepted", "displayed", "unavailable"]), "separate receipt and cooldown");
        sub.Tick(s, true, 3099);
        Assert(stage.Hidden == 0, "2.5s starts at visible confirmation");
        sub.Tick(s, true, 3100);
        Assert(stage.Hidden == 1, "release on time");
        sub.Enqueue(Line(), Joined, 4000);
        sub.Tick(s, true, 4001);
        sub.Tick(s, true, 4020);
        stage.Owner = 99;
        sub.Tick(s, true, 4050);
        Assert(stage.Owner == 99 && reports.Last() == "interrupted", "never hide an original prompt");
    }

    public static void SubtitleCleanup()
    {
        var stage = new Stage();
        var reports = new List<string>();
        var sub = new SubtitleScheduler(stage, x => reports.Add(Wire(x).GetProperty("status").GetString()!));
        var cfg = Joined with { SayCooldownMs = 0 };
        var s = Board();
        sub.Enqueue(Line(), cfg, 0);
        sub.Tick(s with { UiFocus = MakeFocus(gameMenu: true) }, true, 900);
        sub.Tick(s, true, 1000);
        Assert(reports.Last() == "expired" && stage.Owner == 0, "expired prompt cannot appear later");
        sub.Enqueue(Line(), cfg, 1100);
        sub.Tick(s, true, 1120);
        sub.Tick(s with { NativeHandles = s.NativeHandles! with { DialogueSubsystemPtr = 42 } }, true, 1150);
        Assert(stage.Hidden == 1 && reports.Last() == "interrupted", "world change cleanup");
        sub.Enqueue(Line(), cfg, 1200);
        sub.Tick(s, true, 1201);
        sub.Enqueue(Line(), cfg, 1202);
        sub.Enqueue(Line(), cfg, 1203);
        Assert(reports.Last() == "unavailable", "only one waiting job");
        sub.Tick(s, false, 1210);
        Assert(stage.Hidden == 2 && reports.TakeLast(2).SequenceEqual(["interrupted", "unavailable"]), "revoke both");
        sub.Enqueue(Line(), cfg, 1300);
        sub.Tick(s, true, 1310);
        sub.Reset();
        sub.Reset();
        Assert(stage.Hidden == 3 && stage.Owner == 0, "disconnect exactly once");

        sub.Enqueue(Line(), cfg, 1400);
        sub.Tick(s, true, 1401);
        sub.Enqueue(Line(), cfg, 1402);
        sub.Revoke();
        Assert(stage.Hidden == 3 && reports.Last() == "unavailable", "revoke on socket must not enter UE");
        var after = new SubtitleRequest(Guid.NewGuid().ToString(), "重开", "新字幕");
        sub.Enqueue(after, cfg, 1403);
        sub.Tick(s, true, 1410);
        Assert(stage.Hidden == 4 && reports.Last() == "interrupted" && stage.Lines.Last() == "重开：新字幕",
            "rapid re-enable must withdraw the old lease without dropping the new line");
        sub.Reset();
    }

    public static void DoubleGlass()
    {
        var stage = new Stage();
        var frames = new List<JsonElement>();
        var seat = new FemmeSeat(stage, x => frames.Add(Wire(x)));
        var s = Board();
        stage.Activate(14);
        seat.Tick(s, Joined, 0);
        seat.Tick(s, Joined, 100);
        var request = frames.Single();
        string first = request.GetProperty("turnToken").GetString()!;
        Assert(Wire(seat.Request(s, first, 640)!).GetProperty("deadlineMs").GetInt32() == 1360 &&
            seat.Request(s, first, 2000) == null, "queued prompt must not extend the native deadline");
        Assert(request.GetProperty("solverTopK").GetArrayLength() == 0 &&
            !request.ToString().Contains("首选") && !request.ToString().Contains("drink:cup_1") &&
            request.GetProperty("legalActions")[0].GetProperty("actionId").GetString() == "drink:cup_0", "filtered and ordered");
        Assert(!seat.Respond("late", "drink:cup_0", Joined, 120) &&
            seat.Respond(first, "drink:cup_0", Joined, 130) &&
            !seat.Respond(first, "drink:cup_2", Joined, 140), "exactly one response");
        Assert(stage.Chosen.Count == 0, "socket thread must not run native code");
        seat.Tick(s, Joined, 150);
        Assert(seat.Request(s, first, 160) == null, "never publish a request for a closed window");
        Assert(frames.Last().GetProperty("status").GetString() == "confirmed", "confirm after actual selection");
        stage.Activate(15, second: true);
        var second = s with { FemmeCups = s.FemmeCups.Select(c => c.Slot == 0 ? c with { Consumed = true } : c).ToArray() };
        seat.Tick(second, Joined, 170);
        string token = frames.Last().GetProperty("turnToken").GetString()!;
        Assert(token != first && !seat.Respond(first, "drink:cup_2", Joined, 190) &&
            seat.Respond(token, "drink:cup_2", Joined, 200), "second ability needs its own token");
        seat.Tick(second, Joined, 220);
        Assert(stage.Chosen.SequenceEqual([Left, Right]) && stage.Released == 0 && frames.Count == 4, "double drink order");
    }

    public static void GlassFallback()
    {
        foreach (string cause in new[] { "epoch", "turn", "pointer", "late", "pause", "revoke", "illegal", "disconnect", "uncertain" })
        {
            var stage = new Stage { Commit = FemmeResult.Uncertain };
            var frames = new List<JsonElement>();
            var seat = new FemmeSeat(stage, x => frames.Add(Wire(x)));
            var s = Board();
            stage.Activate(1);
            seat.Tick(s, Joined, 0);
            string token = frames.Single().GetProperty("turnToken").GetString()!;
            bool accepted = seat.Respond(token, cause == "illegal" ? "drink:cup_1" : "drink:cup_2", Joined, cause == "late" ? 2000 : 250);
            Assert(accepted == (cause is not ("illegal" or "late")), cause);
            if (cause == "epoch") s = s with { CupOrderEpoch = 2 };
            if (cause == "turn") s = s with { Turn = 3 };
            if (cause == "pointer") s = s with { NativeHandles = s.NativeHandles! with { CupSlotActorPtrs = new Dictionary<int, ulong> { [2] = Left, [0] = Right } } };
            var cfg = Joined with { AutopilotPaused = cause == "pause", AllowModelAct = cause != "revoke" };
            if (cause == "disconnect") seat.Reset();
            seat.Tick(s, cfg, cause == "late" ? 2001 : 300);
            seat.Reset();
            bool unsure = cause == "uncertain";
            Assert(stage.Chosen.Count == (unsure ? 1 : 0) && stage.Released == (unsure ? 0 : 1), cause);
            if (cause != "disconnect") Assert(frames.Last().GetProperty("status").GetString() == (unsure ? "uncertain" : "fallback") &&
                frames.Last().GetProperty("executedActionId").GetString() == "", "do not invent a commit");
        }
    }

    // Minimal UE memory image. The real reader resolves both PE profiles, object and name tables, ASC and cup positions.
    private sealed class TableImage
    {
        public readonly FakeInMemoryAccessor Memory = new();
        private readonly byte[] _bytes = new byte[0x100000];
        private const ulong Base = 0x100000;
        public void Put(ulong address, ulong value) => BitConverter.GetBytes(value).CopyTo(_bytes, (int)(address - Base));
        public void Byte(ulong address, byte value) => _bytes[address - Base] = value;
        public void Phase(bool pour) => Put(0x151018, pour ? 300UL : 240UL);
        public TableImage(bool patch)
        {
            Memory.WriteSegment(Memory.ModuleBase, ShippingHeader(patch));
            Memory.WriteSegment(Base, _bytes);
            ulong table = Memory.ModuleBase + (patch ? 0x891DB00UL : 0x8916980UL);
            Memory.WriteSegment(table, BitConverter.GetBytes(0x101000UL));
            Memory.WriteSegment(table + 8, BitConverter.GetBytes(3));
            Memory.WriteSegment(Memory.ModuleBase + (patch ? 0x884FB10UL : 0x8848990UL), BitConverter.GetBytes(0x102000UL));
            Put(0x101000, 0x103000);
            Name(60, "BCS_MainGameSubsystem");
            Name(120, "BCS_PlayerProgressSubsystem");
            Name(180, "BCS_DialogueSubsystem");
            Name(240, "GA_MainGameState_SelectGlassBartender_C");
            Name(300, "GA_MainGameState_PlayDrinkToBoard_C");
            for (ulong i = 0; i < 3; i++)
            {
                ulong obj = 0x110000 + i * 0x1000;
                Put(0x103008 + 24 * i, obj);
                Put(obj + 0x10, obj + 0x800);
                Put(obj + 0x818, (i + 1) * 60);
            }
            Put(0x1100A8, 0x120000);
            Put(0x1100B0, 0x121000);
            Put(0x1100B8, 0x122000);
            Put(0x1101E8, 0x123000);
            Put(0x11037C, 2);
            Put(0x120330, 0x130000);
            Put(0x121340, 0x131000);
            Put(0x122340, 0x132000);
            Put(0x131124, 5);
            Put(0x13112C, 15);
            Put(0x132124, 4);
            Put(0x13212C, 12);
            Put(0x130520, 0x140000);
            Put(0x130528, 1);
            Put(0x140010, 0x150000);
            Byte(0x140028, 1);
            Put(0x150010, 0x151000);
            Phase(false);
            Put(0x123310, 0x160000);
            Put(0x123318, 3);
            Put(0x160000, Right);
            Put(0x160008, Middle);
            Put(0x160010, Left);
            foreach (ulong cup in new[] { Left, Middle, Right })
            {
                Put(cup + 0x1B8, cup + 0x500);
                Put(cup + 0x610, BitConverter.DoubleToUInt64Bits(cup == Left ? -20 : cup == Right ? 20 : 0));
                Put(cup + 0x2E0, cup + 0x700);
                Put(cup + 0x734, 9999);
                Put(cup + 0x7B0, cup == Left ? 17UL : cup == Right ? 5UL : 3UL);
            }
            Byte(Left + 0x2ED, 1); // private player reveal
            Byte(Right + 0x2EF, 1);
            Put(Middle + 0x2F0, 0x121000);
        }

        public void Name(int index, string name)
        {
            int pos = 0x2000 + index * 2;
            BitConverter.GetBytes((ushort)(name.Length << 6)).CopyTo(_bytes, pos);
            Encoding.ASCII.GetBytes(name).CopyTo(_bytes, pos + 2);
        }
    }

    public static void FemmeReader()
    {
        foreach (bool patch in new[] { false, true })
        {
            var image = new TableImage(patch);
            using var reader = new Ue5MemoryReader(image.Memory) { FemmeView = true };
            var s = reader.TryReadSnapshot()!;
            Assert(FemmeView.Ready(s) && s.CurrentActor == "femme" && s.FemmeCups.Count == 3 &&
                s.FemmeCups[0].KnownProof == null && s.FemmeCups[1].Consumed && s.FemmeCups[2].KnownProof == 5 &&
                s.PublicProofs.Count == 0 && s.SolverTable == null && s.PlayerTricks.Count == 0, "invalid independent seat");
            string first = JsonSerializer.Serialize(FemmeView.Board(s, true));
            image.Put(Left + 0x7B0, 49);
            image.Byte(Left + 0x2ED, 0);
            Assert(first == JsonSerializer.Serialize(FemmeView.Board(reader.TryReadSnapshot()!, true)), "hidden identity leaked");
            image.Put(Middle + 0x610, BitConverter.DoubleToUInt64Bits(-23));
            var moved = reader.TryReadSnapshot()!;
            Assert(moved.FemmeCups.Select(c => c.Slot).SequenceEqual([0, 2]) && moved.CupOrderEpoch == s.CupOrderEpoch,
                "a picked glass moving over a legal slot cannot steal that slot or invalidate the pending choice");
            image.Put(Middle + 0x610, 0);
            image.Put(0x11037C, 3);
            image.Put(Middle + 0x2F0, 0);
            image.Phase(true);
            foreach (var cup in new[] { Right, Left, Middle }) image.Byte(cup + 0x2ED, 1);
            Assert(reader.TryReadSnapshot()!.PublicProofs.SequenceEqual([3, 5, 49]), "public pour must be sorted");
            image.Phase(false);
            image.Put(Middle + 0x2F0, 0x121000);
            Assert(reader.TryReadSnapshot()!.PublicProofs.Count == 3, "never subtract the other seat's hidden glass");
            image.Byte(0x110458, 1);
            var scene = reader.TryReadSnapshot()!;
            Assert(!scene.InMatch && !FemmeView.Ready(scene) && scene.EndingPlan == null && scene.Exploration == null,
                "no player exploration or solver in cutscene");
            image.Byte(0x110458, 0);
            Assert(reader.TryReadSnapshot()!.PublicProofs.Count == 0, "don't carry the last pour into a new scene");
        }
    }

    public static int RunStageLoopback(string discovery, string version)
    {
        var image = new TableImage(version == "1.0.1.3088");
        using var reader = new Ue5MemoryReader(image.Memory);
        Assert(reader.TryAttach(out _) && reader.GameVersion == version + "-UE5.8", "wrong simulation profile");
        var stage = new Stage { Display = SubtitleState.Visible };
        var native = new RecordingNativeGameBridge();
        var sup = new InProcessNativeSupervisor(native);
        using var bridge = new BridgeSession(discovery, reader, 33, inputDriver: new MockInputDriver(),
            inProcessNativeMode: true, supervisor: sup, stage: stage);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var task = bridge.RunLoopAsync(cts.Token);
        int issued = 0;
        while (!cts.IsCancellationRequested && !task.IsCompleted)
        {
            bridge.OnGameThreadTick();
            if (sup.Config.CanChooseGlass && stage.Hidden >= 1 && issued == stage.Chosen.Count && issued < 2)
            {
                if (issued == 1) image.Put(Left + 0x2F0, 0x122000);
                stage.Activate((ulong)++issued, second: issued == 2);
            }
            if (issued == 2 && stage.Chosen.Count == 2 && !sup.Config.FemmeEnabled) break;
            Thread.Sleep(10);
        }
        cts.Cancel();
        try { task.GetAwaiter().GetResult(); } catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        bridge.OnGameThreadTick();
        Assert(stage.Chosen.SequenceEqual([Left, Right]) && stage.Released == 0 && native.Calls.Count == 0, "wrong seat or double submission");
        Assert(stage.Lines.SequenceEqual(["测试席：先说一句", "临时名：左杯"]) && stage.Hidden == 2, "subtitle lifecycle");
        return 0;
    }
}

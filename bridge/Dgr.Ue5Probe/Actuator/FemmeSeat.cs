using System;
using System.Collections.Generic;
using System.Linq;

namespace Dgr.Ue5Probe.Actuator;

// Deliberately no general snapshot serializer here: the other seat's data must never cross the wire.
internal static class FemmeView
{
    internal static bool Ready(LiveSnapshot? s) =>
        s is { InMatch: true, PlayerBusted: false, FemmeBusted: false,
            NativeHandles: { MainGameSubsystemPtr: not 0, DirectorAscPtr: not 0, IsSearchEventScene: false } }
        && s.Phase != "round_settling" && s.UiFocus is not
            ({ IsGameMenuOpen: true } or { IsSettingConfirmModalOpen: true } or { IsDifficultySelectOpen: true });

    private static string Rules(LiveSnapshot s) =>
        string.Join("+", s.ComboRules.Prepend(s.ActiveRule).Select(r => r.DisplayNameZh)) +
        (s.IsReverseGlassSelect ? "（交换选杯）" : "");

    internal static object Board(LiveSnapshot s, bool supported) => !s.InMatch
        ? new { view = "femme", s.InMatch, femmeReady = false, s.Phase }
        : new
    {
        view = "femme", s.InMatch, s.Round, s.Turn, s.Phase,
        currentActor = s.Phase == "trick_and_drink" ? s.CurrentActor : null,
        femmeReady = supported && Ready(s),
        player = new { drunk = s.PlayerDrunk, cap = s.PlayerCap },
        femme = new { drunk = s.FemmeDrunk, cap = s.FemmeCap },
        s.FamRuleGauge, activeRule = new { name = Rules(s) }, s.PublicProofs, s.FemmeCups
    };

    internal static string Summary(LiveSnapshot s)
    {
        string pour = s.PublicProofs.Count == 0 ? "" : $"｜倒酒时公开度数（无序）:{string.Join("/", s.PublicProofs)}";
        string cups = string.Join("、", s.FemmeCups.OrderBy(c => c.Slot).Select(c =>
            $"{Label(c.Slot)}{(c.Consumed ? "已选" : c.KnownProof is int p ? $"{p}°" : "未知")}" +
            (c.Multiplier > 1 ? $"(杯倍率×{c.Multiplier})" : "")));
        return $"第{s.Round}轮第{s.Turn}手｜女主席{s.FemmeDrunk}/{s.FemmeCap}，玩家{s.PlayerDrunk}/{s.PlayerCap}" +
            $"｜梵诡:{Rules(s)}，量表{s.FamRuleGauge}{pour}｜{cups}";
    }

    internal static string Label(int slot) => slot switch { 0 => "左杯", 1 => "中杯", 2 => "右杯", _ => "未知杯位" };
}

// One native WaitDelay completion = one token, including the second activation of a double drink.
// All entry points are serialized by the session lock. Only Tick/Reset call into the engine.
internal sealed class FemmeSeat(INativeStage stage, Action<object> publish, Action<LiveSnapshot, string>? postRequest = null)
{
    private sealed record Turn(ulong Id, ulong Main, int Round, int Number, int Epoch, string Token,
        KeyValuePair<int, ulong>[] Slots, long Until);
    private Turn? _turn;
    private string? _response;
    private bool _armed;

    internal bool Pending(string token, long now) =>
        _turn is { } t && t.Token == token && _response == null && now < t.Until;

    // The game clock starts at the held callback, not when the WebSocket writer catches up.
    internal object? Request(LiveSnapshot s, string token, long now)
    {
        if (!Pending(token, now)) return null;
        var t = _turn!;
        return new
        {
            type = "decision_request", actor = "femme", turnToken = token, deadlineMs = t.Until - now,
            waitForever = false, s.Round, s.Turn, s.Phase, boardSummaryZh = FemmeView.Summary(s),
            legalActions = t.Slots.Select(c => new { actionId = $"drink:cup_{c.Key}", labelZh = FemmeView.Label(c.Key) }).ToArray(),
            solverTopK = Array.Empty<object>(), fallbackActionId = "native"
        };
    }

    internal bool Respond(string token, string action, AutopilotRuntimeConfig cfg, long now)
    {
        if (!cfg.CanChooseGlass || !Pending(token, now)) return false;
        bool legal = _turn!.Slots.Any(c => action == $"drink:cup_{c.Key}");
        _response = legal ? action : "native";
        return legal;
    }

    internal void Reset()
    {
        if (_armed) stage.Choose(FemmeOp.Disarm, 0, 0, 0, 0, out _);
        _armed = false;
        _turn = null;
        _response = null;
    }

    private void Close(FemmeResult result, ulong id)
    {
        if (_turn is not { } t) return;
        _turn = null;
        string? action = _response;
        _response = null;
        if (id != t.Id) result = FemmeResult.Cancelled;
        bool confirmed = result == FemmeResult.Confirmed && action != null && action != "native";
        publish(new
        {
            type = "decision_ack", actor = "femme", turnToken = t.Token,
            executedActionId = confirmed ? action : "", ok = confirmed, fallbackUsed = result == FemmeResult.Fallback,
            status = confirmed ? "confirmed" : result switch
            {
                FemmeResult.Fallback => "fallback",
                FemmeResult.Cancelled or FemmeResult.Idle => "cancelled",
                _ => "uncertain"
            }
        });
    }

    internal void Tick(LiveSnapshot? snap, AutopilotRuntimeConfig cfg, long now)
    {
        bool active = cfg.CanChooseGlass && FemmeView.Ready(snap) && stage.SupportsFemme;
        if (!active && !_armed) return;
        _armed = active;
        ulong main = snap?.NativeHandles?.MainGameSubsystemPtr ?? 0;
        var result = stage.Choose(active ? FemmeOp.Poll : FemmeOp.Disarm, main, cfg.DecisionHardDeadlineMs,
            0, 0, out var window);
        if (result != FemmeResult.Waiting)
        {
            Close(result, window.Id);
            return;
        }

        var s = snap!;
        var h = s.NativeHandles!;
        if (_turn != null && _turn.Id != window.Id) Close(FemmeResult.Cancelled, _turn.Id);
        ulong[] glasses = [window.First, window.Second, window.Third];
        var slots = h.CupSlotActorPtrs?.Where(kv => kv.Key is >= 0 and <= 2 && kv.Value != 0 &&
            glasses.Take(window.Count).Contains(kv.Value) && s.FemmeCups.Any(c => c.Slot == kv.Key && !c.Consumed))
            .OrderBy(kv => kv.Key).ToArray() ?? [];
        bool valid = active && h.ActiveMainGameStateClass == "GA_MainGameState_SelectGlassBartender_C" &&
            s.CurrentActor == "femme" && s.Phase == "trick_and_drink" &&
            window.Id != 0 && window.Count is >= 1 and <= 3 && window.RemainingMs > 0 &&
            slots.Length == window.Count && slots.Select(kv => kv.Value).Distinct().Count() == window.Count;

        if (valid && _turn == null)
        {
            var t = _turn = new(window.Id, main, s.Round, s.Turn, s.CupOrderEpoch,
                $"f_{Guid.NewGuid():N}", slots, now + window.RemainingMs);
            if (postRequest != null) postRequest(s, t.Token);
            else publish(Request(s, t.Token, now)!);
            return;
        }

        valid &= _turn is { } current && current.Main == main && current.Round == s.Round && current.Number == s.Turn &&
            current.Epoch == s.CupOrderEpoch && current.Slots.SequenceEqual(slots) && now < current.Until;
        if (valid && _response == null) return;
        ulong glass = valid ? slots.FirstOrDefault(c => _response == $"drink:cup_{c.Key}").Value : 0;
        var status = stage.Choose(glass != 0 ? FemmeOp.Choose : FemmeOp.Release, main, 0, window.Id, glass, out var closed);
        Close(status, closed.Id);
    }
}

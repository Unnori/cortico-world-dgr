using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Dgr.Ue5Probe.Actuator;

public enum SubtitleOp { Show = 1, Inspect, Withdraw }
public enum SubtitleState { Interrupted = -2, Failed = -1, Busy = 0, Opening, Visible, Unavailable }
public enum FemmeOp { Disarm, Poll, Choose, Release }
public enum FemmeResult { Idle, Waiting, Confirmed, Fallback, Cancelled, Uncertain }

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct FemmeWindow
{
    public ulong Id, First, Second, Third;
    public int Count, RemainingMs;
}

public interface INativeStage
{
    bool SupportsFemme { get; }
    bool SupportsSubtitle { get; }
    FemmeResult Choose(FemmeOp op, ulong main, int timeoutMs, ulong id, ulong glass, out FemmeWindow window);
    SubtitleState Subtitle(SubtitleOp op, ulong dialogue, ulong lease, string? line = null);
}

internal sealed record SubtitleRequest(string RequestId, string SpeakerName, string Line)
{
    internal static SubtitleRequest? Read(JsonElement msg)
    {
        static string Field(JsonElement m, string key) =>
            m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        string id = Field(msg, "requestId");
        return Guid.TryParseExact(id, "D", out _) ? new(id, Field(msg, "speakerName"), Field(msg, "line")) : null;
    }

    internal bool Valid => ValidText(SpeakerName, 16) && ValidText(Line, 80);
    private static bool ValidText(string text, int limit) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= limit * 2 && text.EnumerateRunes().Count() <= limit &&
        !text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');
}

// Enqueue only touches managed state. All UObject access, including cleanup, happens on GameThread.
internal sealed class SubtitleScheduler(INativeStage stage, Action<object> publish)
{
    private sealed record Job(SubtitleRequest Request, long Received, ulong Lease, ulong Dialogue = 0, long? Shown = null);
    private Job? _waiting, _active;
    private bool _withdrawActive;
    private ulong _nextLease;
    private long? _lastSent;
    private readonly Queue<string> _seen = new();

    private void Report(SubtitleRequest line, string status) =>
        publish(new { type = "say_ack", requestId = line.RequestId, status });

    internal void Enqueue(SubtitleRequest request, AutopilotRuntimeConfig cfg, long now)
    {
        if (_seen.Contains(request.RequestId)) return;
        _seen.Enqueue(request.RequestId);
        if (_seen.Count > 64) _seen.Dequeue();
        if (!request.Valid) { Report(request, "failed"); return; }
        if (!cfg.AllowModelSpeak || _waiting != null ||
            (_lastSent is long last && now - last < cfg.SayCooldownMs))
        {
            Report(request, "unavailable");
            return;
        }
        _waiting = new(request, now, ++_nextLease);
        _lastSent = now;
        Report(request, "accepted");
    }

    internal void Reset()
    {
        Withdraw(null);
        _withdrawActive = false;
        _waiting = null;
        _lastSent = null;
        _seen.Clear();
    }

    // Invalidate the old jobs immediately, even if permission is restored before GameThread runs.
    internal void Revoke()
    {
        if (_waiting is { } waiting) Report(waiting.Request, "unavailable");
        _waiting = null;
        _withdrawActive = _active != null;
    }

    internal void FlushRevocation()
    {
        if (!_withdrawActive) return;
        _withdrawActive = false;
        Withdraw("interrupted");
    }

    private void Withdraw(string? status)
    {
        if (_active is not { } job) return;
        _active = null;
        var result = stage.Subtitle(SubtitleOp.Withdraw, job.Dialogue, job.Lease);
        if (status != null) Report(job.Request, status);
        else if (result == SubtitleState.Failed) Report(job.Request, "failed");
    }

    internal void Tick(LiveSnapshot? snap, bool allowed, long now)
    {
        FlushRevocation();
        if (_waiting == null && _active == null) return;
        var dialogue = snap?.NativeHandles?.DialogueSubsystemPtr ?? 0;
        var focus = snap?.UiFocus;
        bool usable = allowed && snap is { InMatch: true } && dialogue != 0 && focus != null;
        bool busy = !usable || focus!.DialogueWaitingForNext || focus.IsGameMenuOpen ||
            focus.IsSettingConfirmModalOpen || focus.IsDifficultySelectOpen || focus.ChoiceCount > 0 ||
            (focus.DialogueVisible && !string.IsNullOrWhiteSpace(focus.DialogueText)) ||
            snap!.NativeHandles!.IsSearchEventScene || snap.Phase == "round_settling";

        if (_active is { } current)
        {
            var state = busy || current.Dialogue != dialogue ? SubtitleState.Interrupted :
                stage.Subtitle(SubtitleOp.Inspect, dialogue, current.Lease);
            if (state is not (SubtitleState.Visible or SubtitleState.Opening))
                Withdraw(state == SubtitleState.Failed ? "failed" : "interrupted");
            else if (current.Shown is long start)
            {
                if (state != SubtitleState.Visible) Withdraw("interrupted");
                else if (now - start >= 2500) Withdraw(null);
            }
            else if (state == SubtitleState.Visible)
            {
                _active = current with { Shown = now };
                Report(current.Request, "displayed");
            }
            else if (now - current.Received >= 1600) Withdraw("failed");
        }

        if (_waiting is not { } next) return;
        if (!usable || (next.Dialogue != 0 && next.Dialogue != dialogue) || now - next.Received >= 1000)
        {
            _waiting = null;
            Report(next.Request, usable && now - next.Received >= 1000 ? "expired" : "unavailable");
            return;
        }
        if (next.Dialogue == 0) _waiting = next = next with { Dialogue = dialogue };
        if (busy || _active != null) return;
        var result = stage.Subtitle(SubtitleOp.Show, dialogue, next.Lease, $"{next.Request.SpeakerName}：{next.Request.Line}");
        if (result == SubtitleState.Busy) return;
        _waiting = null;
        _active = next;
        if (result is not (SubtitleState.Opening or SubtitleState.Visible))
            Withdraw(result == SubtitleState.Unavailable ? "unavailable" : "failed");
    }
}

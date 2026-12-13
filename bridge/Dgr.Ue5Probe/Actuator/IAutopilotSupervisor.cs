namespace Dgr.Ue5Probe.Actuator
{
    /// <summary>
    /// Unified autopilot supervisor contract shared by both:
    /// - DiscreteActuatorSupervisor (external zero-injection SendInput W/A/S/D + Enter), and
    /// - InProcessNativeSupervisor (in-process direct UE 5.8 C++ calls, background-safe, zero SendInput).
    /// </summary>
    public interface IAutopilotSupervisor
    {
        AutopilotRuntimeConfig Config { get; }
        AutopilotStatusId Status { get; }
        string DetailZh { get; }
        string? ActiveRescueToken { get; }
        PendingDecisionRequest? PendingDecision { get; }
        int RescueStepsUsed { get; }
        bool IsHumanTakeoverPaused { get; }

        void UpdateConfig(AutopilotRuntimeConfig nextConfig);
        void NotifyHumanTakeover(string reasonZh);
        AutopilotStatusId ToggleEmergencyStop();
        void DegradeToAdvisor(string reasonZh);
        void TripCircuitBreaker(string reasonZh);
        DecisionAck SubmitPetDecision(string turnToken, string actionId, LiveSnapshot currentSnap);
        RescueCommandResult ExecuteRescueCommand(
            LiveSnapshot snap,
            int gamePid,
            string action,
            string? rescueToken,
            string? keyName,
            int? durationMs,
            double? deltaYaw,
            double? deltaPitch,
            double? nx,
            double? ny,
            bool showGrid,
            string? reasonZh);
        SupervisorTickOutput Tick(LiveSnapshot snap, int gamePid);
    }
}

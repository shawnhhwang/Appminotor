using AppMonitor.Core.Configuration;
using AppMonitor.Core.Models;
using AppMonitor.Core.Services;
using Xunit;

namespace AppMonitor.Tests;

public sealed class StateMachineTests
{
    private sealed class FakeTimeProvider : ITimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        public void AdvanceSeconds(double seconds) => UtcNow = UtcNow.AddSeconds(seconds);
        public void AdvanceMinutes(double minutes) => UtcNow = UtcNow.AddMinutes(minutes);
    }

    private static TargetConfig CreateProcessTarget(
        TargetType type = TargetType.Process,
        int? threshold = 2,
        bool? immediateStart = true,
        int? maxRestarts = 3,
        int? windowMinutes = 10,
        int? graceSeconds = 30,
        int? cooldownSeconds = 15,
        int? circuitResetMinutes = 0) => new()
    {
        Id = "t1",
        Name = "Test Target",
        Enabled = true,
        Type = type,
        ConsecutiveFailureThreshold = threshold,
        RestartImmediatelyWhenNotRunning = immediateStart,
        MaxRestartsInWindow = maxRestarts,
        RestartWindowMinutes = windowMinutes,
        StartupGracePeriodSeconds = graceSeconds,
        MinRestartCooldownSeconds = cooldownSeconds,
        CircuitResetMinutes = circuitResetMinutes,
        Process = new ProcessTargetConfig { ProcessName = "app", ExecutablePath = "app.exe" }
    };

    [Fact]
    public void NotRunning_StartsImmediately_WhenConfigured()
    {
        var clock = new FakeTimeProvider();
        var sm = new TargetStateMachine(CreateProcessTarget(immediateStart: true), new TargetDefaults(), clock);

        var action = sm.Evaluate(isProcessRunning: false, isHealthy: false, isDegraded: false, pid: null, latencyMs: null, "未執行");

        Assert.Equal(TargetAction.Start, action);
    }

    [Fact]
    public void Unresponsive_RequiresConsecutiveFailuresBeforeRestart()
    {
        var clock = new FakeTimeProvider();
        var sm = new TargetStateMachine(CreateProcessTarget(threshold: 2), new TargetDefaults(), clock);

        var first = sm.Evaluate(isProcessRunning: true, isHealthy: false, isDegraded: false, pid: 100, latencyMs: null, "無回應");
        Assert.Equal(TargetAction.None, first);
        Assert.Equal(TargetState.Failing, sm.State);

        var second = sm.Evaluate(isProcessRunning: true, isHealthy: false, isDegraded: false, pid: 100, latencyMs: null, "無回應");
        Assert.Equal(TargetAction.Restart, second);
    }

    [Fact]
    public void ApiOnly_NeverTriggersRestart()
    {
        var clock = new FakeTimeProvider();
        var target = new TargetConfig
        {
            Id = "api",
            Name = "External API",
            Enabled = true,
            Type = TargetType.ApiOnly,
            ApiCheck = new ApiCheckConfig { Url = "https://example.com/health" }
        };
        var sm = new TargetStateMachine(target, new TargetDefaults(), clock);

        for (var i = 0; i < 5; i++)
        {
            var action = sm.Evaluate(isProcessRunning: false, isHealthy: false, isDegraded: false, pid: null, latencyMs: 500, "500 Error");
            Assert.Equal(TargetAction.None, action);
            Assert.Equal(TargetState.Failing, sm.State);
        }
    }

    [Fact]
    public void GracePeriod_SuppressesFailuresAfterRestart()
    {
        var clock = new FakeTimeProvider();
        var sm = new TargetStateMachine(CreateProcessTarget(graceSeconds: 30, immediateStart: true), new TargetDefaults(), clock);

        sm.BeginRestart("啟動中");
        sm.CompleteRestart(success: true, newPid: 200, errorMessage: null);
        Assert.Equal(TargetState.Cooldown, sm.State);

        clock.AdvanceSeconds(15);
        var duringGrace = sm.Evaluate(isProcessRunning: true, isHealthy: false, isDegraded: false, pid: 200, latencyMs: null, "啟動尚未就緒");
        Assert.Equal(TargetAction.None, duringGrace);
        Assert.Equal(TargetState.Cooldown, sm.State);

        clock.AdvanceSeconds(20);
        var afterGrace = sm.Evaluate(isProcessRunning: false, isHealthy: false, isDegraded: false, pid: null, latencyMs: null, "程序已退出");
        Assert.Equal(TargetAction.Start, afterGrace);
    }

    [Fact]
    public void AntiFlapping_OpensCircuitAfterMaxRestartsInWindow()
    {
        var clock = new FakeTimeProvider();
        var sm = new TargetStateMachine(
            CreateProcessTarget(maxRestarts: 3, windowMinutes: 10, graceSeconds: 0, cooldownSeconds: 10),
            new TargetDefaults(),
            clock);

        for (var i = 0; i < 3; i++)
        {
            var action = sm.Evaluate(isProcessRunning: false, isHealthy: false, isDegraded: false, pid: null, latencyMs: null, "crash");
            Assert.Equal(TargetAction.Start, action);
            sm.BeginRestart("start");
            sm.CompleteRestart(true, 100 + i, null);
            clock.AdvanceSeconds(15);
        }

        var circuitAction = sm.Evaluate(isProcessRunning: false, isHealthy: false, isDegraded: false, pid: null, latencyMs: null, "crash again");
        Assert.Equal(TargetAction.CircuitOpened, circuitAction);
        Assert.Equal(TargetState.CircuitOpen, sm.State);

        // Manual reset clears circuit
        sm.ResetCircuit();
        Assert.Equal(TargetState.Pending, sm.State);
        Assert.Equal(0, sm.ToSnapshot().RestartsInWindow);
    }

    [Fact]
    public void CircuitBreaker_AutoResets_WhenConfigured()
    {
        var clock = new FakeTimeProvider();
        var sm = new TargetStateMachine(
            CreateProcessTarget(maxRestarts: 1, windowMinutes: 5, graceSeconds: 0, cooldownSeconds: 0, circuitResetMinutes: 2),
            new TargetDefaults(),
            clock);

        Assert.Equal(TargetAction.Start, sm.Evaluate(false, false, false, null, null, "down"));
        sm.BeginRestart("start");
        sm.CompleteRestart(true, 1, null);

        Assert.Equal(TargetAction.CircuitOpened, sm.Evaluate(false, false, false, null, null, "down"));
        Assert.Equal(TargetState.CircuitOpen, sm.State);

        clock.AdvanceMinutes(3);
        var afterReset = sm.Evaluate(true, true, false, 1, 20, "recovered");
        Assert.Equal(TargetAction.None, afterReset);
        Assert.Equal(TargetState.Healthy, sm.State);
    }

    [Fact]
    public void PauseAndResume_SkipsEvaluation()
    {
        var clock = new FakeTimeProvider();
        var sm = new TargetStateMachine(CreateProcessTarget(), new TargetDefaults(), clock);

        sm.Pause();
        Assert.Equal(TargetState.Paused, sm.State);
        Assert.Equal(TargetAction.None, sm.Evaluate(false, false, false, null, null, "down"));

        sm.Resume();
        Assert.Equal(TargetAction.Start, sm.Evaluate(false, false, false, null, null, "down"));
    }

    [Fact]
    public void Degraded_SetsYellowStateWithoutRestart()
    {
        var clock = new FakeTimeProvider();
        var sm = new TargetStateMachine(CreateProcessTarget(type: TargetType.ProcessAndApi), new TargetDefaults(), clock);

        var action = sm.Evaluate(isProcessRunning: true, isHealthy: true, isDegraded: true, pid: 50, latencyMs: 4000, "慢");
        Assert.Equal(TargetAction.None, action);
        Assert.Equal(TargetState.Degraded, sm.State);
    }
}

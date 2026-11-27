using AutoDndController.Models;
using AutoDndController.Units;
using Xunit;

namespace AutoDndController.Tests;

public sealed class RequirementTests
{
    [Fact]
    public void TC_REQ_01_StabilizationBoundary_0_9sVs1_0s()
    {
        var env = new FakeSystemEnvironment
        {
            ProcessName = "code.exe",
            Title = "Program.cs"
        };
        var analyzer = new RecordingAnalyzer();
        using var sensor = new ContextSensorUnit(env, analyzer);

        sensor.PollActiveWindow();
        env.AdvanceSeconds(0.9);
        sensor.PollActiveWindow();
        Assert.Empty(analyzer.Calls);
        Assert.Null(sensor.LastConfirmedWindow);

        env.AdvanceSeconds(0.1);
        sensor.PollActiveWindow();
        Assert.Single(analyzer.Calls);
        Assert.NotNull(sensor.LastConfirmedWindow);
    }

    [Fact]
    public void TC_REQ_02_ThresholdsBoundary_EnterExitAndAway()
    {
        using var db = new TempDbScope();
        var env = new FakeSystemEnvironment();
        var overlay = new FakeOverlayHost();
        var actuator = new ActuatorUiUnit(env, overlay);
        var history = new PolicyHistoryUnit(db.DbPath, () => env.Now);
        var ctrl = new StateControllerUnit(
            actuator, history, clock: () => env.Now);
        actuator.AttachStateController(ctrl);

        ctrl.EvaluateState(true, true, 0);
        env.AdvanceSeconds(119);
        ctrl.EvaluateState(true, true, 0);
        Assert.Equal(0, overlay.ShowCount);

        env.AdvanceSeconds(1);
        ctrl.EvaluateState(true, true, 0);
        Assert.Equal(1, overlay.ShowCount);
        Assert.Equal(ProposalType.Enter, ctrl.PendingProposal);

        actuator.OnAcceptClick();
        Assert.Equal(FocusState.Active, ctrl.CurrentState);
        Assert.True(env.DndState);

        env.AdvanceSeconds(50);
        ctrl.EvaluateState(true, true, 0);
        ctrl.EvaluateState(false, false, 0);
        env.AdvanceSeconds(599);
        ctrl.EvaluateState(false, false, 0);
        Assert.Equal(1, overlay.ShowCount);

        env.AdvanceSeconds(1);
        ctrl.EvaluateState(false, false, 0);
        Assert.Equal(2, overlay.ShowCount);
        Assert.Equal(ProposalType.Exit, ctrl.PendingProposal);

        actuator.OnRejectClick();
        env.AdvanceSeconds(3700);
        ctrl.EvaluateState(true, true, 0);
        ctrl.EvaluateState(true, true, 899);
        Assert.Equal(FocusState.Active, ctrl.CurrentState);

        ctrl.EvaluateState(true, true, 900);
        Assert.Equal(FocusState.Rest, ctrl.CurrentState);
        Assert.False(env.DndState);
        Assert.Equal(2, overlay.ShowCount);
    }

    [Fact]
    public void TC_REQ_03_WeightedCooldownAndExpiredNotCounted()
    {
        using var db = new TempDbScope();
        var env = new FakeSystemEnvironment();
        var overlay = new FakeOverlayHost();
        var actuator = new ActuatorUiUnit(env, overlay);
        var history = new PolicyHistoryUnit(db.DbPath, () => env.Now);
        var ctrl = new StateControllerUnit(
            actuator, history, clock: () => env.Now);
        actuator.AttachStateController(ctrl);

        void TriggerEnterProposal()
        {
            ctrl.EvaluateState(true, true, 0);
            env.AdvanceSeconds(120);
            ctrl.EvaluateState(true, true, 0);
        }

        TriggerEnterProposal();
        actuator.OnCountdownElapsed();
        Assert.Equal(0, ctrl.RejectCount);
        Assert.Equal(DateTime.MinValue, ctrl.CooldownUntil);

        TriggerEnterProposal();
        actuator.OnRejectClick();
        Assert.Equal(1, ctrl.RejectCount);
        Assert.Equal(env.Now.AddMinutes(15), ctrl.CooldownUntil);

        env.AdvanceSeconds(14 * 60);
        ctrl.EvaluateState(true, true, 0);
        Assert.Equal(ProposalType.None, ctrl.PendingProposal);

        env.AdvanceSeconds(2 * 60);
        TriggerEnterProposal();
        actuator.OnRejectClick();
        Assert.Equal(2, ctrl.RejectCount);
        Assert.Equal(env.Now.AddMinutes(30), ctrl.CooldownUntil);

        env.AdvanceSeconds(31 * 60);
        TriggerEnterProposal();
        actuator.OnRejectClick();
        Assert.Equal(3, ctrl.RejectCount);
        Assert.Equal(env.Now.AddMinutes(60), ctrl.CooldownUntil);

        env.AdvanceSeconds(61 * 60);
        TriggerEnterProposal();
        actuator.OnRejectClick();
        Assert.Equal(4, ctrl.RejectCount);
        Assert.Equal(env.Now.AddMinutes(60), ctrl.CooldownUntil);
    }

    [Fact]
    public void TC_REQ_04_HybridClassificationWorkingSetAndCache()
    {
        var classifier = new FakeSemanticClassifier();
        classifier.Scores["C# AsyncAwait Docs - Chrome"] = 0.92f;
        var state = new RecordingStateController();
        var analyzer = new ContextAnalyzerUnit(classifier, state);

        ContextResult r1 = analyzer.AnalyzeContext("devenv.exe", "App", 0);
        ContextResult r2 = analyzer.AnalyzeContext("kakaotalk.exe", "Chat", 0);
        ContextResult r3 = analyzer.AnalyzeContext(
            "chrome.exe", "C# AsyncAwait Docs - Chrome", 0);
        ContextResult r4 = analyzer.AnalyzeContext(
            "chrome.exe", "C# AsyncAwait Docs - Chrome", 0);
        ContextResult r5 = analyzer.AnalyzeContext("wt.exe", "PowerShell", 0);

        Assert.True(r1.IsWork);
        Assert.False(r2.IsWork);
        Assert.False(r2.IsWorkingSet);
        Assert.True(r3.IsWork);
        Assert.True(r3.IsWorkingSet);
        Assert.Equal(1, classifier.CallCount);
        Assert.True(r4.IsWork);
        Assert.Equal(1, classifier.CallCount);
        Assert.Equal(1, analyzer.CacheCount);
        Assert.True(r5.IsWorkingSet);
        Assert.Equal(3, analyzer.WorkingSetCount);
    }

    [Fact]
    public void TC_REQ_05_OfflinePersistenceAndFocusStats()
    {
        using var db = new TempDbScope();
        var now = new DateTime(2026, 11, 27, 12, 0, 0);
        var history = new PolicyHistoryUnit(db.DbPath, () => now);

        UserPolicyConfig custom = UserPolicyConfig.CreateDefault();
        custom.EnterSec = 180;
        custom.AppRules["rider64.exe"] = Category.Work;
        history.SaveUserPolicy(custom);

        var reloaded = new PolicyHistoryUnit(db.DbPath, () => now)
            .LoadUserPolicy();
        Assert.Equal(180, reloaded.EnterSec);
        Assert.Equal(Category.Work, reloaded.AppRules["rider64.exe"]);

        history.SaveSessionLog(now.AddMinutes(-60), now.AddMinutes(-30));
        history.SaveSessionLog(now.AddMinutes(-20), now.AddMinutes(-5));
        history.SaveProposalResult(ProposalType.Enter, ProposalResult.Accepted);
        history.SaveProposalResult(ProposalType.Exit, ProposalResult.Accepted);
        history.SaveProposalResult(ProposalType.Enter, ProposalResult.Rejected);
        history.SaveProposalResult(ProposalType.Enter, ProposalResult.Expired);

        StatsSummary stats = history.GetFocusStatistics(7);
        Assert.Equal(45, stats.FocusMinutes);
        Assert.Equal(4, stats.ProposalCount);
        Assert.Equal(2, stats.AcceptCount);
        Assert.Equal(50.0, stats.AcceptRate);
    }

    [Fact]
    public void TC_REQ_06_NonActivateFullscreenAndLockScreenSuppression()
    {
        var env = new FakeSystemEnvironment();
        var overlay = new FakeOverlayHost();
        var actuator = new ActuatorUiUnit(env, overlay);

        actuator.ShowProposal("방해금지 켜기");
        Assert.True(overlay.IsVisible);
        Assert.Equal(ActuatorUiUnit.WsExNoActivate, overlay.LastExStyle);
        Assert.True(overlay.LastTopMost);
        Assert.Equal(15, overlay.LastTimeoutSec);

        overlay.Close();
        env.FullscreenActive = true;
        actuator.ShowProposal("전체화면 중 제안");
        Assert.False(overlay.IsVisible);

        var analyzer = new RecordingAnalyzer();
        using var sensor = new ContextSensorUnit(env, analyzer);
        env.ProcessName = string.Empty;
        env.Title = string.Empty;
        sensor.PollActiveWindow();
        Assert.Empty(analyzer.Calls);
    }
}

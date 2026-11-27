using AutoDndController.Models;
using AutoDndController.Units;
using Xunit;

namespace AutoDndController.Tests;

public sealed class DesignTests
{
    [Fact]
    public void TC_DES_01_Unit1ToUnit2DataCoupling()
    {
        var env = new FakeSystemEnvironment
        {
            ProcessName = "chrome.exe",
            Title = "SQLite Index Design Guide",
            IdleSec = 5
        };
        var classifier = new FakeSemanticClassifier();
        classifier.Scores["SQLite Index Design Guide"] = 0.85f;
        var state = new RecordingStateController();
        var analyzer = new ContextAnalyzerUnit(classifier, state);
        using var sensor = new ContextSensorUnit(env, analyzer);

        sensor.PollActiveWindow();
        env.AdvanceSeconds(1.0);
        sensor.PollActiveWindow();

        Assert.Single(state.Calls);
        Assert.Equal((true, true, 5), state.Calls[0]);
    }

    [Fact]
    public void TC_DES_02_Unit2ToUnit3IdleAndExploringTransition()
    {
        using var db = new TempDbScope();
        var env = new FakeSystemEnvironment();
        var overlay = new FakeOverlayHost();
        var actuator = new ActuatorUiUnit(env, overlay);
        var history = new PolicyHistoryUnit(db.DbPath, () => env.Now);
        var ctrl = new StateControllerUnit(
            actuator, history, clock: () => env.Now);
        var classifier = new FakeSemanticClassifier();
        var analyzer = new ContextAnalyzerUnit(classifier, ctrl);

        analyzer.AnalyzeContext("code.exe", "Main.cs", 0);
        Assert.Equal(FocusState.Exploring, ctrl.CurrentState);

        analyzer.AnalyzeContext("kakaotalk.exe", "ChatRoom", 0);
        Assert.Equal(FocusState.Idle, ctrl.CurrentState);
    }

    [Fact]
    public void TC_DES_03_FullSequenceEnterProposalAccepted()
    {
        using var db = new TempDbScope();
        var env = new FakeSystemEnvironment
        {
            ProcessName = "code.exe",
            Title = "StateControllerUnit.cs"
        };
        var overlay = new FakeOverlayHost();
        var actuator = new ActuatorUiUnit(env, overlay);
        var history = new PolicyHistoryUnit(db.DbPath, () => env.Now);
        UserPolicyConfig policy = history.LoadUserPolicy();
        var ctrl = new StateControllerUnit(
            actuator, history, policy, () => env.Now);
        actuator.AttachStateController(ctrl);
        var classifier = new FakeSemanticClassifier();
        var analyzer = new ContextAnalyzerUnit(
            classifier, ctrl, policy.AppRules);
        using var sensor = new ContextSensorUnit(env, analyzer);

        sensor.PollActiveWindow();
        env.AdvanceSeconds(1.0);
        sensor.PollActiveWindow();
        Assert.Equal(FocusState.Exploring, ctrl.CurrentState);

        env.AdvanceSeconds(120);
        sensor.PollActiveWindow();
        Assert.True(overlay.IsVisible);

        actuator.OnAcceptClick();
        Assert.False(overlay.IsVisible);
        Assert.Equal(FocusState.Active, ctrl.CurrentState);
        Assert.True(env.DndState);

        StatsSummary stats = history.GetFocusStatistics(1);
        Assert.Equal(1, stats.ProposalCount);
        Assert.Equal(1, stats.AcceptCount);
    }

    [Fact]
    public void TC_DES_04_SequenceExpired15SecPreservesDndState()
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
        env.AdvanceSeconds(120);
        ctrl.EvaluateState(true, true, 0);
        Assert.True(overlay.IsVisible);

        actuator.OnCountdownElapsed();
        Assert.False(overlay.IsVisible);
        Assert.False(env.DndState);
        Assert.Equal(FocusState.Exploring, ctrl.CurrentState);
        Assert.Equal(0, ctrl.RejectCount);

        StatsSummary stats = history.GetFocusStatistics(1);
        Assert.Equal(1, stats.ProposalCount);
        Assert.Equal(0, stats.AcceptCount);
    }

    [Fact]
    public void TC_DES_05_AwayRestTransitionAndInputResume()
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
        env.AdvanceSeconds(120);
        ctrl.EvaluateState(true, true, 0);
        actuator.OnAcceptClick();

        env.AdvanceSeconds(300);
        ctrl.EvaluateState(true, true, 0);
        env.AdvanceSeconds(900);
        ctrl.EvaluateState(true, true, 900);

        Assert.Equal(FocusState.Rest, ctrl.CurrentState);
        Assert.False(env.DndState);
        Assert.Null(ctrl.SessionStartTime);
        Assert.Equal(5, history.GetFocusStatistics(1).FocusMinutes);

        env.AdvanceSeconds(30);
        ctrl.EvaluateState(true, true, 0);
        Assert.Equal(FocusState.Exploring, ctrl.CurrentState);
    }

    [Fact]
    public void TC_DES_06_ManualToggleAndPolicyStampSync()
    {
        using var db = new TempDbScope();
        var env = new FakeSystemEnvironment();
        var overlay = new FakeOverlayHost();
        var actuator = new ActuatorUiUnit(env, overlay);
        var history = new PolicyHistoryUnit(db.DbPath, () => env.Now);
        var ctrl = new StateControllerUnit(
            actuator, history, clock: () => env.Now);
        actuator.AttachStateController(ctrl);
        var classifier = new FakeSemanticClassifier();
        var analyzer = new ContextAnalyzerUnit(classifier, ctrl);

        history.OnPolicyUpdated = cfg =>
        {
            analyzer.ReloadRules(cfg.AppRules);
            ctrl.UpdatePolicy(cfg);
        };

        UserPolicyConfig next = history.LoadUserPolicy();
        next.EnterSec = 60;
        next.AppRules["obsidian.exe"] = Category.Work;
        history.SaveUserPolicy(next);

        analyzer.AnalyzeContext("obsidian.exe", "Notes", 0);
        env.AdvanceSeconds(60);
        analyzer.AnalyzeContext("obsidian.exe", "Notes", 0);
        Assert.Equal(ProposalType.Enter, ctrl.PendingProposal);

        actuator.OnRejectClick();
        Assert.Equal(1, ctrl.RejectCount);

        actuator.OnManualToggleClick();
        Assert.Equal(FocusState.Active, ctrl.CurrentState);
        Assert.True(env.DndState);
        Assert.Equal(0, ctrl.RejectCount);
        Assert.Equal(DateTime.MinValue, ctrl.CooldownUntil);

        env.AdvanceSeconds(120);
        actuator.OnManualToggleClick();
        Assert.Equal(FocusState.Idle, ctrl.CurrentState);
        Assert.False(env.DndState);
        Assert.Equal(2, history.GetFocusStatistics(1).FocusMinutes);
    }
}

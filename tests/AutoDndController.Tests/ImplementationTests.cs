using AutoDndController.Models;
using AutoDndController.Units;
using Xunit;

namespace AutoDndController.Tests;

public sealed class ImplementationTests
{
    [Fact]
    public void TC_IMP_01_Unit1PollActiveWindowBranches()
    {
        var env = new FakeSystemEnvironment();
        var analyzer = new RecordingAnalyzer();
        using var sensor = new ContextSensorUnit(env, analyzer);

        env.ThrowOnForeground = true;
        sensor.PollActiveWindow();
        Assert.Null(sensor.CandidateWindow);

        env.ThrowOnForeground = false;
        env.ProcessName = "code.exe";
        env.Title = "   ";
        sensor.PollActiveWindow();
        Assert.Null(sensor.CandidateWindow);

        env.Title = "FileA.cs";
        sensor.PollActiveWindow();
        DateTime firstSeen = sensor.CandidateWindow!.FirstSeenAt;

        env.AdvanceSeconds(0.5);
        env.Title = "FileB.cs";
        sensor.PollActiveWindow();
        Assert.True(sensor.CandidateWindow!.FirstSeenAt > firstSeen);
        Assert.Empty(analyzer.Calls);

        env.AdvanceSeconds(1.0);
        sensor.PollActiveWindow();
        Assert.Single(analyzer.Calls);
    }

    [Fact]
    public void TC_IMP_02_Unit2AnalyzeTimeoutAndExceptionBranches()
    {
        var classifier = new FakeSemanticClassifier();
        classifier.Scores["API Docs"] = 0.70f;
        classifier.Scores["Sports News"] = 0.69f;
        var state = new RecordingStateController();
        var analyzer = new ContextAnalyzerUnit(classifier, state);

        Assert.True(analyzer.AnalyzeContext("devenv.exe", "X", 0).IsWork);
        Assert.False(analyzer.AnalyzeContext("steam.exe", "Y", 0).IsWork);
        Assert.True(analyzer.AnalyzeContext("chrome.exe", "API Docs", 0).IsWork);
        Assert.False(
            analyzer.AnalyzeContext("chrome.exe", "Sports News", 0).IsWork);
        Assert.Equal(4, state.Calls.Count);

        classifier.DelayMs = 80;
        ContextResult slow = analyzer.AnalyzeContext(
            "chrome.exe", "Slow Title", 0);
        Assert.True(slow.IsNeutral);
        Assert.Equal(4, state.Calls.Count);

        classifier.DelayMs = 0;
        classifier.ThrowOnPredict = true;
        ContextResult err = analyzer.AnalyzeContext(
            "chrome.exe", "Crash Title", 0);
        Assert.True(err.IsNeutral);
        Assert.Equal(4, state.Calls.Count);
    }

    [Fact]
    public void TC_IMP_03_Cache500AndWorkingSet5LoopBoundaries()
    {
        var classifier = new FakeSemanticClassifier();
        var state = new RecordingStateController();
        var analyzer = new ContextAnalyzerUnit(classifier, state);

        Assert.Equal(0, analyzer.CacheCount);
        analyzer.AnalyzeContext("chrome.exe", "T0", 0);
        Assert.Equal(1, analyzer.CacheCount);

        for (int i = 1; i < 500; i++)
        {
            analyzer.AnalyzeContext("chrome.exe", $"T{i}", 0);
        }
        Assert.Equal(500, analyzer.CacheCount);

        analyzer.AnalyzeContext("chrome.exe", "T500", 0);
        Assert.Equal(500, analyzer.CacheCount);

        int callsBefore = classifier.CallCount;
        analyzer.AnalyzeContext("chrome.exe", "T0", 0);
        Assert.Equal(callsBefore + 1, classifier.CallCount);

        for (int i = 1; i <= 6; i++)
        {
            Assert.True(analyzer.UpdateWorkingSet($"app{i}.exe", true));
        }
        Assert.Equal(5, analyzer.WorkingSetCount);
        Assert.False(analyzer.UpdateWorkingSet("discord.exe", false));
        Assert.Equal(5, analyzer.WorkingSetCount);
    }

    [Fact]
    public void TC_IMP_04_Unit3MultipleConditionCoverage()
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
        env.AdvanceSeconds(60);
        ctrl.EvaluateState(true, true, 0);
        Assert.Equal(0, overlay.ShowCount); // (F, T, T)

        env.AdvanceSeconds(60);
        ctrl.EvaluateState(true, true, 0);
        Assert.Equal(1, overlay.ShowCount); // (T, T, T)

        ctrl.EvaluateState(true, true, 0);
        Assert.Equal(1, overlay.ShowCount); // (T, T, F): PendingProposal != None

        actuator.OnRejectClick();
        env.AdvanceSeconds(120);
        ctrl.EvaluateState(true, true, 0);
        Assert.Equal(1, overlay.ShowCount); // (T, F, T): Cooldown active
    }

    [Fact]
    public void TC_IMP_05_Unit4OsErrorAndUnit5SessionZeroBoundary()
    {
        using var db = new TempDbScope();
        var env = new FakeSystemEnvironment { ThrowOnDnd = true };
        var overlay = new FakeOverlayHost();
        var actuator = new ActuatorUiUnit(env, overlay);

        bool ok = actuator.SetSystemDndState(true);
        Assert.False(ok);
        Assert.False(actuator.SystemDndEnabled);
        Assert.Contains("OS DND API failed", actuator.LastErrorMessage);

        var t0 = new DateTime(2026, 11, 27, 14, 0, 0);
        var history = new PolicyHistoryUnit(db.DbPath, () => t0.AddMinutes(5));
        history.SaveSessionLog(t0, t0);
        history.SaveSessionLog(t0, t0.AddSeconds(-10));
        Assert.Equal(0, history.GetFocusStatistics(1).FocusMinutes);

        history.SaveSessionLog(t0, t0.AddSeconds(60));
        Assert.Equal(1, history.GetFocusStatistics(1).FocusMinutes);
    }

    [Fact]
    public void TC_IMP_06_Unit5CorruptedDbAutoRecovery()
    {
        using var db = new TempDbScope();
        File.WriteAllBytes(db.DbPath, "CORRUPTED_SQLITE_BYTES"u8.ToArray());

        var history = new PolicyHistoryUnit(db.DbPath);
        UserPolicyConfig cfg = history.LoadUserPolicy();

        Assert.Equal(120, cfg.EnterSec);
        Assert.Equal(600, cfg.ExitSec);
        Assert.Equal(900, cfg.AwaySec);
        Assert.Equal([15, 30, 60], cfg.CooldownMinutes);

        DateTime now = DateTime.Now;
        history.SaveSessionLog(now.AddMinutes(-10), now);
        Assert.Equal(10, history.GetFocusStatistics(1).FocusMinutes);
    }
}

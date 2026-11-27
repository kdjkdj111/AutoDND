using AutoDndController.Interfaces;
using AutoDndController.Models;

namespace AutoDndController.Tests;

internal sealed class FakeSystemEnvironment : ISystemEnvironment
{
    public DateTime Now { get; set; } = new(2026, 11, 27, 10, 0, 0);
    public string ProcessName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public int IdleSec { get; set; }
    public bool FullscreenActive { get; set; }
    public bool ThrowOnForeground { get; set; }
    public bool ThrowOnDnd { get; set; }
    public bool DndState { get; private set; }

    public void AdvanceSeconds(double sec) => Now = Now.AddSeconds(sec);

    public (string ProcessName, string Title) GetForegroundWindowInfo()
    {
        if (ThrowOnForeground)
        {
            throw new UnauthorizedAccessException("Elevated window");
        }
        return (ProcessName, Title);
    }

    public int GetIdleSeconds() => IdleSec;
    public bool IsFullscreenAppActive() => FullscreenActive;

    public bool SetOsDndState(bool enable)
    {
        if (ThrowOnDnd)
        {
            throw new InvalidOperationException("OS DND API failed");
        }
        DndState = enable;
        return true;
    }

    public bool GetOsDndState() => DndState;
}

internal sealed class FakeSemanticClassifier : ILocalSemanticClassifier
{
    public Dictionary<string, float> Scores { get; } = new();
    public int CallCount { get; private set; }
    public int DelayMs { get; set; }
    public bool ThrowOnPredict { get; set; }

    public float PredictWorkScore(string title)
    {
        CallCount++;
        if (DelayMs > 0)
        {
            Thread.Sleep(DelayMs);
        }
        if (ThrowOnPredict)
        {
            throw new InvalidOperationException("ONNX runtime failure");
        }
        return Scores.GetValueOrDefault(title, 0.20f);
    }
}

internal sealed class FakeOverlayHost : IOverlayHost
{
    public bool IsVisible { get; private set; }
    public int ShowCount { get; private set; }
    public int LastExStyle { get; private set; }
    public bool LastTopMost { get; private set; }
    public int LastTimeoutSec { get; private set; }
    public string LastMessage { get; private set; } = string.Empty;

    public void Show(
        string msg,
        int exStyle,
        bool topMost,
        int timeoutSec)
    {
        ShowCount++;
        IsVisible = true;
        LastMessage = msg;
        LastExStyle = exStyle;
        LastTopMost = topMost;
        LastTimeoutSec = timeoutSec;
    }

    public void Close() => IsVisible = false;
}

internal sealed class RecordingAnalyzer : IContextAnalyzer
{
    public List<(string Proc, string Title, int Idle)> Calls { get; } = [];

    public ContextResult AnalyzeContext(
        string proc,
        string title,
        int idleSec)
    {
        Calls.Add((proc, title, idleSec));
        return new ContextResult(true, true, 1.0f);
    }

    public void ReloadRules(IDictionary<string, Category> rules) { }
}

internal sealed class RecordingStateController : IStateController
{
    public List<(bool IsWork, bool IsWs, int Idle)> Calls { get; } = [];

    public void EvaluateState(bool isWork, bool isWorkingSet, int idleSec)
        => Calls.Add((isWork, isWorkingSet, idleSec));

    public void OnProposalAccepted() { }
    public void OnProposalRejected() { }
    public void OnProposalExpired() { }
    public void RequestManualToggle() { }
    public void UpdatePolicy(UserPolicyConfig policy) { }
}

internal sealed class TempDbScope : IDisposable
{
    public string DbPath { get; }

    public TempDbScope()
    {
        DbPath = Path.Combine(
            Path.GetTempPath(),
            $"autodnd_test_{Guid.NewGuid():N}.db");
    }

    public void Dispose()
    {
        if (File.Exists(DbPath))
        {
            File.Delete(DbPath);
        }
    }
}

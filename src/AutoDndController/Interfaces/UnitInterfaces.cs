using AutoDndController.Models;

namespace AutoDndController.Interfaces;

public interface IContextAnalyzer
{
    ContextResult AnalyzeContext(
        string proc,
        string title,
        int idleSec);

    void ReloadRules(IDictionary<string, Category> rules);
}

public interface IStateController
{
    void EvaluateState(
        bool isWork,
        bool isWorkingSet,
        int idleSec);

    void OnProposalAccepted();
    void OnProposalRejected();
    void OnProposalExpired();
    void RequestManualToggle();
    void UpdatePolicy(UserPolicyConfig policy);
}

public interface IActuatorUi
{
    void ShowProposal(string message);
    bool SetSystemDndState(bool enable);
    bool GetSystemDndState();
    void OnManualToggleClick();
}

public interface IPolicyHistory
{
    UserPolicyConfig LoadUserPolicy();
    void SaveUserPolicy(UserPolicyConfig config);
    void SaveSessionLog(DateTime startTime, DateTime endTime);
    void SaveProposalResult(ProposalType type, ProposalResult result);
    StatsSummary GetFocusStatistics(int days);
}

public interface ISystemEnvironment
{
    DateTime Now { get; }
    (string ProcessName, string Title) GetForegroundWindowInfo();
    int GetIdleSeconds();
    bool IsFullscreenAppActive();
    bool SetOsDndState(bool enable);
    bool GetOsDndState();
}

public interface ILocalSemanticClassifier
{
    float PredictWorkScore(string title);
}

public interface IOverlayHost
{
    bool IsVisible { get; }

    void Show(
        string msg,
        int exStyle,
        bool topMost,
        int timeoutSec);

    void Close();
}

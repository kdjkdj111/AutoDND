/*
 * 최초 작성자 : 김동준 (22212048)
 * 최초 작성일 : 2026.11.27.
 * 최초 변경일 : 2026.11.27.
 * 목적 : 4단계 집중 상태 전이 및 제안 쿨다운 제어 Unit 3 구현
 * 개정 이력 : 김동준, 2026.11.27.(ver. 01) 신규 작성
 */

using AutoDndController.Interfaces;
using AutoDndController.Models;

namespace AutoDndController.Units;

public sealed class StateControllerUnit : IStateController
{
    private readonly IActuatorUi _actuator;
    private readonly IPolicyHistory _history;
    private readonly Func<DateTime> _clock;
    private UserPolicyConfig _policy;
    private DateTime? _lastEvalTime;

    public FocusState CurrentState { get; private set; }
    public double WorkStaySeconds { get; private set; }
    public double NonWorkStaySeconds { get; private set; }
    public ProposalType PendingProposal { get; private set; }
    public DateTime CooldownUntil { get; private set; }
    public int RejectCount { get; private set; }
    public DateTime? SessionStartTime { get; private set; }

    public StateControllerUnit(
        IActuatorUi actuator,
        IPolicyHistory history,
        UserPolicyConfig? policy = null,
        Func<DateTime>? clock = null)
    {
        _actuator = actuator;
        _history = history;
        _policy = policy ?? UserPolicyConfig.CreateDefault();
        _clock = clock ?? (() => DateTime.Now);
        CurrentState = FocusState.Idle;
        CooldownUntil = DateTime.MinValue;
    }

    public void EvaluateState(bool isWork, bool isWorkingSet, int idleSec)
    {
        DateTime now = _clock();
        double delta = _lastEvalTime.HasValue
            ? Math.Max(0, (now - _lastEvalTime.Value).TotalSeconds)
            : 0;
        bool working = isWork || isWorkingSet;

        switch (CurrentState)
        {
            case FocusState.Idle when working:
                TransitionTo(FocusState.Exploring);
                break;
            case FocusState.Exploring:
                HandleExploring(working, delta, now);
                break;
            case FocusState.Active:
                HandleActive(working, idleSec, delta, now);
                break;
            case FocusState.Rest when idleSec < _policy.AwaySec:
                TransitionTo(working ? FocusState.Exploring : FocusState.Idle);
                break;
        }
        _lastEvalTime = now;
    }

    public void OnProposalAccepted()
    {
        DateTime now = _clock();
        ProposalType type = PendingProposal;
        RejectCount = 0;
        CooldownUntil = DateTime.MinValue;
        ClearProposalAndTimers(ProposalResult.Accepted, type);

        if (type == ProposalType.Enter)
        {
            SessionStartTime = now;
            _actuator.SetSystemDndState(true);
            TransitionTo(FocusState.Active);
        }
        else if (type == ProposalType.Exit)
        {
            CloseActiveSession(now);
            TransitionTo(FocusState.Idle);
        }
        _lastEvalTime = now;
    }

    public void OnProposalRejected()
    {
        RejectCount++;
        ApplyCooldown(RejectCount);
        ClearProposalAndTimers(ProposalResult.Rejected, PendingProposal);
    }

    public void OnProposalExpired()
    {
        // 무응답 만료는 거절 횟수와 쿨다운에 합산하지 않는다.
        ClearProposalAndTimers(ProposalResult.Expired, PendingProposal);
    }

    public void RequestManualToggle()
    {
        DateTime now = _clock();
        PendingProposal = ProposalType.None;
        RejectCount = 0;
        CooldownUntil = DateTime.MinValue;
        _lastEvalTime = now;

        if (CurrentState == FocusState.Active)
        {
            CloseActiveSession(now);
            TransitionTo(FocusState.Idle);
            return;
        }
        SessionStartTime = now;
        _actuator.SetSystemDndState(true);
        TransitionTo(FocusState.Active);
    }

    public void UpdatePolicy(UserPolicyConfig policy) => _policy = policy;

    internal void TransitionTo(FocusState nextState)
    {
        CurrentState = nextState;
        WorkStaySeconds = 0;
        NonWorkStaySeconds = 0;
    }

    internal void ApplyCooldown(int rejectCount)
    {
        int[] steps = _policy.CooldownMinutes;
        int idx = Math.Clamp(rejectCount - 1, 0, steps.Length - 1);
        CooldownUntil = _clock().AddMinutes(steps[idx]);
    }

    private void ClearProposalAndTimers(ProposalResult res, ProposalType type)
    {
        PendingProposal = ProposalType.None;
        WorkStaySeconds = 0;
        NonWorkStaySeconds = 0;
        if (type != ProposalType.None)
            _history.SaveProposalResult(type, res);
    }

    private void HandleExploring(bool working, double delta, DateTime now)
    {
        if (!working)
        {
            PendingProposal = ProposalType.None;
            TransitionTo(FocusState.Idle);
            return;
        }
        WorkStaySeconds += delta;
        if (WorkStaySeconds >= _policy.EnterSec &&
            now >= CooldownUntil && PendingProposal == ProposalType.None)
        {
            PendingProposal = ProposalType.Enter;
            _actuator.ShowProposal("집중 작업 감지: 방해금지 켜기");
        }
    }

    private void HandleActive(
        bool working, int idleSec, double delta, DateTime now)
    {
        if (idleSec >= _policy.AwaySec)
        {
            PendingProposal = ProposalType.None;
            CloseActiveSession(now.AddSeconds(-idleSec));
            TransitionTo(FocusState.Rest);
            return;
        }
        if (working)
        {
            NonWorkStaySeconds = 0;
            return;
        }
        NonWorkStaySeconds += delta;
        if (NonWorkStaySeconds >= _policy.ExitSec &&
            now >= CooldownUntil && PendingProposal == ProposalType.None)
        {
            PendingProposal = ProposalType.Exit;
            _actuator.ShowProposal("비업무 전환 감지: 방해금지 끄기");
        }
    }

    private void CloseActiveSession(DateTime endTime)
    {
        _actuator.SetSystemDndState(false);
        if (SessionStartTime is DateTime start)
        {
            _history.SaveSessionLog(start, endTime);
            SessionStartTime = null;
        }
    }
}

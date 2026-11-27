/*
 * 최초 작성자 : 김동준 (22212048)
 * 최초 작성일 : 2026.11.27.
 * 최초 변경일 : 2026.11.27.
 * 목적 : 비간섭 오버레이 UI 표출 및 OS DND 제어 Unit 4 구현
 * 개정 이력 : 김동준, 2026.11.27.(ver. 01) 신규 작성
 */

using AutoDndController.Interfaces;

namespace AutoDndController.Units;

public sealed class ActuatorUiUnit : IActuatorUi
{
    public const int DefaultCountdownSec = 15;
    public const int WsExNoActivate = 0x08000000;

    private readonly ISystemEnvironment _env;
    private readonly IOverlayHost _overlay;
    private IStateController? _stateController;

    public int CountdownSeconds { get; private set; }
    public bool SystemDndEnabled { get; private set; }
    public string? LastErrorMessage { get; private set; }

    public ActuatorUiUnit(
        ISystemEnvironment env,
        IOverlayHost overlay)
    {
        _env = env;
        _overlay = overlay;
        CountdownSeconds = DefaultCountdownSec;
    }

    public void AttachStateController(IStateController controller)
    {
        _stateController = controller;
    }

    public void ShowProposal(string message)
    {
        // 전체화면 게임·영상 실행 중에는 오버레이 표출을 보류한다.
        if (_env.IsFullscreenAppActive())
        {
            return;
        }

        CountdownSeconds = DefaultCountdownSec;
        _overlay.Show(
            message,
            WsExNoActivate,
            true,
            CountdownSeconds);
    }

    public bool SetSystemDndState(bool enable)
    {
        try
        {
            bool ok = _env.SetOsDndState(enable);
            if (ok)
            {
                SystemDndEnabled = enable;
            }
            return ok;
        }
        catch (Exception ex)
        {
            // API 호출 실패 시 예외를 기록하고 작업 창에 간섭하지 않는다.
            LastErrorMessage = ex.Message;
            return false;
        }
    }

    public bool GetSystemDndState()
    {
        try
        {
            SystemDndEnabled = _env.GetOsDndState();
            return SystemDndEnabled;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            return SystemDndEnabled;
        }
    }

    public void OnManualToggleClick()
    {
        _stateController?.RequestManualToggle();
    }

    internal void OnAcceptClick()
    {
        _overlay.Close();
        _stateController?.OnProposalAccepted();
    }

    internal void OnRejectClick()
    {
        _overlay.Close();
        _stateController?.OnProposalRejected();
    }

    internal void OnCountdownElapsed()
    {
        CountdownSeconds = 0;
        _overlay.Close();
        _stateController?.OnProposalExpired();
    }
}

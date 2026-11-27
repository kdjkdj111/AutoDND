/*
 * 최초 작성자 : 김동준 (22212048)
 * 최초 작성일 : 2026.11.27.
 * 최초 변경일 : 2026.11.27.
 * 목적 : 활성 창 정보와 유휴 시간을 주기 감지하는 Unit 1 구현
 * 개정 이력 : 김동준, 2026.11.27.(ver. 01) 신규 작성
 */

using AutoDndController.Interfaces;
using AutoDndController.Models;
using Timer = System.Timers.Timer;

namespace AutoDndController.Units;

public sealed class ContextSensorUnit : IDisposable
{
    public const int PollingIntervalMs = 500;
    public const double StabilizeThresholdSec = 1.0;

    private readonly ISystemEnvironment _env;
    private readonly IContextAnalyzer _analyzer;
    private Timer? _pollingTimer;

    public WindowInfo? CandidateWindow { get; private set; }
    public WindowInfo? LastConfirmedWindow { get; private set; }

    public ContextSensorUnit(
        ISystemEnvironment env,
        IContextAnalyzer analyzer)
    {
        _env = env;
        _analyzer = analyzer;
    }

    public void Start()
    {
        if (_pollingTimer is not null)
        {
            return;
        }

        _pollingTimer = new Timer(PollingIntervalMs);
        _pollingTimer.Elapsed += (_, _) => PollActiveWindow();
        _pollingTimer.AutoReset = true;
        _pollingTimer.Start();
    }

    public void Stop()
    {
        _pollingTimer?.Stop();
        _pollingTimer?.Dispose();
        _pollingTimer = null;
    }

    public int GetIdleSeconds()
    {
        try
        {
            int idle = _env.GetIdleSeconds();
            return idle < 0 ? 0 : idle;
        }
        catch
        {
            return 0;
        }
    }

    internal void PollActiveWindow()
    {
        (string proc, string title) info;
        try
        {
            info = _env.GetForegroundWindowInfo();
        }
        catch
        {
            // 권한 보호 창 조회 실패 시 직전 상태를 유지한다.
            return;
        }

        if (string.IsNullOrWhiteSpace(info.proc) ||
            string.IsNullOrWhiteSpace(info.title))
        {
            // 잠금 화면 등 빈 창 제목은 분석 없이 건너뛴다.
            return;
        }

        int idleSec = GetIdleSeconds();
        if (!IsSameCandidate(info.proc, info.title))
        {
            CandidateWindow = new WindowInfo(
                info.proc,
                info.title,
                _env.Now);
            return;
        }

        if (!IsWindowStabilized(info.proc, info.title))
        {
            return;
        }

        LastConfirmedWindow = CandidateWindow;
        _analyzer.AnalyzeContext(info.proc, info.title, idleSec);
    }

    internal bool IsWindowStabilized(string proc, string title)
    {
        if (!IsSameCandidate(proc, title) ||
            CandidateWindow is null)
        {
            return false;
        }

        TimeSpan stayed = _env.Now - CandidateWindow.FirstSeenAt;
        return stayed.TotalSeconds >= StabilizeThresholdSec;
    }

    private bool IsSameCandidate(string proc, string title)
    {
        if (CandidateWindow is null)
        {
            return false;
        }

        bool sameProc = string.Equals(
            CandidateWindow.ProcessName,
            proc,
            StringComparison.OrdinalIgnoreCase);
        bool sameTitle = string.Equals(
            CandidateWindow.Title,
            title,
            StringComparison.Ordinal);

        return sameProc && sameTitle;
    }

    public void Dispose() => Stop();
}

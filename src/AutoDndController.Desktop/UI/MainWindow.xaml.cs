using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using AutoDndController.Desktop.Ai;
using AutoDndController.Interfaces;
using AutoDndController.Models;
using AutoDndController.Units;
using WpfControls = System.Windows.Controls;
using WpfMedia = System.Windows.Media;

namespace AutoDndController.Desktop.UI;

public partial class MainWindow : Window
{
    private const int MinTransitionSec = 30;
    private const int MaxTransitionSec = 3600;
    private const int MinAwaySec = 60;
    private const int MaxAwaySec = 7200;

    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmSystemBackdropType = 38;
    private const int DwmCornerRound = 2;
    private const int DwmBackdropAcrylic = 3;

    private static readonly WpfMedia.SolidColorBrush SlateBgBrush = FreezeBrush(228, 241, 245, 249);
    private static readonly WpfMedia.SolidColorBrush SlateBorderBrush = FreezeBrush(210, 203, 213, 225);
    private static readonly WpfMedia.SolidColorBrush SlateTextBrush = FreezeBrush(255, 71, 85, 105);
    private static readonly WpfMedia.SolidColorBrush SlateDotBrush = FreezeBrush(255, 100, 116, 139);
    private static readonly WpfMedia.SolidColorBrush DarkSlateTextBrush = FreezeBrush(255, 15, 23, 42);

    private static readonly WpfMedia.SolidColorBrush BlueBgBrush = FreezeBrush(230, 239, 246, 255);
    private static readonly WpfMedia.SolidColorBrush BlueBorderBrush = FreezeBrush(220, 191, 219, 254);
    private static readonly WpfMedia.SolidColorBrush BlueTextBrush = FreezeBrush(255, 29, 78, 216);
    private static readonly WpfMedia.SolidColorBrush BlueDotBrush = FreezeBrush(255, 37, 99, 235);

    private static readonly WpfMedia.SolidColorBrush TealBgBrush = FreezeBrush(230, 236, 253, 245);
    private static readonly WpfMedia.SolidColorBrush TealBorderBrush = FreezeBrush(220, 167, 243, 208);
    private static readonly WpfMedia.SolidColorBrush TealTextBrush = FreezeBrush(255, 15, 118, 110);
    private static readonly WpfMedia.SolidColorBrush TealDotBrush = FreezeBrush(255, 16, 185, 129);

    private static readonly WpfMedia.SolidColorBrush AmberBgBrush = FreezeBrush(235, 255, 251, 235);
    private static readonly WpfMedia.SolidColorBrush AmberBorderBrush = FreezeBrush(220, 253, 230, 138);
    private static readonly WpfMedia.SolidColorBrush AmberTextBrush = FreezeBrush(255, 180, 83, 9);
    private static readonly WpfMedia.SolidColorBrush AmberDotBrush = FreezeBrush(255, 245, 158, 11);

    private static readonly WpfMedia.SolidColorBrush ErrorTextBrush = FreezeBrush(255, 220, 38, 38);

    private readonly ContextSensorUnit _sensor;
    private readonly ContextAnalyzerUnit _analyzer;
    private readonly StateControllerUnit _controller;
    private readonly ActuatorUiUnit _actuator;
    private readonly PolicyHistoryUnit _history;
    private readonly OnnxSemanticClassifier _classifier;
    private readonly ISystemEnvironment _env;
    private readonly ObservedContextAnalyzer? _observed;
    private readonly DispatcherTimer _refreshTimer;
    private readonly ObservableCollection<AppRuleRow> _ruleRows = new();

    private bool _allowClose;
    private int _activeTabIndex;

    public MainWindow(
        ContextSensorUnit sensor,
        ContextAnalyzerUnit analyzer,
        StateControllerUnit controller,
        ActuatorUiUnit actuator,
        PolicyHistoryUnit history,
        OnnxSemanticClassifier classifier,
        ISystemEnvironment env,
        ObservedContextAnalyzer? observed = null)
    {
        _sensor = sensor;
        _analyzer = analyzer;
        _controller = controller;
        _actuator = actuator;
        _history = history;
        _classifier = classifier;
        _env = env;
        _observed = observed;

        InitializeComponent();

        RulesGrid.ItemsSource = _ruleRows;
        WireEvents();

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        _refreshTimer.Start();

        LoadPolicyToControls();
        RefreshStats();
        RefreshMonitor();
        SelectTab(0);
    }

    public void AllowClose() => _allowClose = true;

    public void SelectTab(int index)
    {
        int clamped = Math.Clamp(index, 0, 2);
        _activeTabIndex = clamped;

        NavMonitorRadio.IsChecked = clamped == 0;
        NavPolicyRadio.IsChecked = clamped == 1;
        NavStatsRadio.IsChecked = clamped == 2;

        MonitorPanel.Visibility = clamped == 0 ? Visibility.Visible : Visibility.Collapsed;
        PolicyPanel.Visibility = clamped == 1 ? Visibility.Visible : Visibility.Collapsed;
        StatsPanel.Visibility = clamped == 2 ? Visibility.Visible : Visibility.Collapsed;

        TxtPageTitle.Text = clamped switch
        {
            1 => "규칙 및 임계치 설정",
            2 => "집중 통계",
            _ => "실시간 모니터"
        };

        if (clamped == 0)
        {
            RefreshMonitor();
        }
        else if (clamped == 2)
        {
            RefreshStats();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyLiquidGlassBackdrop();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        RootFrameBorder.Margin = WindowState == WindowState.Maximized
            ? new Thickness(7)
            : new Thickness(0);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        StopAndDetachTimer();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        StopAndDetachTimer();
        base.OnClosed(e);
    }

    private void ApplyLiquidGlassBackdrop()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            {
                target.BackgroundColor = WpfMedia.Colors.Transparent;
            }

            var margins = new DwmMargins
            {
                Left = -1,
                Right = -1,
                Top = -1,
                Bottom = -1
            };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

            int lightMode = 0;
            int corner = DwmCornerRound;
            int acrylic = DwmBackdropAcrylic;
            _ = DwmSetWindowAttribute(
                hwnd, DwmUseImmersiveDarkMode, ref lightMode, sizeof(int));
            _ = DwmSetWindowAttribute(
                hwnd, DwmWindowCornerPreference, ref corner, sizeof(int));
            _ = DwmSetWindowAttribute(
                hwnd, DwmSystemBackdropType, ref acrylic, sizeof(int));
        }
        catch
        {
            // Fallback cleanly on older builds where DWM backdrop is unsupported.
        }
    }

    private void WireEvents()
    {
        NavMonitorRadio.Click += (_, _) => SelectTab(0);
        NavPolicyRadio.Click += (_, _) => SelectTab(1);
        NavStatsRadio.Click += (_, _) => SelectTab(2);

        BtnMinWindow.Click += (_, _) => WindowState = WindowState.Minimized;
        BtnMaxWindow.Click += (_, _) =>
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        };
        BtnCloseWindow.Click += (_, _) => Hide();

        BtnManualToggle.Click += (_, _) =>
        {
            _actuator.OnManualToggleClick();
            RefreshMonitor();
        };
        BtnPreviewOverlay.Click += (_, _) =>
            _actuator.ShowProposal("집중 작업 감지: 방해금지 켜기");

        TxtRuleProcessName.TextChanged += (_, _) =>
        {
            TxtProcPlaceholder.Visibility = string.IsNullOrEmpty(TxtRuleProcessName.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        };
        TxtRuleProcessName.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                AddOrUpdateRule();
                e.Handled = true;
            }
        };

        RulesGrid.SelectionChanged += OnRulesGridSelectionChanged;
        BtnAddRule.Click += (_, _) => AddOrUpdateRule();
        BtnDeleteRule.Click += (_, _) => DeleteSelectedRules();
        BtnSavePolicy.Click += (_, _) => SavePolicyFromControls();

        CmbStatsDays.SelectionChanged += OnStatsDaysChanged;
        BtnRefreshStats.Click += (_, _) => RefreshStats();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _activeTabIndex == 0)
            {
                RefreshMonitor();
            }
        };
    }

    private void StopAndDetachTimer()
    {
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            return;
        }

        RefreshMonitor();
    }

    private void RefreshMonitor()
    {
        UserPolicyConfig pol = _history.LoadUserPolicy();
        FocusState state = _controller.CurrentState;
        bool dndOn = _env.GetOsDndState();

        UpdateHeaderAndStateCards(state, dndOn);
        UpdateWindowCard();
        UpdateOnnxCard();
        UpdateStayAndCooldownCards(pol);
    }

    private void UpdateHeaderAndStateCards(FocusState state, bool dndOn)
    {
        string dndShort = dndOn ? "방해금지 ON" : "방해금지 OFF";
        TxtHeaderStatus.Text = $"{state} · {dndShort}";
        BtnManualToggle.IsChecked = dndOn;

        (WpfMedia.Brush bg, WpfMedia.Brush border, WpfMedia.Brush fg, WpfMedia.Brush dot, string label) =
            state switch
            {
                FocusState.Active => (TealBgBrush, TealBorderBrush, TealTextBrush, TealDotBrush, "Active (집중 모드)"),
                FocusState.Exploring => (BlueBgBrush, BlueBorderBrush, BlueTextBrush, BlueDotBrush, "Exploring (탐색 중)"),
                FocusState.Rest => (AmberBgBrush, AmberBorderBrush, AmberTextBrush, AmberDotBrush, "Rest (휴식 중)"),
                _ => (SlateBgBrush, SlateBorderBrush, SlateTextBrush, SlateDotBrush, "Idle (대기)")
            };

        HeaderStatusPill.Background = bg;
        HeaderStatusPill.BorderBrush = border;
        TxtHeaderStatus.Foreground = fg;
        HeaderStatusDot.Fill = dot;

        TxtFocusState.Text = label;
        TxtFocusState.Foreground = state == FocusState.Idle ? DarkSlateTextBrush : fg;

        ProposalType pending = _controller.PendingProposal;
        if (pending == ProposalType.None)
        {
            PendingProposalBadge.Background = SlateBgBrush;
            TxtPendingProposal.Foreground = SlateTextBrush;
            TxtPendingProposal.Text = "제안 대기 없음";
        }
        else
        {
            PendingProposalBadge.Background = BlueBgBrush;
            TxtPendingProposal.Foreground = BlueTextBrush;
            TxtPendingProposal.Text = pending == ProposalType.Enter
                ? "진입 제안 대기 중"
                : "해제 제안 대기 중";
        }

        TxtSessionSub.Text = _controller.SessionStartTime is DateTime started
            ? $"현재 집중 세션 시작: {started:HH:mm:ss}"
            : "업무 창을 감지하면 집중 탐색 상태로 전이됩니다.";

        TxtOsDndState.Text = dndOn ? "ON (활성)" : "OFF (해제)";
        TxtOsDndState.Foreground = dndOn ? TealTextBrush : DarkSlateTextBrush;
        DndStatusBadge.Background = dndOn ? TealBgBrush : SlateBgBrush;
        TxtDndBadge.Foreground = dndOn ? TealTextBrush : SlateDotBrush;
        TxtDndBadge.Text = dndOn ? "ACTIVE" : "INACTIVE";

        TxtDndSub.Text = string.IsNullOrWhiteSpace(_actuator.LastErrorMessage)
            ? "Windows 11 QuietHours COM 실시간 동기화"
            : $"최근 제어 오류: {_actuator.LastErrorMessage}";
        TxtDndSub.Foreground = string.IsNullOrWhiteSpace(_actuator.LastErrorMessage)
            ? SlateDotBrush
            : ErrorTextBrush;
    }

    private void UpdateWindowCard()
    {
        WindowInfo? candidate = _sensor.CandidateWindow;
        WindowInfo? confirmed = _sensor.LastConfirmedWindow;
        WindowInfo? win = candidate ?? confirmed;

        if (win is null)
        {
            TxtProcessName.Text = "(대기 중)";
            TxtWindowTitle.Text = "활성 창 정보를 기다리는 중입니다.";
            TxtWindowTitle.ToolTip = null;
            TxtWindowFirstSeen.Text = string.Empty;
            WindowStageBadge.Background = SlateBgBrush;
            TxtWindowStage.Foreground = SlateTextBrush;
            TxtWindowStage.Text = "감지 대기";
            return;
        }

        TxtProcessName.Text = win.ProcessName;
        TxtWindowTitle.Text = win.Title;
        TxtWindowTitle.ToolTip = win.Title;
        TxtWindowFirstSeen.Text = $"최초 감지 {win.FirstSeenAt:HH:mm:ss}";

        bool stabilized = confirmed is not null &&
                          string.Equals(confirmed.ProcessName, win.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                          string.Equals(confirmed.Title, win.Title, StringComparison.Ordinal);

        WindowStageBadge.Background = stabilized ? TealBgBrush : BlueBgBrush;
        TxtWindowStage.Foreground = stabilized ? TealTextBrush : BlueTextBrush;
        TxtWindowStage.Text = stabilized ? "안정화 완료" : "전환 감지 중";
    }

    private void UpdateOnnxCard()
    {
        if (_observed?.LastSnapshot is ClassificationSnapshot snap)
        {
            float s = Math.Clamp(snap.Score, 0f, 1f);
            TxtOnnxScore.Text = $"{s:F3}";
            TxtOnnxLatency.Text = snap.LatencyLabel;
            TxtOnnxTitle.Text = $"{snap.Title} ({snap.ProcessName})";
            TxtOnnxTitle.ToolTip = $"{snap.Title} ({snap.ProcessName})";
            OnnxScoreBar.Value = s;

            if (snap.IsNeutral)
            {
                OnnxScoreBar.Foreground = SlateDotBrush;
                OnnxVerdictBadge.Background = SlateBgBrush;
                TxtOnnxVerdict.Foreground = SlateTextBrush;
            }
            else
            {
                OnnxScoreBar.Foreground = snap.IsWork ? TealDotBrush : AmberDotBrush;
                OnnxVerdictBadge.Background = snap.IsWork ? TealBgBrush : AmberBgBrush;
                TxtOnnxVerdict.Foreground = snap.IsWork ? TealTextBrush : AmberTextBrush;
            }
            TxtOnnxVerdict.Text = snap.SourceLabel;
            return;
        }

        if (string.IsNullOrEmpty(_classifier.LastTitle))
        {
            TxtOnnxScore.Text = "0.000";
            TxtOnnxLatency.Text = "대기 중";
            TxtOnnxTitle.Text = "대기 중 (브라우저·미등록 창 감지 시 추론 실행)";
            TxtOnnxTitle.ToolTip = null;
            OnnxScoreBar.Value = 0;
            OnnxScoreBar.Foreground = BlueDotBrush;
            OnnxVerdictBadge.Background = SlateBgBrush;
            TxtOnnxVerdict.Foreground = SlateTextBrush;
            TxtOnnxVerdict.Text = "추론 대기";
            return;
        }

        float score = Math.Clamp(_classifier.LastScore, 0f, 1f);
        bool isWork = score >= ContextAnalyzerUnit.WorkScoreThreshold;

        TxtOnnxScore.Text = $"{score:F3}";
        TxtOnnxLatency.Text = $"{_classifier.LastInferenceMs} ms";
        TxtOnnxTitle.Text = _classifier.LastTitle;
        TxtOnnxTitle.ToolTip = _classifier.LastTitle;
        OnnxScoreBar.Value = score;
        OnnxScoreBar.Foreground = isWork ? TealDotBrush : AmberDotBrush;

        OnnxVerdictBadge.Background = isWork ? TealBgBrush : AmberBgBrush;
        TxtOnnxVerdict.Foreground = isWork ? TealTextBrush : AmberTextBrush;
        TxtOnnxVerdict.Text = isWork ? "업무 판별 (≥ 0.70)" : "비업무 판별 (< 0.70)";
    }

    private void UpdateStayAndCooldownCards(UserPolicyConfig pol)
    {
        int enterSec = Math.Max(1, pol.EnterSec);
        int exitSec = Math.Max(1, pol.ExitSec);
        int awaySec = Math.Max(1, pol.AwaySec);
        int idle = _sensor.GetIdleSeconds();

        TxtWorkStay.Text = $"{_controller.WorkStaySeconds:F0}초 / {enterSec}초";
        WorkStayBar.Maximum = enterSec;
        WorkStayBar.Value = Math.Clamp(_controller.WorkStaySeconds, 0, enterSec);

        TxtNonWorkStay.Text = $"{_controller.NonWorkStaySeconds:F0}초 / {exitSec}초";
        NonWorkStayBar.Maximum = exitSec;
        NonWorkStayBar.Value = Math.Clamp(_controller.NonWorkStaySeconds, 0, exitSec);

        TxtIdleStay.Text = $"{idle}초 / {awaySec}초";
        IdleStayBar.Maximum = awaySec;
        IdleStayBar.Value = Math.Clamp(idle, 0, awaySec);

        bool inCooldown = _controller.CooldownUntil > _env.Now;
        TxtCooldown.Text = inCooldown
            ? $"억제 중 (~{_controller.CooldownUntil:HH:mm:ss})"
            : "대기 가능";
        TxtCooldown.Foreground = inCooldown ? AmberTextBrush : DarkSlateTextBrush;
        TxtRejectCount.Text = $"거절 {_controller.RejectCount}회";

        TxtWorkingSet.Text = $"{_analyzer.WorkingSetCount} / {ContextAnalyzerUnit.MaxWorkingSetSize} 개";
        TxtCacheCount.Text = $"{_analyzer.CacheCount} / {ContextAnalyzerUnit.MaxCacheSize} 건";
    }

    private void LoadPolicyToControls()
    {
        UserPolicyConfig cfg = _history.LoadUserPolicy();
        TxtEnterSec.Text = Math.Clamp(cfg.EnterSec, MinTransitionSec, MaxTransitionSec).ToString();
        TxtExitSec.Text = Math.Clamp(cfg.ExitSec, MinTransitionSec, MaxTransitionSec).ToString();
        TxtAwaySec.Text = Math.Clamp(cfg.AwaySec, MinAwaySec, MaxAwaySec).ToString();

        _ruleRows.Clear();
        foreach (KeyValuePair<string, Category> kv in cfg.AppRules.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            _ruleRows.Add(new AppRuleRow(kv.Key, kv.Value.ToString()));
        }
    }

    private void OnRulesGridSelectionChanged(object sender, WpfControls.SelectionChangedEventArgs e)
    {
        if (RulesGrid.SelectedItem is not AppRuleRow selected)
        {
            return;
        }

        TxtRuleProcessName.Text = selected.ProcessName;
        CmbRuleCategory.SelectedIndex = string.Equals(
            selected.Category,
            nameof(Category.NonWork),
            StringComparison.OrdinalIgnoreCase)
            ? 1
            : 0;
    }

    private void AddOrUpdateRule()
    {
        string proc = TxtRuleProcessName.Text.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(proc))
        {
            SetSaveStatus("프로세스명(.exe)을 입력하세요.", isError: true);
            TxtRuleProcessName.Focus();
            return;
        }

        string category = CmbRuleCategory.SelectedIndex == 1
            ? nameof(Category.NonWork)
            : nameof(Category.Work);

        for (int i = 0; i < _ruleRows.Count; i++)
        {
            if (string.Equals(_ruleRows[i].ProcessName, proc, StringComparison.OrdinalIgnoreCase))
            {
                _ruleRows[i] = new AppRuleRow(proc, category);
                TxtRuleProcessName.Clear();
                SetSaveStatus($"'{proc}' 규칙을 {category}로 수정했습니다. 저장 버튼을 눌러 적용하세요.", isError: false);
                return;
            }
        }

        _ruleRows.Add(new AppRuleRow(proc, category));
        TxtRuleProcessName.Clear();
        SetSaveStatus($"'{proc}' 규칙({category})을 추가했습니다. 저장 버튼을 눌러 적용하세요.", isError: false);
    }

    private void DeleteSelectedRules()
    {
        List<AppRuleRow> selected = RulesGrid.SelectedItems
            .OfType<AppRuleRow>()
            .ToList();
        if (selected.Count == 0)
        {
            return;
        }

        foreach (AppRuleRow row in selected)
        {
            _ruleRows.Remove(row);
        }

        SetSaveStatus($"{selected.Count}개 규칙을 목록에서 제거했습니다. 저장 버튼을 눌러 적용하세요.", isError: false);
    }

    private void SavePolicyFromControls()
    {
        if (!TryParseThreshold(TxtEnterSec.Text, MinTransitionSec, MaxTransitionSec, out int enterSec))
        {
            SetSaveStatus($"진입 임계치는 {MinTransitionSec}~{MaxTransitionSec} 사이의 정수여야 합니다.", isError: true);
            TxtEnterSec.Focus();
            return;
        }

        if (!TryParseThreshold(TxtExitSec.Text, MinTransitionSec, MaxTransitionSec, out int exitSec))
        {
            SetSaveStatus($"이탈 임계치는 {MinTransitionSec}~{MaxTransitionSec} 사이의 정수여야 합니다.", isError: true);
            TxtExitSec.Focus();
            return;
        }

        if (!TryParseThreshold(TxtAwaySec.Text, MinAwaySec, MaxAwaySec, out int awaySec))
        {
            SetSaveStatus($"자리비움 임계치는 {MinAwaySec}~{MaxAwaySec} 사이의 정수여야 합니다.", isError: true);
            TxtAwaySec.Focus();
            return;
        }

        UserPolicyConfig current = _history.LoadUserPolicy();
        var cfg = new UserPolicyConfig
        {
            EnterSec = enterSec,
            ExitSec = exitSec,
            AwaySec = awaySec,
            CooldownMinutes = current.CooldownMinutes
        };

        foreach (AppRuleRow row in _ruleRows)
        {
            if (!string.IsNullOrWhiteSpace(row.ProcessName) &&
                Enum.TryParse(row.Category, out Category cat))
            {
                cfg.AppRules[row.ProcessName] = cat;
            }
        }

        _history.SaveUserPolicy(cfg);
        RefreshMonitor();
        SetSaveStatus($"저장 완료 ({DateTime.Now:HH:mm:ss}) · 설정이 즉시 적용되었습니다.", isError: false);
    }

    private void OnStatsDaysChanged(object sender, WpfControls.SelectionChangedEventArgs e)
    {
        RefreshStats();
    }

    private void RefreshStats()
    {
        int days = CmbStatsDays.SelectedIndex switch
        {
            0 => 1,
            2 => 30,
            _ => 7
        };

        StatsSummary s = _history.GetFocusStatistics(days);
        TxtStatFocusMin.Text = $"{s.FocusMinutes} 분";
        TxtStatFocusSub.Text = s.FocusMinutes >= 60
            ? $"약 {s.FocusMinutes / 60}시간 {s.FocusMinutes % 60}분 누적"
            : "누적 방해금지 집중 세션 시간";
        TxtStatProposals.Text = $"{s.ProposalCount} 건";
        TxtStatAccepted.Text = $"{s.AcceptCount} 건";
        TxtStatAcceptRate.Text = $"{s.AcceptRate:F1} %";
        StatsAcceptRateBar.Value = Math.Clamp(s.AcceptRate, 0.0, 100.0);
    }

    private void SetSaveStatus(string message, bool isError)
    {
        TxtSaveStatus.Text = message;
        TxtSaveStatus.Foreground = isError ? ErrorTextBrush : TealTextBrush;
    }

    private static bool TryParseThreshold(string text, int min, int max, out int value)
    {
        return int.TryParse(text.Trim(), out value) && value >= min && value <= max;
    }

    private static WpfMedia.SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new WpfMedia.SolidColorBrush(WpfMedia.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmMargins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(
        IntPtr hwnd,
        ref DwmMargins pMarInset);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attr,
        ref int attrValue,
        int attrSize);

    internal sealed record AppRuleRow(string ProcessName, string Category);
}

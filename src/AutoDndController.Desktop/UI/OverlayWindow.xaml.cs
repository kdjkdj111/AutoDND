using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AutoDndController.Interfaces;
using AutoDndController.Units;

namespace AutoDndController.Desktop.UI;

/// <summary>
/// Active window focus-preserving floating overlay for focus-state proposals.
/// </summary>
public partial class OverlayWindow : Window, IOverlayHost
{
    private const int GwlExStyle = -20;
    private const int WsExTopMost = 0x00000008;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private readonly DispatcherTimer _countdownTimer;
    private ActuatorUiUnit? _actuator;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private int _customExStyle = ActuatorUiUnit.WsExNoActivate;
    private int _remainingSec;
    private volatile bool _visibleState;
    private bool _allowClose;
    private bool _isClosed;

    public new bool IsVisible => _visibleState;

    public OverlayWindow()
    {
        InitializeComponent();

        _countdownTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _countdownTimer.Tick += OnTimerTick;

        SizeChanged += OnWindowSizeChanged;
    }

    /// <summary>
    /// Attaches the actuator unit notified on user action or timeout.
    /// </summary>
    public void AttachActuator(ActuatorUiUnit actuator) => _actuator = actuator;

    /// <summary>
    /// Displays the non-activating proposal overlay and starts the countdown.
    /// </summary>
    public void Show(string msg, int exStyle, bool topMost, int timeoutSec)
    {
        RunOnUi(() =>
        {
            if (_isClosed)
            {
                return;
            }

            _customExStyle = exStyle;
            Topmost = topMost;

            int safeTimeout = Math.Max(0, timeoutSec);
            _remainingSec = safeTimeout;
            MessageText.Text = string.IsNullOrEmpty(msg)
                ? "집중 작업 감지: 방해금지 켜기"
                : msg;
            CountdownText.Text = $"{_remainingSec}초 후 자동으로 닫힙니다";

            ConfigureCountdownProgress(safeTimeout);
            ApplyNoActivateStyles(_hwnd);

            _countdownTimer.Stop();
            if (safeTimeout > 0)
            {
                _countdownTimer.Start();
            }

            _visibleState = true;
            UpdatePosition();
            if (Visibility != Visibility.Visible)
            {
                base.Show();
            }
            UpdatePosition();
        });
    }

    void IOverlayHost.Close() => HideOverlay();

    /// <summary>
    /// Hides the overlay without disposing the window so it can be reused.
    /// </summary>
    public void HideOverlay()
    {
        RunOnUi(() =>
        {
            _countdownTimer.Stop();
            CountdownProgress.BeginAnimation(RangeBase.ValueProperty, null);
            _visibleState = false;
            if (!_isClosed && Visibility == Visibility.Visible)
            {
                Hide();
            }
        });
    }

    /// <summary>
    /// Allows the window to close permanently during application shutdown.
    /// </summary>
    public void AllowClose() => _allowClose = true;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyNoActivateStyles(_hwnd);

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
        UpdatePosition();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _countdownTimer.Stop();
            _visibleState = false;

            // Defer Hide() until OnClosing unwinds so Window._isClosing is cleared.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isClosed && !_visibleState && Visibility == Visibility.Visible)
                {
                    CountdownProgress.BeginAnimation(RangeBase.ValueProperty, null);
                    Hide();
                }
            }));
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _isClosed = true;
        _visibleState = false;
        _countdownTimer.Stop();
        _countdownTimer.Tick -= OnTimerTick;
        SizeChanged -= OnWindowSizeChanged;

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        base.OnClosed(e);
    }

    private void ConfigureCountdownProgress(int timeoutSec)
    {
        CountdownProgress.BeginAnimation(RangeBase.ValueProperty, null);
        int maxSec = Math.Max(1, timeoutSec);
        CountdownProgress.Maximum = maxSec;
        CountdownProgress.Value = timeoutSec;

        if (timeoutSec > 0)
        {
            var anim = new DoubleAnimation
            {
                From = timeoutSec,
                To = 0,
                Duration = TimeSpan.FromSeconds(timeoutSec),
                FillBehavior = FillBehavior.HoldEnd
            };
            CountdownProgress.BeginAnimation(RangeBase.ValueProperty, anim);
        }
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _remainingSec--;
        if (_remainingSec <= 0)
        {
            HideOverlay();
            _actuator?.OnCountdownElapsed();
            return;
        }

        CountdownText.Text = $"{_remainingSec}초 후 자동으로 닫힙니다";
    }

    private void OnAcceptButtonClick(object sender, RoutedEventArgs e)
    {
        HideOverlay();
        _actuator?.OnAcceptClick();
    }

    private void OnRejectButtonClick(object sender, RoutedEventArgs e)
    {
        HideOverlay();
        _actuator?.OnRejectClick();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_visibleState || Visibility == Visibility.Visible)
        {
            UpdatePosition();
        }
    }

    private void UpdatePosition()
    {
        Rect wa = SystemParameters.WorkArea;
        double width = ActualWidth;
        if (width <= 0)
        {
            Measure(new System.Windows.Size(
                double.PositiveInfinity,
                double.PositiveInfinity));
            width = DesiredSize.Width;
        }

        Left = wa.Left + (wa.Width - width) / 2.0;
        Top = wa.Top + 18.0;
    }

    private void ApplyNoActivateStyles(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        long current = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        int topMostFlag = Topmost ? WsExTopMost : 0;
        long required = (uint)(_customExStyle
            | WsExNoActivate
            | WsExToolWindow
            | topMostFlag);
        if ((current & required) != required)
        {
            _ = SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(current | required));
        }
    }

    private IntPtr WndProc(
        IntPtr hwnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }

        return IntPtr.Zero;
    }

    private void RunOnUi(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            action();
            return;
        }

        Dispatcher.BeginInvoke(action);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(
        IntPtr hWnd,
        int nIndex,
        IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(
        IntPtr hWnd,
        int nIndex,
        int dwNewLong);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex)
            : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtr(
        IntPtr hWnd,
        int nIndex,
        IntPtr dwNewLong) =>
        IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
            : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
}

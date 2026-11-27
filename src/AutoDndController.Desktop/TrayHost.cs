using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using AutoDndController.Desktop.Ai;
using AutoDndController.Desktop.UI;
using AutoDndController.Infrastructure;
using AutoDndController.Interfaces;
using AutoDndController.Models;
using AutoDndController.Units;
using DrawingColor = System.Drawing.Color;
using DrawingPen = System.Drawing.Pen;
using WinForms = System.Windows.Forms;
using WpfApp = System.Windows.Application;

namespace AutoDndController.Desktop;

public sealed class TrayHost : IDisposable
{
    private readonly Win32SystemEnvironment _env;
    private readonly OverlayWindow _overlay;
    private readonly PolicyHistoryUnit _history;
    private readonly ActuatorUiUnit _actuator;
    private readonly StateControllerUnit _controller;
    private readonly OnnxSemanticClassifier _classifier;
    private readonly ContextAnalyzerUnit _analyzer;
    private readonly ObservedContextAnalyzer _observed;
    private readonly ContextSensorUnit _sensor;
    private readonly MainWindow _mainWindow;
    private readonly WinForms.ContextMenuStrip _contextMenu;
    private readonly WinForms.NotifyIcon _trayIcon;
    private readonly DispatcherTimer _tooltipTimer;
    private readonly Icon _idleIcon;
    private readonly Icon _activeIcon;
    private bool _disposed;

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public TrayHost(string modelDir)
    {
        string dbPath = Path.Combine(
            AppContext.BaseDirectory, "data", "autodnd_local.db");

        _env = new Win32SystemEnvironment();
        _overlay = new OverlayWindow();
        _history = new PolicyHistoryUnit(dbPath);
        UserPolicyConfig policy = _history.LoadUserPolicy();

        _actuator = new ActuatorUiUnit(_env, _overlay);
        _overlay.AttachActuator(_actuator);

        _controller = new StateControllerUnit(
            _actuator, _history, policy, () => _env.Now);
        _actuator.AttachStateController(_controller);

        _classifier = new OnnxSemanticClassifier(modelDir);
        _analyzer = new ContextAnalyzerUnit(
            _classifier, _controller, policy.AppRules);
        _observed = new ObservedContextAnalyzer(_analyzer, _classifier);

        _history.OnPolicyUpdated = cfg =>
        {
            _analyzer.ReloadRules(cfg.AppRules);
            _controller.UpdatePolicy(cfg);
        };

        _sensor = new ContextSensorUnit(_env, _observed);
        _mainWindow = new MainWindow(
            _sensor, _analyzer, _controller, _actuator,
            _history, _classifier, _env, _observed);

        _idleIcon = CreateTrayIcon(DrawingColor.FromArgb(37, 99, 235));
        _activeIcon = CreateTrayIcon(DrawingColor.FromArgb(15, 118, 110));

        _contextMenu = new WinForms.ContextMenuStrip();
        _contextMenu.Items.Add(
            "모니터 · 설정 · 통계 열기", null, (_, _) => ShowMainWindow());
        _contextMenu.Items.Add("방해금지 수동 전환", null, (_, _) =>
        {
            _actuator.OnManualToggleClick();
            UpdateTrayVisual();
        });
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add("종료", null, (_, _) => ExitApp());

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = _idleIcon,
            Visible = true,
            Text = "AutoDND Controller (대기 중)",
            ContextMenuStrip = _contextMenu
        };
        _trayIcon.DoubleClick += (_, _) => ShowMainWindow();

        _tooltipTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _tooltipTimer.Tick += (_, _) => UpdateTrayVisual();
        _tooltipTimer.Start();

        _sensor.Start();
        ShowMainWindow();
    }

    public void ShowMainWindow()
    {
        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();
    }

    private void UpdateTrayVisual()
    {
        FocusState st = _controller.CurrentState;
        _trayIcon.Icon = st == FocusState.Active ? _activeIcon : _idleIcon;
        string dnd = _env.GetOsDndState() ? "DND ON" : "DND OFF";
        _trayIcon.Text = $"AutoDND [{st} | {dnd}]";
    }

    private void ExitApp()
    {
        if (_disposed)
        {
            return;
        }
        _tooltipTimer.Stop();
        _sensor.Stop();
        _trayIcon.Visible = false;

        _mainWindow.AllowClose();
        _mainWindow.Close();
        _overlay.AllowClose();
        _overlay.Close();

        Dispose();
        WpfApp.Current?.Shutdown();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        _tooltipTimer.Stop();
        _sensor.Dispose();
        _classifier.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _contextMenu.Dispose();
        _idleIcon.Dispose();
        _activeIcon.Dispose();
    }

    private static Icon CreateTrayIcon(DrawingColor bgColor)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(bgColor);
        g.FillEllipse(brush, 2, 2, 28, 28);
        using var pen = new DrawingPen(DrawingColor.White, 2.5f);
        g.DrawEllipse(pen, 8, 8, 16, 16);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using Icon temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}

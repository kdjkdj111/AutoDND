using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AutoDndController.Desktop.Ai;
using AutoDndController.Desktop.UI;
using AutoDndController.Interfaces;
using AutoDndController.Models;
using AutoDndController.Units;
using WinForms = System.Windows.Forms;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfMessageBox = System.Windows.MessageBox;

namespace AutoDndController.Desktop;

internal static class Program
{
    private const double ScreenshotDpi = 144.0; // 1.5x crisp HiDPI output

    [STAThread]
    private static int Main(string[] args)
    {
        bool isBenchmark = args.Contains("--benchmark");
        if (!TryGetScreenshotDir(args, out bool hasScreenshotFlag, out string? screenshotDir))
        {
            Console.Error.WriteLine("사용법: --screenshot-dir <dir>");
            return 1;
        }

        string? modelDir = ResolveModelDirectory();
        if (modelDir is null)
        {
            const string err = "ONNX 모델 폴더(models/multilingual-e5-small)를 " +
                               "찾을 수 없습니다.";
            if (isBenchmark || hasScreenshotFlag)
            {
                Console.Error.WriteLine(err);
                return 1;
            }
            WpfMessageBox.Show(
                err, "AutoDND", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }

        if (isBenchmark)
        {
            return RunBenchmark(modelDir);
        }

        if (hasScreenshotFlag)
        {
            return RunScreenshotCapture(modelDir, screenshotDir!);
        }

        WinForms.Application.SetHighDpiMode(WinForms.HighDpiMode.PerMonitorV2);
        WinForms.Application.EnableVisualStyles();
        WinForms.Application.SetCompatibleTextRenderingDefault(false);

        var app = new App();
        using var trayHost = new TrayHost(modelDir);
        app.Exit += (_, _) => trayHost.Dispose();
        app.Run();
        return 0;
    }

    private static bool TryGetScreenshotDir(
        string[] args, out bool hasFlag, out string? dir)
    {
        hasFlag = false;
        dir = null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--screenshot-dir", StringComparison.Ordinal))
            {
                hasFlag = true;
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    return false;
                }
                dir = args[i + 1];
                return true;
            }

            const string prefix = "--screenshot-dir=";
            if (arg.StartsWith(prefix, StringComparison.Ordinal))
            {
                hasFlag = true;
                string val = arg[prefix.Length..].Trim();
                if (string.IsNullOrWhiteSpace(val))
                {
                    return false;
                }
                dir = val;
                return true;
            }
        }
        return true;
    }

    private static int RunScreenshotCapture(string modelDir, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        string tempDbPath = Path.Combine(
            Path.GetTempPath(), $"autodnd_shot_{Guid.NewGuid():N}.db");

        try
        {
            WinForms.Application.SetHighDpiMode(WinForms.HighDpiMode.PerMonitorV2);
            _ = new App();

            DateTime baseNow = DateTime.Now;
            var env = new ScreenshotSystemEnvironment(baseNow.AddSeconds(-80));
            var overlay = new OverlayWindow();
            var history = new PolicyHistoryUnit(tempDbPath, () => env.Now);
            UserPolicyConfig policy = history.LoadUserPolicy();

            var actuator = new ActuatorUiUnit(env, overlay);
            overlay.AttachActuator(actuator);

            var controller = new StateControllerUnit(
                actuator, history, policy, () => env.Now);
            actuator.AttachStateController(controller);

            using var classifier = new OnnxSemanticClassifier(modelDir);
            var analyzer = new ContextAnalyzerUnit(
                classifier, controller, policy.AppRules);
            var observed = new ObservedContextAnalyzer(analyzer, classifier);

            history.OnPolicyUpdated = cfg =>
            {
                analyzer.ReloadRules(cfg.AppRules);
                controller.UpdatePolicy(cfg);
            };

            using var sensor = new ContextSensorUnit(env, observed);

            // Seed realistic sample focus logs into temp SQLite DB
            history.SaveSessionLog(
                baseNow.AddMinutes(-140), baseNow.AddMinutes(-95));
            history.SaveSessionLog(
                baseNow.AddMinutes(-80), baseNow.AddMinutes(-35));
            history.SaveProposalResult(
                ProposalType.Enter, ProposalResult.Accepted);
            history.SaveProposalResult(
                ProposalType.Exit, ProposalResult.Accepted);
            history.SaveProposalResult(
                ProposalType.Enter, ProposalResult.Accepted);
            history.SaveProposalResult(
                ProposalType.Enter, ProposalResult.Rejected);

            // Warm up ONNX + populate working set & stay timers
            const string sampleTitle = "C# async await 동작 원리 - Chrome";
            observed.AnalyzeContext(
                "code.exe", "MainWindow.xaml - AutoDndController", 3);
            env.Advance(TimeSpan.FromSeconds(2));

            env.SetForeground("chrome.exe", sampleTitle);
            sensor.PollActiveWindow();
            env.Advance(TimeSpan.FromSeconds(2));
            sensor.PollActiveWindow();
            env.Advance(TimeSpan.FromSeconds(76));
            sensor.PollActiveWindow();

            var mainWindow = new MainWindow(
                sensor, analyzer, controller, actuator,
                history, classifier, env, observed)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -32000,
                Top = -32000,
                ShowInTaskbar = false,
                ShowActivated = false
            };

            mainWindow.Show();
            FlushDispatcher(mainWindow.Dispatcher);

            CaptureMainTab(
                mainWindow, 0, Path.Combine(outputDir, "main_monitor.png"));
            CaptureMainTab(
                mainWindow, 1, Path.Combine(outputDir, "main_policy.png"));
            CaptureMainTab(
                mainWindow, 2, Path.Combine(outputDir, "main_stats.png"));

            mainWindow.AllowClose();
            mainWindow.Close();
            FlushDispatcher(mainWindow.Dispatcher);

            overlay.Show(
                "집중 작업 감지: 방해금지 켜기",
                ActuatorUiUnit.WsExNoActivate,
                true,
                ActuatorUiUnit.DefaultCountdownSec);
            FlushDispatcher(overlay.Dispatcher);
            overlay.UpdateLayout();
            FlushDispatcher(overlay.Dispatcher);

            RenderWindowContentToPng(
                overlay,
                Path.Combine(outputDir, "overlay.png"),
                WpfBrushes.Transparent,
                useWindowBounds: true);

            overlay.AllowClose();
            overlay.Close();
            FlushDispatcher(overlay.Dispatcher);
            Dispatcher.CurrentDispatcher.InvokeShutdown();
            return 0;
        }
        finally
        {
            TryDeleteFile(tempDbPath);
            TryDeleteFile(tempDbPath + "-wal");
            TryDeleteFile(tempDbPath + "-shm");
        }
    }

    private static void CaptureMainTab(
        MainWindow window, int tabIndex, string outputPath)
    {
        window.SelectTab(tabIndex);
        FlushDispatcher(window.Dispatcher);
        window.UpdateLayout();
        FlushDispatcher(window.Dispatcher);

        var previewWallpaper = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1),
            GradientStops =
            [
                new GradientStop(WpfColor.FromRgb(0x93, 0xC5, 0xFD), 0.0),
                new GradientStop(WpfColor.FromRgb(0xC7, 0xD2, 0xFE), 0.52),
                new GradientStop(WpfColor.FromRgb(0x7D, 0xD3, 0xFC), 1.0)
            ]
        };
        RenderWindowContentToPng(
            window,
            outputPath,
            previewWallpaper,
            useWindowBounds: false);
    }

    private static void RenderWindowContentToPng(
        Window window,
        string outputPath,
        System.Windows.Media.Brush background,
        bool useWindowBounds)
    {
        FrameworkElement? content = window.Content as FrameworkElement;
        Visual targetVisual = useWindowBounds ? window : (content ?? (Visual)window);

        double width = useWindowBounds
            ? window.ActualWidth
            : (content?.ActualWidth ?? window.ActualWidth);
        double height = useWindowBounds
            ? window.ActualHeight
            : (content?.ActualHeight ?? window.ActualHeight);

        if (width <= 0 || height <= 0)
        {
            window.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            window.Arrange(new Rect(window.DesiredSize));
            window.UpdateLayout();
            width = useWindowBounds
                ? window.ActualWidth
                : (content?.ActualWidth ?? window.ActualWidth);
            height = useWindowBounds
                ? window.ActualHeight
                : (content?.ActualHeight ?? window.ActualHeight);
        }

        double scale = ScreenshotDpi / 96.0;
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(width * scale));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(height * scale));

        var rtb = new RenderTargetBitmap(
            pixelWidth, pixelHeight, ScreenshotDpi, ScreenshotDpi, PixelFormats.Pbgra32);

        if (useWindowBounds)
        {
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                var brush = new VisualBrush(window)
                {
                    Stretch = Stretch.None,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top
                };
                dc.DrawRectangle(brush, null, new Rect(0, 0, width, height));
            }
            rtb.Render(dv);
        }
        else
        {
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
                var brush = new VisualBrush(targetVisual)
                {
                    Stretch = Stretch.None,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top
                };
                dc.DrawRectangle(brush, null, new Rect(0, 0, width, height));
            }
            rtb.Render(dv);
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using FileStream fs = File.Create(outputPath);
        encoder.Save(fs);
    }

    private static void FlushDispatcher(Dispatcher dispatcher)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(
            DispatcherPriority.ApplicationIdle,
            new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }),
            null);
        Dispatcher.PushFrame(frame);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup lock if SQLite handle is still finalizing.
        }
    }

    private static int RunBenchmark(string modelDir)
    {
        var lines = new List<string>();
        void Log(string s)
        {
            Console.WriteLine(s);
            lines.Add(s);
        }

        Log($"Loading ONNX model from: {modelDir}");
        using var classifier = new OnnxSemanticClassifier(modelDir);

        (string Title, bool ExpectedWork)[] samples =
        [
            ("Program.cs - Visual Studio Code", true),
            ("C# async await 동작 원리 - Microsoft Learn - Chrome", true),
            ("IEEE 829 Software Test Specification PDF - Edge", true),
            ("Pull Request #42: Refactor StateControllerUnit - GitHub", true),
            ("데이터베이스 정규화와 B-Tree 인덱스 강의 - Chrome", true),
            ("침착맨 삼국지 풀버전 레전드 모음 - YouTube", false),
            ("쿠팡 로켓배송 특가 게이밍 마우스 할인 - Chrome", false),
            ("네이버 웹툰 화산귀환 최신화 보기 - Chrome", false),
            ("인스타그램 릴스 실시간 인기 동영상 - Edge", false),
            ("리그 오브 레전드 T1 하이라이트 경기 다시보기 - YouTube", false)
        ];

        int correct = 0;
        double totalMs = 0;
        foreach (var (title, expectedWork) in samples)
        {
            var sw = Stopwatch.StartNew();
            float score = classifier.PredictWorkScore(title);
            sw.Stop();
            bool predicted = score >= ContextAnalyzerUnit.WorkScoreThreshold;
            if (predicted == expectedWork) correct++;
            totalMs += sw.Elapsed.TotalMilliseconds;
            Log(
                $"[{(predicted == expectedWork ? "OK" : "NG")}] " +
                $"score={score:F3} ({sw.Elapsed.TotalMilliseconds:F1}ms) " +
                $"exp={expectedWork,-5} | {title}");
        }

        double acc = correct * 100.0 / samples.Length;
        double avgMs = totalMs / samples.Length;
        double memMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        Log($"Accuracy: {correct}/{samples.Length} ({acc:F1}%), " +
            $"AvgLatency: {avgMs:F1} ms, WorkingSet: {memMb:F1} MB");

        string logPath = Path.Combine(
            AppContext.BaseDirectory, "benchmark_result.txt");
        File.WriteAllLines(logPath, lines);
        return acc >= 90.0 ? 0 : 2;
    }

    private static string? ResolveModelDirectory()
    {
        string[] roots = [AppContext.BaseDirectory, Directory.GetCurrentDirectory()];
        foreach (string start in roots)
        {
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 8 && dir is not null; i++)
            {
                string candidate = Path.Combine(
                    dir.FullName, "models", "multilingual-e5-small");
                if (File.Exists(Path.Combine(candidate, "model_quantized.onnx")))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
        }
        return null;
    }

    private sealed class ScreenshotSystemEnvironment : ISystemEnvironment
    {
        private string _proc = "code.exe";
        private string _title = "MainWindow.xaml - AutoDndController";
        private bool _dndEnabled;

        public ScreenshotSystemEnvironment(DateTime initialNow)
        {
            Now = initialNow;
        }

        public DateTime Now { get; private set; }

        public void Advance(TimeSpan delta) => Now = Now.Add(delta);

        public void SetForeground(string proc, string title)
        {
            _proc = proc;
            _title = title;
        }

        public (string ProcessName, string Title) GetForegroundWindowInfo() =>
            (_proc, _title);

        public int GetIdleSeconds() => 3;

        public bool IsFullscreenAppActive() => false;

        public bool SetOsDndState(bool enable)
        {
            _dndEnabled = enable;
            return true;
        }

        public bool GetOsDndState() => _dndEnabled;
    }
}

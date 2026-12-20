using System.Diagnostics;
using WinAutoHotspot.App.Forms;
using WinAutoHotspot.App.Services;
using WinAutoHotspot.App.Tray;
using WinAutoHotspot.Core.Models;
using WinAutoHotspot.Core.Orchestration;
using WinAutoHotspot.Core.Storage;

namespace WinAutoHotspot.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WinAutoHotspot");
        var configPath = Path.Combine(dataDir, "config.json");
        var logPath = Path.Combine(dataDir, "logs", "app.log");

        var logger = new RollingFileLogger(logPath);

        Application.ThreadException += (_, e) =>
        {
            logger.Error("UI 线程未处理异常。", e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            logger.Error("应用程序域未处理异常。", e.ExceptionObject as Exception);
        };

        using var singleInstance = new SingleInstanceGuard();
        if (!singleInstance.IsPrimaryInstance)
        {
            singleInstance.SignalExistingInstance();
            return;
        }

        var launchedViaAutoStart = args.Any(a =>
            string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        var exePath = Environment.ProcessPath ?? string.Empty;
        logger.Info($"WinAutoHotspot 启动 (autostart={launchedViaAutoStart}, path={exePath})");

        using var context = new HotspotApplicationContext(
            singleInstance,
            new JsonConfigStore(configPath),
            logger,
            exePath,
            launchedViaAutoStart);

        Application.Run(context);
    }
}

internal sealed class HotspotApplicationContext : ApplicationContext
{
    private readonly SingleInstanceGuard _singleInstance;
    private readonly RollingFileLogger _logger;
    private readonly WinNetworkMonitor _networkMonitor;
    private readonly PowerResumeMonitor _powerResumeMonitor;
    private readonly HotspotOrchestrator _orchestrator;
    private readonly TrayIconFactory _iconFactory;
    private readonly TrayController _trayController;
    private readonly MainForm _mainForm;
    private readonly CancellationTokenSource _cts = new();
    private readonly SynchronizationContext _uiContext;

    public HotspotApplicationContext(
        SingleInstanceGuard singleInstance,
        JsonConfigStore configStore,
        RollingFileLogger logger,
        string executablePath,
        bool launchedViaAutoStart)
    {
        _singleInstance = singleInstance;
        _logger = logger;
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        var tetheringService = new WinRtTetheringService(logger);
        _networkMonitor = new WinNetworkMonitor(logger);
        var autoStartService = new RegistryAutoStartService(logger);

        _orchestrator = new HotspotOrchestrator(
            tetheringService,
            _networkMonitor,
            autoStartService,
            configStore,
            logger,
            executablePath);

        _iconFactory = new TrayIconFactory();
        _trayController = new TrayController(_iconFactory);
        _mainForm = new MainForm(
            _orchestrator,
            _iconFactory,
            onMinimizeToTray: HandleMinimizeToTray,
            onOpenLog: OpenLogFile);

        _orchestrator.SnapshotChanged += OnSnapshotChanged;
        _networkMonitor.NetworkAvailabilityChanged += (_, _) =>
        {
            _ = Task.Run(() => _orchestrator.OnNetworkChangedAsync(ct: _cts.Token));
        };
        _powerResumeMonitor = new PowerResumeMonitor(
            logger,
            ct => _orchestrator.OnPowerResumedAsync(ct: ct));

        _singleInstance.ShowRequested += (_, _) =>
        {
            _uiContext.Post(_ => _mainForm.ShowAndActivate(), null);
        };

        _trayController.OpenSettingsRequested += (_, _) => _mainForm.ShowAndActivate();
        _trayController.OpenLogRequested += (_, _) => OpenLogFile();
        _trayController.ToggleHotspotRequested += async (_, _) =>
        {
            if (_orchestrator.CurrentSnapshot.State == HotspotState.Running)
            {
                await _orchestrator.StopManualAsync(_cts.Token);
            }
            else
            {
                await _orchestrator.StartManualAsync(_cts.Token);
            }
        };
        _trayController.ExitRequested += (_, _) => ExitApplication();

        if (!launchedViaAutoStart)
        {
            _mainForm.ShowAndActivate();
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var supportedBands = await tetheringService.GetSupportedBandsAsync(_cts.Token).ConfigureAwait(false);
                _mainForm.UpdateSupportedBands(supportedBands);
                await _orchestrator.InitializeAsync(launchedViaAutoStart, ct: _cts.Token).ConfigureAwait(false);
                await _orchestrator.RunBackgroundLoopAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
            catch (Exception ex)
            {
                _logger.Error("后台热点守护循环异常退出。", ex);
            }
        });
    }

    private void OnSnapshotChanged(object? sender, HotspotSnapshot snapshot)
    {
        _uiContext.Post(_ =>
        {
            _trayController.UpdateSnapshot(snapshot);
            _mainForm.ApplySnapshotThreadSafe(snapshot);
        }, null);
    }

    private void HandleMinimizeToTray()
    {
        if (!_orchestrator.CurrentConfig.MinimizeHintShown)
        {
            _trayController.ShowMinimizeHint();
            _ = _orchestrator.MarkMinimizeHintShownAsync();
        }
    }

    private void OpenLogFile()
    {
        try
        {
            var logFile = _logger.LogFilePath;
            if (!File.Exists(logFile))
            {
                _logger.Info("用户打开了运行日志。");
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = logFile,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Warn($"打开日志文件失败: {ex.Message}");
        }
    }

    private void ExitApplication()
    {
        _logger.Info("用户点击退出程序，正在清理资源...");
        _cts.Cancel();
        _mainForm.PrepareForExit();
        _mainForm.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _cts.Cancel();
            _orchestrator.SnapshotChanged -= OnSnapshotChanged;
            _powerResumeMonitor.Dispose();
            _networkMonitor.Dispose();
            _trayController.Dispose();
            _mainForm.Dispose();
            _iconFactory.Dispose();
            _orchestrator.Dispose();
            _cts.Dispose();
        }
        base.Dispose(disposing);
    }
}

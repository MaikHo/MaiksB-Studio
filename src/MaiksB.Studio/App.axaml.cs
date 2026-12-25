using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using MaiksB.Studio.ViewModels;
using System.Diagnostics;
using Avalonia.Threading;

namespace MaiksB.Studio;

/// <summary>Configures the application and connects the desktop lifetime to dependency injection.</summary>
public sealed partial class App : Application
{
    private readonly ServiceProvider _services;
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private MainWindow? _mainWindow;
    private DesktopShutdownCoordinator? _shutdown;
    private int _shutdownInProgress;
    private int _shutdownApproved;
    private int _providerDisposed;

    /// <summary>Creates the application and its root service provider.</summary>
    public App() => _services = DesktopServices.CreateProvider();

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
            var window = _services.GetRequiredService<MainWindow>();
            _mainWindow = window;
            var shell = window.ViewModel!;
            _shutdown = new DesktopShutdownCoordinator(shell.Operations,
                () => shell.Presentation.CaptureOwner().Resources,
                _services.GetRequiredService<IUiDispatcher>(), TimeSpan.FromSeconds(10));
            window.CloseRequested += BeginControlledShutdown;
            desktop.ShutdownRequested += OnShutdownRequested;
            desktop.Exit += OnExit;
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs args)
    {
        if (Volatile.Read(ref _shutdownApproved) != 0) return;
        args.Cancel = true;
        BeginControlledShutdown();
    }

    private void BeginControlledShutdown()
    {
        if (Volatile.Read(ref _shutdownApproved) != 0 || _shutdown is null ||
            _mainWindow?.TryAdmitEditorShutdown() == false ||
            Interlocked.CompareExchange(ref _shutdownInProgress, 1, 0) != 0) return;
        try { QueueFinalShutdown(() => _mainWindow?.SetShutdownStatus(null)); }
        catch (Exception error)
        {
            Trace.TraceError("The previous shutdown status could not be cleared ({0}).", error.GetType().Name);
        }
        _ = CompleteControlledShutdownAsync();
    }

    private async Task CompleteControlledShutdownAsync()
    {
        try
        {
            var result = await _shutdown!.RequestShutdownAsync().ConfigureAwait(false);
            if (result == DesktopShutdownResult.ReadyToExit)
            {
                QueueFinalShutdown(() =>
                {
                    try
                    {
                        Interlocked.Exchange(ref _shutdownApproved, 1);
                        _mainWindow!.SetShutdownStatus(null);
                        _mainWindow.ApproveClose();
                        _desktop!.Shutdown();
                    }
                    catch (Exception error)
                    {
                        Interlocked.Exchange(ref _shutdownApproved, 0);
                        _mainWindow!.ClearCloseApproval();
                        Trace.TraceError("The application could not enter its final shutdown phase ({0}).", error.GetType().Name);
                        ShowShutdownStatus(DesktopShutdownResult.Failed);
                    }
                });
                return;
            }

            ShowShutdownStatus(result);
        }
        catch (Exception error)
        {
            Trace.TraceError("The application could not finish its ordered shutdown ({0}).", error.GetType().Name);
            ShowShutdownStatus(DesktopShutdownResult.Failed);
        }
    }

    private void ShowShutdownStatus(DesktopShutdownResult result)
    {
        QueueFinalShutdown(() =>
        {
            try
            {
                if (Volatile.Read(ref _shutdownApproved) != 0) return;
                var copy = _mainWindow!.ViewModel!.Workspace.Copy;
                _mainWindow.SetShutdownStatus(result == DesktopShutdownResult.WaitingForCleanup
                    ? copy.ShutdownWaiting
                    : copy.ShutdownFailed);
            }
            catch (Exception error)
            {
                Trace.TraceError("A safe shutdown status could not be displayed ({0}).", error.GetType().Name);
            }
            finally
            {
                if (Volatile.Read(ref _shutdownApproved) == 0) Interlocked.Exchange(ref _shutdownInProgress, 0);
            }
        });
    }

    /// <summary>Queues the second shutdown phase after the native synchronous close event has returned.</summary>
    internal static void QueueFinalShutdown(Action action) =>
        Dispatcher.UIThread.Post(action, DispatcherPriority.Background);

    private void OnExit(object? sender, ControlledApplicationLifetimeExitEventArgs args)
    {
        if (Interlocked.Exchange(ref _providerDisposed, 1) != 0) return;
        try { _services.Dispose(); }
        catch (Exception error)
        {
            Trace.TraceError("The application service provider failed during final disposal ({0}).", error.GetType().Name);
        }
    }
}

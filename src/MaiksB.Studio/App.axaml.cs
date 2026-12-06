using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using MaiksB.Studio.ViewModels;
using System.Diagnostics;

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
            Interlocked.CompareExchange(ref _shutdownInProgress, 1, 0) != 0) return;
        _ = CompleteControlledShutdownAsync();
    }

    private async Task CompleteControlledShutdownAsync()
    {
        try
        {
            if (!await _shutdown!.RequestShutdownAsync().ConfigureAwait(false)) return;
            var dispatcher = _services.GetRequiredService<IUiDispatcher>();
            await dispatcher.InvokeAsync(() =>
            {
                Interlocked.Exchange(ref _shutdownApproved, 1);
                _mainWindow!.ApproveClose();
                _desktop!.Shutdown();
            }).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            Trace.TraceError("The application could not finish its ordered shutdown ({0}).", error.GetType().Name);
        }
        finally
        {
            if (Volatile.Read(ref _shutdownApproved) == 0) Interlocked.Exchange(ref _shutdownInProgress, 0);
        }
    }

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

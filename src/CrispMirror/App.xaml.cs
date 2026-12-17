using System.Threading;
using System.Windows;
using CrispMirror.Infrastructure;

namespace CrispMirror;

public partial class App : Application
{
    private const string InstanceMutexName = @"Local\CrispMirror.SingleInstance.v1";
    private const string ActivateEventName = @"Local\CrispMirror.Activate.v1";

    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activationCts;
    private Task? _activationTask;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (PreviewOptions.TryParse(e.Args, out var preview) && preview is not null)
        {
            var previewWindow = new MainWindow(preview);
            MainWindow = previewWindow;
            previewWindow.Show();
            return;
        }

        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            try
            {
                using var existing = EventWaitHandle.OpenExisting(ActivateEventName);
                existing.Set();
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException)
            {
                // The first instance is still starting; there is nothing else to signal.
            }

            Shutdown(0);
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _activationCts = new CancellationTokenSource();
        _activationTask = Task.Run(() =>
        {
            while (!_activationCts.Token.IsCancellationRequested)
            {
                if (_activateEvent.WaitOne(250))
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (MainWindow is MainWindow mainWindow)
                        {
                            mainWindow.ActivateFromSecondInstance();
                        }
                    });
                }
            }
        });

        AppLog.DeleteOldLogs();
        AppLog.Info("Application starting.");
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activationCts?.Cancel();
        try
        {
            _activateEvent?.Set();
        }
        catch (ObjectDisposedException)
        {
            // The activation event was already disposed.
        }

        try
        {
            _activationTask?.Wait(500);
        }
        catch (AggregateException)
        {
            // The listener loop ends with cancellation or disposal during process shutdown.
        }

        _activateEvent?.Dispose();
        _activationCts?.Dispose();

        if (_instanceMutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _instanceMutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // The mutex was already released or belonged to another thread during shutdown.
                }
            }

            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }
}

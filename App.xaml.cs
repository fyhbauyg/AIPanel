using System;
using System.Threading;
using System.Windows;

namespace AIPanel;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\AIPanel.SingleInstance.v1";
    private const string ShowWindowEventName = @"Local\AIPanel.ShowWindow.v1";
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showWindowEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            NotifyExistingInstance();
            Shutdown();
            return;
        }

        try
        {
            _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
            var listener = new Thread(ShowWindowWaitLoop)
            {
                IsBackground = true,
                Name = "AIPanel.ShowWindowListener"
            };
            listener.Start();
        }
        catch
        {
        }

        bool startup = false;
        if (e.Args != null)
        {
            foreach (string arg in e.Args)
            {
                if (string.Equals(arg, "--startup", StringComparison.OrdinalIgnoreCase))
                {
                    startup = true;
                    break;
                }
            }
        }

        var window = new MainWindow(startup);
        MainWindow = window;
        if (startup)
        {
            window.ShowInTaskbar = false;
            window.WindowState = WindowState.Minimized;
        }
        window.Show();
    }

    private static void NotifyExistingInstance()
    {
        for (int i = 0; i < 10; i++)
        {
            try
            {
                using var showEvent = EventWaitHandle.OpenExisting(ShowWindowEventName);
                showEvent.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(50);
            }
            catch
            {
                return;
            }
        }
    }

    private void ShowWindowWaitLoop()
    {
        try
        {
            var showEvent = _showWindowEvent;
            if (showEvent == null)
                return;
            while (true)
            {
                if (!showEvent.WaitOne())
                    return;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (MainWindow is MainWindow window)
                        window.ShowFromSecondInstance();
                }));
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch
        {
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _showWindowEvent?.Dispose();
        }
        catch
        {
        }
        try
        {
            if (_singleInstanceMutex != null)
            {
                _singleInstanceMutex.ReleaseMutex();
                _singleInstanceMutex.Dispose();
            }
        }
        catch
        {
        }
        base.OnExit(e);
    }
}

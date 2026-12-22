namespace DeskLauncher;

internal static class Program
{
    internal const string AppName = "桌面启动器";

    [STAThread]
    private static int Main()
    {
        ApplicationConfiguration.Initialize();

        try
        {
            using var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DeskLauncher.Show");
            using var instance = new Mutex(true, @"Local\DeskLauncher.Manager", out bool isFirstInstance);
            if (!isFirstInstance)
            {
                showRequest.Set();
                return 0;
            }

            using var window = new LauncherForm(new LauncherStore());
            _ = window.Handle;
            var listener = ThreadPool.RegisterWaitForSingleObject(
                showRequest, (_, _) =>
                {
                    try
                    {
                        window.BeginInvoke(window.ShowManager);
                    }
                    catch (InvalidOperationException)
                    {
                        // The manager has already shut down.
                    }
                }, null, Timeout.Infinite, executeOnlyOnce: false);
            try
            {
                Application.Run(window);
                return 0;
            }
            finally
            {
                listener.Unregister(null);
                instance.ReleaseMutex();
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

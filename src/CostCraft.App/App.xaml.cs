using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace CostCraft.App;

public partial class App : Application
{
    private const string MutexName = @"Local\CostCraft_Desktop_SingleInstance_v1";
    private const uint GwOwner = 4;
    private const int SwShow = 5;
    private const int SwRestore = 9;

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _singleInstanceMutex = new Mutex(initiallyOwned: true, name: MutexName, out var createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            if (ActivateExistingInstance())
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                Shutdown(0);
                return;
            }

            TerminateOrphanInstances();
            try
            {
                _ownsMutex = _singleInstanceMutex.WaitOne(TimeSpan.FromSeconds(2));
            }
            catch (AbandonedMutexException)
            {
                _ownsMutex = true;
            }
        }

        var mainWindow = new Views.MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();

        if (e.Args.Length > 0
            && File.Exists(e.Args[0])
            && e.Args[0].EndsWith(".cost", StringComparison.OrdinalIgnoreCase))
        {
            mainWindow.OpenProjectFile(e.Args[0]);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstanceMutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch
                {
                    // Ignore if already released
                }
            }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            _ownsMutex = false;
        }

        base.OnExit(e);
    }

    private static bool ActivateExistingInstance()
    {
        var activated = false;
        try
        {
            var currentPid = Environment.ProcessId;
            var candidates = Process.GetProcessesByName("CostCraft.App")
                .Where(p => p.Id != currentPid)
                .ToArray();

            foreach (var proc in candidates)
            {
                try
                {
                    if (activated) continue;

                    var hWnd = FindVisibleMainWindow((uint)proc.Id);
                    if (hWnd != IntPtr.Zero)
                    {
                        ShowWindow(hWnd, IsIconic(hWnd) ? SwRestore : SwShow);
                        SetForegroundWindow(hWnd);
                        activated = true;
                    }
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore foreground activation errors
        }

        return activated;
    }

    private static void TerminateOrphanInstances()
    {
        try
        {
            var currentPid = Environment.ProcessId;
            var candidates = Process.GetProcessesByName("CostCraft.App")
                .Where(p => p.Id != currentPid)
                .ToArray();

            foreach (var proc in candidates)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(3000);
                    }
                }
                catch
                {
                    // Ignore failures killing orphan instances
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore enumeration errors
        }
    }

    private static IntPtr FindVisibleMainWindow(uint processId)
    {
        var topLevel = IntPtr.Zero;
        var fallback = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == processId && IsWindowVisible(hWnd) && GetWindowTextLength(hWnd) > 0)
            {
                if (GetWindow(hWnd, GwOwner) == IntPtr.Zero)
                {
                    topLevel = hWnd;
                    return false;
                }

                if (fallback == IntPtr.Zero)
                    fallback = hWnd;
            }
            return true;
        }, IntPtr.Zero);
        return topLevel != IntPtr.Zero ? topLevel : fallback;
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CostCraft");
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "crash.log");
            File.AppendAllText(
                logPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}{Environment.NewLine}{new string('-', 60)}{Environment.NewLine}");
        }
        catch
        {
            // Ignore logging failures
        }

        MessageBox.Show(
            $"操作过程中遇到异常，已记录诊断日志：\n{e.Exception.Message}\n\n软件将继续保持运行，请核查当前操作。",
            "CostCraft 异常提示",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);

        e.Handled = true;
    }
}

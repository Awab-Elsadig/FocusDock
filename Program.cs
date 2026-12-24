using System.IO;
using System.Windows;

namespace FocusDock;

internal static class Program
{
    private const string MutexName = @"Local\Awab.FocusDock";
    internal static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FocusDock");
    internal static string StartupLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Focus Dock.lnk");

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--self-test", var report, ..]) return SelfTest(report, args.Length > 2 ? args[2] : null);
        using var instance = new Mutex(true, MutexName, out var first);
        if (!first) return 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        try { return app.Run(new DockWindow(new TaskStore(Path.Combine(DataFolder, "tasks.json")))); }
        finally { instance.ReleaseMutex(); }
    }

    internal static void EnableStartup()
    {
        var shell = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows shortcut support is unavailable.");
        dynamic automation = Activator.CreateInstance(shell)!;
        dynamic shortcut = automation.CreateShortcut(StartupLink);
        shortcut.TargetPath = Environment.ProcessPath!;
        shortcut.WorkingDirectory = AppContext.BaseDirectory;
        shortcut.Description = "Open Focus Dock after signing in to Windows";
        shortcut.IconLocation = Environment.ProcessPath! + ",0";
        shortcut.Save();
    }

    private static int SelfTest(string report, string? images)
    {
        var dir = Path.Combine(Path.GetTempPath(), "focusdock-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "tasks.json");
            var store = new TaskStore(path);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var window = new DockWindow(store, Path.Combine(dir, "placement.json"));
            window.TestInteractions();
            var motion = window.TestMotion(images);
            window.TestRetries();
            SyncTests.Run(Path.Combine(dir, "sync"));
            var kept = store.Active.Count();
            if (new TaskStore(path).Active.Count() != kept) throw new Exception("Active tasks were not restored from disk.");
            foreach (var task in store.Active.ToArray()) store.Complete(task.Id);
            var loaded = new TaskStore(path);
            if (loaded.Active.Any() || loaded.History.Count() != kept || !loaded.History.Any(t => t.Waiting))
                throw new Exception("History or waiting state did not survive restart.");
            for (int i = 0; i < 24; i++)
            {
                store.Add("History item " + i);
                store.Complete(store.Active.Last().Id);
            }
            if (store.History.Count() != 20 || new TaskStore(path).History.Count() != 20)
                throw new Exception("History limit failed.");
            window.Close();
            app.Shutdown();
            File.WriteAllText(report, "PASS: tasks, hidden subtasks, waiting, undo, Done, quick add, edges, reload, history limit, animations, interrupted animations, the five-retry limit, and two-way status and subtask sync. " + motion);
            return 0;
        }
        catch (Exception e) { File.WriteAllText(report, e.ToString()); return 1; }
    }
}
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace Vitrine.Services;

// Ouvrir l'appli avec le PC. Windows fait attendre plus d'une minute les applis de sa liste de démarrage :
// une tâche « à l'ouverture de session » part tout de suite. Si elle est refusée, on garde la liste.
internal static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "Vitrine";
    private const string OldName = "AllAppli";
    private static string Command => $"\"{Environment.ProcessPath}\" --autostart";

    // L'appli s'appelait AllAppli avant : on reprend son lancement au démarrage sous le nom Vitrine.
    internal static void MigrateOldEntry()
    {
        if (Store.Capture) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(OldName) is not null) SetEnabled(true);
    }

    internal static bool IsEnabled() => InList() || HasTask();

    private static bool InList()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    internal static void SetEnabled(bool enabled)
    {
        if (Store.Capture) return;
        var task = enabled && AddTask();
        if (!enabled) RemoveTask();
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.DeleteValue(OldName, throwOnMissingValue: false);
        if (enabled && !task) key.SetValue(Name, Command);
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }

    // Les versions d'avant étaient dans la liste de Windows : on passe au départ rapide, sauf si la personne l'a coupé dans Windows.
    internal static void Quicken()
    {
        if (Store.Capture) return;
        Task.Run(() =>
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                var refused = key?.GetValue(Name) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
                if (InList() && !refused) SetEnabled(true);
            }
            catch { }
        });
    }

    // Parti avant le bureau, on attend qu'il soit là.
    internal static void WaitForDesktop(bool icons = false)
    {
        if (Store.Capture) return;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 60 && (GetShellWindow() == IntPtr.Zero || FindWindow("Shell_TrayWnd", null) == IntPtr.Zero)) Thread.Sleep(50);
        if (!icons) return;
        // Les icônes du bureau arrivent petit à petit : on attend que leur nombre ne bouge plus.
        clock.Restart();
        for (int last = -1, same = 0; same < 4 && clock.Elapsed.TotalSeconds < 10;)
        {
            var count = IconCount();
            same = count > 0 && count == last ? same + 1 : 0;
            last = count;
            if (same < 4) Thread.Sleep(50);
        }
    }

    private static int IconCount()
    {
        var view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        for (var worker = IntPtr.Zero; view == IntPtr.Zero;)
        {
            worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
            if (worker == IntPtr.Zero) return -1;
            view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
        }
        return SendMessageTimeout(FindWindowEx(view, IntPtr.Zero, "SysListView32", null), 0x1004, 0, 0, 2, 500, out var count) == IntPtr.Zero ? -1 : (int)count;
    }

    private static dynamic Tasks()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    private static bool HasTask()
    {
        try
        {
            dynamic task = Tasks().GetTask(Name);
            return task.Enabled && string.Equals(((string)task.Definition.Actions[1].Path).Trim('"'), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void RemoveTask() { try { Tasks().DeleteTask(Name, 0); } catch { } }

    private static bool AddTask()
    {
        try
        {
            var user = WindowsIdentity.GetCurrent().User!.Value;
            // Priorité 4 : la même qu'une appli ouverte à la main. D'office, une tâche passe après tout le reste.
            Tasks().RegisterTask(Name, $"""
                <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
                  <RegistrationInfo><Description>Ouvre {Name} avec le PC.</Description></RegistrationInfo>
                  <Triggers><LogonTrigger><UserId>{user}</UserId></LogonTrigger></Triggers>
                  <Principals><Principal id="A"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
                  <Settings>
                    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                    <Priority>4</Priority>
                  </Settings>
                  <Actions Context="A"><Exec><Command>{SecurityElement.Escape(Environment.ProcessPath)}</Command><Arguments>--autostart</Arguments></Exec></Actions>
                </Task>
                """, 6, null, null, 3);
            return HasTask();
        }
        catch { return false; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? windowName);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, nint w, nint l, uint flags, uint wait, out nint result);
}

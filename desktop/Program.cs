using System.Runtime.InteropServices;

namespace ServerPoiNavigator;

internal static class Program
{
    private const string InstanceName = "7dtd-poi-navigator-193a27a6-e06e-40ad-a354-1b75f0958cc1";
    internal static readonly uint ShowWindowMessage = RegisterWindowMessage(InstanceName);

    [STAThread]
    private static void Main()
    {
        using var instance = new Mutex(true, @"Local\" + InstanceName, out bool first);
        if (!first)
        {
            AllowSetForegroundWindow(-1);
            PostMessage(0xffff, ShowWindowMessage, 0, 0);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new NavigatorForm());
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}

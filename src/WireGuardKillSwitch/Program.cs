using System.Security.Principal;

namespace WireGuardKillSwitch;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        if (!Environment.Is64BitProcess)
        {
            MessageBox.Show("Программа работает только в 64-разрядной Windows.", "WireGuard Kill Switch",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using (var identity = WindowsIdentity.GetCurrent())
        {
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            {
                MessageBox.Show("Запустите программу от имени администратора.", "WireGuard Kill Switch",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        Application.Run(new MainForm());
    }
}

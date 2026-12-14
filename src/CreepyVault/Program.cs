namespace CreepyVault;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var singleInstance = new Mutex(true, @"Local\CreepyVault_SingleInstance_v1", out bool isNew);
        if (!isNew)
        {
            MessageBox.Show(
                "CreepyVault is already running.",
                "CreepyVault",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

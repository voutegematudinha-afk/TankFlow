namespace TankFlow.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Uri? server = null;
        if (args.Length != 0 && (args.Length != 2 || args[0] != "--server" ||
            !Uri.TryCreate(args[1], UriKind.Absolute, out server) || server.Scheme != Uri.UriSchemeHttps ||
            server.AbsolutePath != "/" || server.UserInfo.Length > 0 || server.Query.Length > 0 || server.Fragment.Length > 0))
        {
            MessageBox.Show("Abra o TankFlow sem argumentos ou informe o endereço do servidor com --server https://servidor.",
                "TankFlow", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var instance = new Mutex(true, @"Local\TankFlow.Desktop", out var firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show("O TankFlow já está aberto nesta sessão do Windows.", "TankFlow",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try { System.Windows.Forms.Application.Run(new MainWindow(server)); }
        finally { instance.ReleaseMutex(); }
    }
}

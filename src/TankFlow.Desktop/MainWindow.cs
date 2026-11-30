using Microsoft.AspNetCore.Builder;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using TankFlow.API;

namespace TankFlow.Desktop;

internal sealed class MainWindow : Form
{
    // A stable origin keeps the app's browser preferences across restarts.
    private const int LocalPort = 5186;
    private readonly Uri? _server;
    private readonly string _profile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TankFlow");
    private readonly CancellationTokenSource _cancel = new();
    private readonly WebView2 _view = new() { Dock = DockStyle.Fill, Visible = false };
    private Task? _startup;
    private WebApplication? _app;
    private FileStream? _dataLock;
    private bool _closing;
    private bool _stopped;

    public MainWindow(Uri? server)
    {
        _server = server;
        Text = server is null ? "TankFlow" : $"TankFlow — {server.Host}";
        Icon = Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 550);
        Size = new Size(1200, 800);
        Controls.Add(new Label { Text = "Iniciando o TankFlow…", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter });
        Controls.Add(_view);
        Shown += (_, _) => _startup = StartAsync();
        FormClosing += CloseAsync;
    }

    private async Task StartAsync()
    {
        try
        {
            Directory.CreateDirectory(_profile);
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Path.Combine(_profile, "WebView2"));
            _cancel.Token.ThrowIfCancellationRequested();
            await _view.EnsureCoreWebView2Async(environment);
            _cancel.Token.ThrowIfCancellationRequested();

            var address = _server ?? new Uri($"http://127.0.0.1:{LocalPort}/");
            if (_server is null)
            {
                var data = Path.Combine(_profile, "Data");
                Directory.CreateDirectory(data);
                _dataLock = new FileStream(Path.Combine(data, "tankflow.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                if (DesktopInstallation.NeedsAdministrator(data))
                {
                    using var setup = new AdministratorDialog();
                    if (setup.ShowDialog(this) != DialogResult.OK)
                    {
                        BeginInvoke((Action)Close);
                        return;
                    }
                    DesktopInstallation.CreateAdministrator(data, setup.Password);
                }
                var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
                if (!File.Exists(Path.Combine(webRoot, "index.html")))
                    throw new FileNotFoundException("A interface do TankFlow não foi instalada.");
                var builder = DesktopInstallation.CreateBuilder(data, webRoot, LocalPort);
                _app = await TankFlowHost.BuildAsync(builder);
                await _app.StartAsync(_cancel.Token);
            }

            var web = _view.CoreWebView2;
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.IsWebMessageEnabled = false;
            web.NavigationStarting += (_, e) => e.Cancel = !IsSameApp(e.Uri, address);
            web.NewWindowRequested += (_, e) => e.Handled =
                !IsSameApp(e.Uri, address) &&
                !(e.Uri.StartsWith("blob:", StringComparison.Ordinal) && IsSameApp(e.Uri[5..], address)) &&
                !string.Equals(e.Uri, "about:blank", StringComparison.Ordinal);
            web.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && !_closing)
                    MessageBox.Show(this, "Não foi possível carregar o TankFlow. Confira se o servidor está ligado e se o endereço está correto.",
                        "TankFlow", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            _view.Visible = true;
            _view.BringToFront();
            web.Navigate(address.AbsoluteUri);
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested) { }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "Instale o Microsoft Edge WebView2 Runtime e abra o TankFlow novamente. Veja os requisitos no guia de instalação.",
                "TankFlow", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            BeginInvoke((Action)Close);
        }
        catch (Exception ex)
        {
            WriteError(ex);
            if (!_closing)
            {
                MessageBox.Show(this, $"Não foi possível iniciar o TankFlow. Confira se a porta {LocalPort} está livre e se a pasta de dados está acessível. Consulte TankFlow\\inicio.log em %LOCALAPPDATA%.",
                    "TankFlow", MessageBoxButtons.OK, MessageBoxIcon.Error);
                BeginInvoke((Action)Close);
            }
        }
    }

    private static bool IsSameApp(string target, Uri address) =>
        Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 &&
        uri.Scheme == address.Scheme && uri.IdnHost == address.IdnHost && uri.Port == address.Port;

    private async void CloseAsync(object? sender, FormClosingEventArgs e)
    {
        if (_stopped) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        _cancel.Cancel();
        try
        {
            if (_startup is not null) await _startup;
            _view.Dispose();
            if (_app is not null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try { await _app.StopAsync(timeout.Token); }
                finally { await _app.DisposeAsync(); }
            }
        }
        catch (Exception ex) { WriteError(ex); }
        finally
        {
            _dataLock?.Dispose();
            _cancel.Dispose();
            _stopped = true;
            BeginInvoke((Action)Close);
        }
    }

    private void WriteError(Exception error)
    {
        try { File.WriteAllText(Path.Combine(_profile, "inicio.log"), $"{DateTimeOffset.Now:O}{Environment.NewLine}{error}"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

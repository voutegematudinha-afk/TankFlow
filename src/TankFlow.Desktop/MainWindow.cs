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
    private readonly string _version = typeof(MainWindow).Assembly.GetName().Version!.ToString(3);
    private readonly string _profile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TankFlow");
    private readonly CancellationTokenSource _cancel = new();
    private readonly WebView2 _view = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Label _startupStatus = new() { TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Top, Height = 44 };
    private Task? _startup;
    private WebApplication? _app;
    private FileStream? _dataLock;
    private bool _closing;
    private bool _stopped;

    public MainWindow(Uri? server)
    {
        _server = server;
        Text = server is null ? $"TankFlow {_version}" : $"TankFlow {_version} — {server.Host}";
        Icon = Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(800, 550);
        Size = new Size(1200, 800);
        var ink = Color.FromArgb(16, 27, 43);
        var accent = Color.FromArgb(240, 120, 36);
        BackColor = ink;
        var splash = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3, BackColor = ink };
        splash.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        splash.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        splash.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        splash.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        splash.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        splash.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        var center = new Panel { Dock = DockStyle.Fill, Height = 210, Padding = new Padding(18) };
        center.Controls.Add(new ProgressBar { Dock = DockStyle.Bottom, Height = 7, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30 });
        _startupStatus.ForeColor = Color.Gainsboro;
        _startupStatus.Text = "Preparando a interface…";
        center.Controls.Add(_startupStatus);
        center.Controls.Add(new Label { Text = "POLO  /  TankFlow", Dock = DockStyle.Top, Height = 70, Font = new Font("Segoe UI", 26, FontStyle.Bold), ForeColor = accent, TextAlign = ContentAlignment.MiddleCenter });
        center.Controls.Add(new Label { Text = $"Versão {_version}", Dock = DockStyle.Bottom, Height = 32, ForeColor = Color.Gainsboro, TextAlign = ContentAlignment.MiddleCenter });
        splash.Controls.Add(center, 1, 1);
        Controls.Add(splash);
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
                _startupStatus.Text = "Conferindo a instalação e o backup…";
                await DesktopInstallation.BackupBeforeUpdateAsync(builder, _version);
                _startupStatus.Text = "Abrindo o banco e iniciando o serviço…";
                _app = await TankFlowHost.BuildAsync(builder);
                await _app.StartAsync(_cancel.Token);
                await DesktopInstallation.RecordInstalledVersionAsync(data, _version);
            }

            var web = _view.CoreWebView2;
            if (_server is null)
            {
                // The local server always has the installed UI. Keep the browser profile (and its
                // preferences), but do not let an older service worker or HTTP cache serve that UI.
                await web.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
                await web.CallDevToolsProtocolMethodAsync("Network.setBypassServiceWorker", """{"bypass":true}""");
                await web.CallDevToolsProtocolMethodAsync("Network.setCacheDisabled", """{"cacheDisabled":true}""");
                _cancel.Token.ThrowIfCancellationRequested();
            }
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.IsWebMessageEnabled = false;
            web.NavigationStarting += (_, e) => e.Cancel = !IsAppContent(e.Uri, address);
            web.NewWindowRequested += (_, e) => e.Handled =
                !IsAppContent(e.Uri, address) &&
                !string.Equals(e.Uri, "about:blank", StringComparison.Ordinal);
            var ui = SynchronizationContext.Current!;
            web.DownloadStarting += (_, e) => ChooseDownloadDestination(e, ui);
            web.NavigationCompleted += (_, e) =>
            {
                if (e.IsSuccess && !_closing)
                {
                    _view.Visible = true;
                    _view.BringToFront();
                }
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && !_closing)
                {
                    _startupStatus.Text = "Falha na conexão. Verifique o endereço e reabra o TankFlow.";
                    MessageBox.Show(this, "Não foi possível carregar o TankFlow. Confira se o servidor está ligado e se o endereço está correto.",
                        "TankFlow", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    if (!_view.Visible) BeginInvoke((Action)Close);
                }
            };
            _startupStatus.Text = "Carregando o TankFlow…";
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

    // Authenticated exports are downloaded via an object URL owned by this app.
    private static bool IsAppContent(string target, Uri address) =>
        IsSameApp(target, address) ||
        (target.StartsWith("blob:", StringComparison.Ordinal) && IsSameApp(target[5..], address));

    private void ChooseDownloadDestination(CoreWebView2DownloadStartingEventArgs args, SynchronizationContext ui)
    {
        var deferral = args.GetDeferral();
        // A modal dialog must run outside the WebView2 event callback.
        ui.Post(_ =>
        {
            using (deferral)
            {
                args.Handled = true;
                if (_closing || IsDisposed)
                {
                    args.Cancel = true;
                    return;
                }

                using var dialog = new SaveFileDialog
                {
                    Title = "Salvar arquivo do TankFlow",
                    FileName = Path.GetFileName(args.ResultFilePath),
                    OverwritePrompt = true,
                    CheckPathExists = true
                };
                if (dialog.ShowDialog(this) != DialogResult.OK || _closing)
                {
                    args.Cancel = true;
                    return;
                }

                args.ResultFilePath = dialog.FileName;
                var download = args.DownloadOperation;
                EventHandler<object>? stateChanged = null;
                stateChanged = (_, _) =>
                {
                    if (download.State == CoreWebView2DownloadState.InProgress) return;
                    download.StateChanged -= stateChanged;
                    if (download.State != CoreWebView2DownloadState.Interrupted || _closing) return;
                    var reason = download.InterruptReason;
                    ui.Post(_ =>
                    {
                        if (!_closing && !IsDisposed)
                            MessageBox.Show(this, reason is CoreWebView2DownloadInterruptReason.ServerUnauthorized or CoreWebView2DownloadInterruptReason.ServerForbidden
                                ? "O servidor recusou o download. Saia do TankFlow, entre novamente e tente baixar o arquivo."
                                : $"O download foi interrompido ({reason}).",
                                "TankFlow", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }, null);
                };
                download.StateChanged += stateChanged;
            }
        }, null);
    }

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
        try { File.AppendAllText(Path.Combine(_profile, "inicio.log"), $"{DateTimeOffset.UtcNow:O} | {error.GetType().Name}{Environment.NewLine}"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

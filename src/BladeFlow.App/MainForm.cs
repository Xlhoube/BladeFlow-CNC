using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace BladeFlow.App;

public sealed class MainForm : Form
{
    private readonly WebView2 _webView;
    private readonly string? _devUrl;
    private BridgeDispatcher? _dispatcher;

    public MainForm(string? devUrl = null)
    {
        _devUrl = devUrl;
        Text = "BladeFlow CNC — Estúdio de Controlo (TPS X9 / S2)";
        Width = 1440;
        Height = 900;
        MinimumSize = new Size(1100, 720);
        BackColor = Color.FromArgb(11, 15, 23);
        StartPosition = FormStartPosition.CenterScreen;
        WindowState = FormWindowState.Maximized;

        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            // Ignore icon extraction errors in headless or custom hosts.
        }

        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(11, 15, 23)
        };
        Controls.Add(_webView);

        Load += OnFormLoad;
        FormClosed += (_, _) => _dispatcher?.Dispose();
    }

    private async void OnFormLoad(object? sender, EventArgs e)
    {
        try
        {
            string userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BladeFlowCNC",
                "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await _webView.EnsureCoreWebView2Async(env);

            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = true;

            _dispatcher = new BridgeDispatcher(this, EmitEventJson);
            _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

            if (!string.IsNullOrWhiteSpace(_devUrl))
            {
                _webView.CoreWebView2.Navigate(_devUrl);
            }
            else
            {
                string wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
                if (!Directory.Exists(wwwroot) || !File.Exists(Path.Combine(wwwroot, "index.html")))
                {
                    MessageBox.Show(
                        $"Pasta de interface não encontrada em:\n{wwwroot}",
                        "BladeFlow CNC",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }

                _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "bladeflow.local",
                    wwwroot,
                    CoreWebView2HostResourceAccessKind.Allow);
                _webView.CoreWebView2.Navigate("https://bladeflow.local/index.html");
            }

            _webView.Focus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Erro ao iniciar o motor WebView2:\n{ex.Message}",
                "BladeFlow CNC",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_dispatcher == null) return;
        string responseJson = await _dispatcher.HandleMessageAsync(e.WebMessageAsJson);
        EmitEventJson(responseJson);
    }

    private void EmitEventJson(string json)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => EmitEventJson(json));
            return;
        }
        _webView.CoreWebView2?.PostWebMessageAsJson(json);
    }
}

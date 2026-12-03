using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.UI;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace revit_mcp_plugin.Panel
{
    /// <summary>
    /// Modeless floating Agent Canvas window: Model (3D) + Dynamic Report (panel_show_report).
    /// Resizable, maximizable, movable to secondary monitors, owned by Revit's main window,
    /// and hidden (not disposed) on close so WebView2 state stays warm and instant.
    /// </summary>
    internal sealed class PanelService
    {
        private static PanelService _instance;

        public static PanelService Instance => _instance ??= new PanelService();

        private readonly DockablePaneId _paneId = new DockablePaneId(new Guid(PanelBuildInfo.PaneGuid));
        private readonly object _queueLock = new object();
        private readonly List<string> _pendingMessages = new List<string>();

        private Window _window;
        private string _windowTitle = "MCP Agent Canvas";
        private bool _shuttingDown;

        private Grid _view;
        private Grid _content;
        private TextBlock _title;

        private WebView2 _webView;
        private Grid _webViewHost;
        private TextBlock _fallback;
        private bool _webViewStarted;
        private bool _jsReady;
        private string _activeSurface = "model";

        private bool _registered;
        private string _lastError;

        public DockablePaneId PaneId => _paneId;
        public FrameworkElement View => _view;
        public string LastError => _lastError;
        public bool WebViewReady => _webViewStarted;
        public bool AppWebViewReady => false;
        public string ActiveApp => null;
        public string ActiveSurface => _activeSurface;

        public string PanelFolder => Path.Combine(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Path.GetTempPath(),
            "panel-view");
        public string PanelTmpFolder => Path.Combine(PanelFolder, "tmp");

        public void PostWebMessage(string json)
        {
            if (string.IsNullOrEmpty(json)) return;

            WebView2 target = _webView;
            if (target == null || !_webViewStarted || !_jsReady)
            {
                lock (_queueLock)
                {
                    if (_pendingMessages.Count >= 64) _pendingMessages.RemoveAt(0);
                    _pendingMessages.Add(json);
                }
                WritePanelLog("post_web_message_queued bytes=" + json.Length + " started=" + _webViewStarted + " jsReady=" + _jsReady);
                return;
            }

            WritePanelLog("post_web_message bytes=" + json.Length + " surface=" + _activeSurface);
            DispatchWebMessage(target, json);
        }

        internal void NotifyJsReady()
        {
            _jsReady = true;
            List<string> toFlush = null;
            lock (_queueLock)
            {
                if (_pendingMessages.Count > 0)
                {
                    toFlush = new List<string>(_pendingMessages);
                    _pendingMessages.Clear();
                }
            }

            WebView2 target = _webView;
            if (toFlush == null || target == null || !_webViewStarted) return;

            WritePanelLog("flushing_queued_messages count=" + toFlush.Count);
            foreach (string msg in toFlush)
                DispatchWebMessage(target, msg);
        }

        private void DispatchWebMessage(WebView2 target, string json)
        {
            void Send()
            {
                try
                {
                    if (target.CoreWebView2 == null)
                    {
                        WritePanelLog("post_web_message_skipped corewebview2_null");
                        return;
                    }
                    target.CoreWebView2.PostWebMessageAsJson(json);
                }
                catch (Exception ex) { WritePanelLog("post_web_message_failed: " + ex.Message); }
            }

            if (target.Dispatcher.CheckAccess()) Send();
            else target.Dispatcher.InvokeAsync(Send);
        }

        /// <summary>model | report — both on the single WebView2 (index.html).</summary>
        public void SetSurface(string surface)
        {
            void Apply()
            {
                string next = (surface ?? "model").Trim().ToLowerInvariant();
                if (next != "report") next = "model";

                _activeSurface = next;
                string label = next == "report" ? "Agent Canvas · Report" : "Agent Canvas · Model";
                if (_title != null) _title.Text = label;
                if (_window != null) _window.Title = label;
                WritePanelLog("surface=main:" + next);
            }

            if (_view == null)
            {
                _activeSurface = (surface ?? "model").Trim().ToLowerInvariant() == "report" ? "report" : "model";
                return;
            }

            if (_view.Dispatcher.CheckAccess()) Apply();
            else _view.Dispatcher.InvokeAsync(Apply);
        }

        private PanelService() { }

        public void Register(UIControlledApplication application, string paneTitle)
        {
            if (_registered) return;
            _windowTitle = string.IsNullOrWhiteSpace(paneTitle) ? "MCP Agent Canvas" : paneTitle;
            _registered = true;
            WritePanelLog("registered_floating_window title=" + _windowTitle);
        }

        internal void CreateView()
        {
            if (_view != null) return;

            _view = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x14)) };
            _view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _view.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var chrome = new Grid
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1B, 0x22)),
                Height = 30,
            };
            chrome.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            chrome.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _title = new TextBlock
            {
                Text = _activeSurface == "report" ? "Agent Canvas · Report" : "Agent Canvas · Model",
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 10, 0),
            };
            Grid.SetColumn(_title, 0);
            chrome.Children.Add(_title);

            var tools = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };

            var pinBtn = new System.Windows.Controls.Primitives.ToggleButton
            {
                Content = "📌 Pin on Top",
                FontSize = 11,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 6, 0),
                Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x34)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Keep Agent Canvas above all windows (even outside Revit).",
            };
            pinBtn.Checked += (_, __) => { if (_window != null) _window.Topmost = true; };
            pinBtn.Unchecked += (_, __) => { if (_window != null) _window.Topmost = false; };
            tools.Children.Add(pinBtn);

            var reloadBtn = new Button
            {
                Content = "⟳ Reload",
                FontSize = 11,
                Padding = new Thickness(8, 2, 8, 2),
                Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x34)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Reload panel-view/index.html from disk.",
            };
            reloadBtn.Click += (_, __) => ReloadWebView();
            tools.Children.Add(reloadBtn);

            Grid.SetColumn(tools, 1);
            chrome.Children.Add(tools);

            Grid.SetRow(chrome, 0);
            _view.Children.Add(chrome);

            _content = new Grid();
            Grid.SetRow(_content, 1);
            _view.Children.Add(_content);

            EnsureWebView();
            _content.Children.Add(_webViewHost);
        }

        private Window EnsureWindow(UIApplication uiApp)
        {
            if (_window != null) return _window;

            CreateView();

            Rect workArea = SystemParameters.WorkArea;
            double width = Math.Max(720, Math.Min(1280, workArea.Width * 0.80));
            double height = Math.Max(520, Math.Min(840, workArea.Height * 0.84));

            _window = new Window
            {
                Title = _windowTitle,
                Content = _view,
                Width = width,
                Height = height,
                MinWidth = 540,
                MinHeight = 420,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.CanResize,
                WindowStyle = WindowStyle.SingleBorderWindow,
                ShowInTaskbar = true,
                Background = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x14)),
            };

            IntPtr ownerHandle = ResolveRevitOwnerHandle(uiApp);
            if (ownerHandle != IntPtr.Zero)
            {
                try { new WindowInteropHelper(_window).Owner = ownerHandle; }
                catch (Exception ex) { WritePanelLog("set_owner_failed: " + ex.Message); }
            }

            _window.Closing += (_, args) =>
            {
                if (_shuttingDown) return;
                args.Cancel = true;
                _window.Hide();
            };

            WritePanelLog($"created_floating_window size={Math.Round(width)}x{Math.Round(height)}");
            return _window;
        }

        private static IntPtr ResolveRevitOwnerHandle(UIApplication uiApp)
        {
            try
            {
                if (uiApp != null && uiApp.MainWindowHandle != IntPtr.Zero)
                    return uiApp.MainWindowHandle;
            }
            catch { }

            try { return Process.GetCurrentProcess().MainWindowHandle; }
            catch { return IntPtr.Zero; }
        }

        public bool Toggle(UIApplication uiApp)
        {
            try
            {
                if (_window != null && _window.IsVisible)
                {
                    _window.Hide();
                    return false;
                }
                Show(uiApp);
                return true;
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                WritePanelLog("toggle_failed: " + ex);
                return false;
            }
        }

        public void Show(UIApplication uiApp)
        {
            try
            {
                void Open()
                {
                    Window win = EnsureWindow(uiApp);
                    if (!win.IsVisible) win.Show();
                    if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
                    win.Activate();
                }

                if (_window != null && !_window.Dispatcher.CheckAccess())
                    _window.Dispatcher.Invoke(Open);
                else if (Application.Current != null && !Application.Current.Dispatcher.CheckAccess())
                    Application.Current.Dispatcher.Invoke(Open);
                else
                    Open();
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                WritePanelLog("show_failed: " + ex);
            }
        }

        public void CloseForShutdown()
        {
            _shuttingDown = true;
            if (_window == null) return;
            try
            {
                void CloseWin()
                {
                    try { _window?.Close(); } catch { }
                    _window = null;
                }
                if (_window.Dispatcher.CheckAccess()) CloseWin();
                else _window.Dispatcher.Invoke(CloseWin);
            }
            catch { }
        }

        /// <summary>Re-load panel-view/index.html from disk (cache-bust for JS/CSS fixes).</summary>
        public void ReloadWebView()
        {
            WebView2 target = _webView;
            if (target == null || !_webViewStarted) return;

            void Reload()
            {
                try
                {
                    if (target.CoreWebView2 == null) return;
                    _jsReady = false;
                    target.CoreWebView2.Navigate("https://panel.local/index.html");
                    WritePanelLog("webview_reload host=panel.local");
                }
                catch (Exception ex)
                {
                    WritePanelLog("webview_reload_failed: " + ex.Message);
                }
            }

            if (target.Dispatcher.CheckAccess()) Reload();
            else target.Dispatcher.InvokeAsync(Reload);
        }

        private FrameworkElement EnsureWebView()
        {
            if (_webViewHost != null) return _webViewHost;

            _webViewHost = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x14)) };
            _webView = new WebView2();
            _webViewHost.Children.Add(_webView);
            _fallback = new TextBlock
            {
                Text = "Starting WebView…",
                Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xB0)),
                FontSize = 12,
                Margin = new Thickness(16),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
            _webViewHost.Children.Add(_fallback);
            _ = InitializeWebViewAsync();
            return _webViewHost;
        }

        private async Task InitializeWebViewAsync()
        {
            try
            {
                var env = await CreateEnvironmentAsync("WebView2UserData").ConfigureAwait(true);
                await ConfigureWebViewAsync(_webView, env, "https://panel.local/index.html").ConfigureAwait(true);
                PanelBridge.RegisterWebView(_webView);
                _webViewStarted = true;
                if (_fallback != null) _fallback.Visibility = Visibility.Collapsed;
                WritePanelLog("webview_ready host=panel.local folder=" + PanelFolder);
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                WritePanelLog("webview_init_failed: " + ex);
                if (_fallback != null)
                {
                    _fallback.Text = BuildRuntimeMissingMessage(ex);
                    _fallback.Visibility = Visibility.Visible;
                }
            }
        }

        private async Task<CoreWebView2Environment> CreateEnvironmentAsync(string folderName)
        {
            string assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? Path.GetTempPath();
            string userDataFolder = Path.Combine(assemblyDir, folderName);
            Directory.CreateDirectory(userDataFolder);
            Directory.CreateDirectory(PanelFolder);
            Directory.CreateDirectory(PanelTmpFolder);

            var options = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = "--disable-features=msSmartScreenProtection",
            };
            return await CoreWebView2Environment
                .CreateAsync(null, userDataFolder, options)
                .ConfigureAwait(true);
        }

        private async Task ConfigureWebViewAsync(WebView2 webView, CoreWebView2Environment environment, string url)
        {
            await webView.EnsureCoreWebView2Async(environment).ConfigureAwait(true);
            webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "panel.local", PanelFolder, CoreWebView2HostResourceAccessKind.Allow);
            webView.CoreWebView2.NavigationStarting += (_, args) =>
            {
                if (!IsAllowedNavigation(args.Uri)) args.Cancel = true;
            };
            webView.CoreWebView2.NewWindowRequested += (_, args) => args.Handled = true;
            webView.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
            webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            webView.CoreWebView2.Navigate(url);
        }

        private static string BuildRuntimeMissingMessage(Exception ex)
        {
            var builder = new StringBuilder();
            builder.AppendLine("Agent Canvas could not start WebView2.");
            builder.AppendLine();
            builder.AppendLine("Install the x64 Evergreen Runtime:");
            builder.AppendLine("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
            builder.AppendLine();
            builder.AppendLine("Details: " + ex.Message);
            return builder.ToString();
        }

        private static bool IsAllowedNavigation(string uri) =>
            uri != null && uri.StartsWith("https://panel.local/", StringComparison.OrdinalIgnoreCase);

        internal void WritePanelLog(string message)
        {
            try
            {
                string assemblyDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                string logs = Path.Combine(assemblyDir ?? Path.GetTempPath(), "Logs");
                Directory.CreateDirectory(logs);
                File.AppendAllText(
                    Path.Combine(logs, $"panel-{DateTime.Now:yyyyMMdd}.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch { }
        }
    }
}

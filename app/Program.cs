using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace EvaMagiWallpaper;

internal static class Program
{
    private const string MutexName = "Global\\EvaMagiWallpaper_SingleInstance";

    [STAThread]
    private static void Main(string[] args)
    {
        // Silent watchdog mode: waits for main wallpaper PID to exit (even on hard kill/crash)
        // and restores the user's original Windows desktop wallpaper so it never stays black.
        if (args.Length >= 2 && args[0].Equals("--watch-pid", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[1], out int parentPid))
        {
            try
            {
                using var parent = Process.GetProcessById(parentPid);
                parent.WaitForExit();
            }
            catch { }
            Thread.Sleep(250);
            Win32Wallpaper.RefreshDesktop();
            return;
        }

        if (args.Any(a => a.Equals("--restore-desktop", StringComparison.OrdinalIgnoreCase)))
        {
            Win32Wallpaper.RefreshDesktop();
            return;
        }

        bool previewOnly = args.Any(a => a.Equals("--preview", StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(true, MutexName, out bool isNew);
        if (!isNew && !previewOnly)
        {
            MessageBox.Show(
                "MAGI Wallpaper уже запущен (смотрите иконку в системном трее).",
                "MAGI // Neural Quota",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        if (!previewOnly)
        {
            try
            {
                string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--watch-pid {Environment.ProcessId}",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch { }
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new WallpaperForm(previewOnly));
    }
}

internal sealed class WallpaperForm : Form
{
    private const string StartupRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupValueName = "EvaMagiWallpaper";

    private readonly string _rootDir;
    private readonly string _webIndexPath;
    private readonly string _limitsPath;
    private readonly string _configPath;
    private readonly string _pythonScriptPath;

    private WebView2 _webView = null!;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly System.Windows.Forms.Timer _mediaTimer;
    private readonly System.Windows.Forms.Timer _debounceTimer;
    private FileSystemWatcher? _watcher;
    private SettingsForm? _settingsForm;
    private DesktopClickHook? _desktopClickHook;

    private ToolStripMenuItem _miPreview = null!;
    private ToolStripMenuItem _miStartup = null!;

    private bool _webReady;
    private bool _isPreviewMode;
    private bool _isExiting;
    private bool _mediaBusy;
    private bool _checkBusy;

    public WallpaperForm(bool startInPreview)
    {
        _isPreviewMode = startInPreview;
        _rootDir = ResolveProjectRoot();
        _webIndexPath = Path.Combine(_rootDir, "web", "index.html");
        _limitsPath = Path.Combine(_rootDir, "limits.json");
        _configPath = Path.Combine(_rootDir, "config.json");
        _pythonScriptPath = Path.Combine(_rootDir, "scripts", "update_limits.py");

        Text = "MAGI // Neural Quota Wallpaper";
        BackColor = Color.FromArgb(7, 2, 3);
        ShowInTaskbar = _isPreviewMode;
        FormBorderStyle = _isPreviewMode ? FormBorderStyle.Sizable : FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;

        var screen = Screen.PrimaryScreen!.Bounds;
        if (_isPreviewMode)
        {
            Size = new Size(1280, 720);
            Location = new Point((screen.Width - 1280) / 2, (screen.Height - 720) / 2);
        }
        else
        {
            Bounds = screen;
        }

        _webView = CreateWebViewControl();
        Controls.Add(_webView);

        _trayIcon = new NotifyIcon
        {
            Icon = CreateMagiIcon(),
            Text = "MAGI // Neural Quota Wallpaper (двойной клик — настройки)",
            Visible = true,
            ContextMenuStrip = BuildTrayMenu()
        };
        _trayIcon.DoubleClick += (_, _) => OpenSettings();

        _debounceTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            PushLimitsToWeb();
        };

        _pollTimer = new System.Windows.Forms.Timer { Interval = 120_000 };
        _pollTimer.Tick += async (_, _) => await RunPythonCollectorAsync();

        _mediaTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _mediaTimer.Tick += async (_, _) => await PollMediaAsync();

        Load += WallpaperForm_Load;
        FormClosing += WallpaperForm_FormClosing;
    }

    private static string ResolveProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "web", "index.html")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return AppContext.BaseDirectory;
    }

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();

        menu.Items.Add(new ToolStripMenuItem("MAGI // NEURAL QUOTA") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("Настройки...", null, (_, _) => OpenSettings());
        menu.Items.Add("Проверить лимиты (анимация MAGI)", null, async (_, _) => await RunMagiCheckWithAnimationAsync());
        menu.Items.Add("Тест всплывающего окна", null, (_, _) => TriggerPopup(null));
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("Открыть limits.json", null, (_, _) => OpenFileInShell(_limitsPath));
        menu.Items.Add("Открыть config.json", null, (_, _) => OpenFileInShell(_configPath));
        menu.Items.Add(new ToolStripSeparator());

        _miPreview = new ToolStripMenuItem("Режим окна (предпросмотр)", null, (_, _) => TogglePreviewMode())
        {
            Checked = _isPreviewMode
        };
        _miStartup = new ToolStripMenuItem("Автозапуск с Windows", null, (_, _) => ToggleStartup())
        {
            Checked = IsStartupEnabled()
        };
        menu.Items.Add(_miPreview);
        menu.Items.Add(_miStartup);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("Выход", null, (_, _) => ExitApp());
        return menu;
    }

    private void OpenSettings()
    {
        if (_settingsForm != null && !_settingsForm.IsDisposed)
        {
            _settingsForm.BringToFront();
            _settingsForm.Activate();
            return;
        }

        _settingsForm = new SettingsForm(
            _configPath,
            PushUiSettingsToWeb,
            () => _ = RunMagiCheckWithAnimationAsync(),
            TriggerPopup,
            TriggerTestRefill);
        _settingsForm.Show();
    }

    private async void WallpaperForm_Load(object? sender, EventArgs e)
    {
        if (!_isPreviewMode)
            ApplyDesktopAttachment();

        // Install lightweight desktop click hook so clicking center "MAGI" directly on desktop triggers live check
        _desktopClickHook = new DesktopClickHook(() =>
        {
            if (!_isPreviewMode && !IsDisposed)
                BeginInvoke(() => _ = RunMagiCheckWithAnimationAsync());
        });

        await InitializeWebViewAsync();
        SetupLimitsWatcher();

        _mediaTimer.Start();
        await RunPythonCollectorAsync();
        _pollTimer.Start();
    }

    private void ApplyDesktopAttachment()
    {
        var screen = Screen.PrimaryScreen!.Bounds;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        Bounds = screen;
        Win32Wallpaper.AttachToDesktop(Handle, screen);
        PushHostInfoToWeb();
    }

    private static WebView2 CreateWebViewControl() =>
        new()
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(7, 2, 3)
        };

    private async void TogglePreviewMode()
    {
        _isPreviewMode = !_isPreviewMode;
        _miPreview.Checked = _isPreviewMode;

        // Dispose WebView2 BEFORE changing FormBorderStyle/ShowInTaskbar
        // because WinForms recreates the Form HWND, which invalidates CoreWebView2Controller.
        _webReady = false;
        Controls.Remove(_webView);
        _webView.Dispose();

        if (_isPreviewMode)
        {
            Win32Wallpaper.DetachFromDesktop(Handle);
            Win32Wallpaper.RefreshDesktop();
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = true;
            var screen = Screen.PrimaryScreen!.Bounds;
            Size = new Size(1280, 720);
            Location = new Point((screen.Width - 1280) / 2, (screen.Height - 720) / 2);
            TopMost = false;
            Activate();
        }
        else
        {
            ApplyDesktopAttachment();
        }

        _webView = CreateWebViewControl();
        Controls.Add(_webView);
        await InitializeWebViewAsync();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "EvaMagiWallpaper",
                "WebView2");

            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await _webView.EnsureCoreWebView2Async(env);

            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = _isPreviewMode;
            _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _webView.CoreWebView2.Settings.IsZoomControlEnabled = false;

            _webView.CoreWebView2.WebMessageReceived += (_, ev) =>
            {
                try
                {
                    var node = JsonNode.Parse(ev.WebMessageAsJson) as JsonObject;
                    string? type = node?["type"]?.GetValue<string>();
                    if (type == "magi_rect" && _desktopClickHook != null)
                    {
                        int l = node!["left"]?.GetValue<int>() ?? 0;
                        int t = node["top"]?.GetValue<int>() ?? 0;
                        int r = node["right"]?.GetValue<int>() ?? 0;
                        int b = node["bottom"]?.GetValue<int>() ?? 0;
                        if (r > l && b > t)
                            _desktopClickHook.SetHitRect(Rectangle.FromLTRB(l, t, r, b));
                    }
                    else if (type == "magi_check_request")
                    {
                        _ = RunMagiCheckWithAnimationAsync(alreadyStartedInWeb: true);
                    }
                }
                catch { }
            };

            _webView.NavigationCompleted += (_, args) =>
            {
                if (args.IsSuccess)
                {
                    _webReady = true;
                    PushHostInfoToWeb();
                    PushLimitsToWeb();
                }
            };

            if (File.Exists(_webIndexPath))
                _webView.Source = new Uri(_webIndexPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Ошибка инициализации WebView2: {ex.Message}", "MAGI Wallpaper", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool CanPostToWeb() =>
        !IsDisposed && _webReady && _webView != null && !_webView.IsDisposed && _webView.CoreWebView2 != null;

    private void PushHostInfoToWeb()
    {
        if (!CanPostToWeb()) return;
        int tbHeight = 0;
        if (!_isPreviewMode && Screen.PrimaryScreen != null)
        {
            tbHeight = Math.Max(0, Screen.PrimaryScreen.Bounds.Height - Screen.PrimaryScreen.WorkingArea.Height);
        }
        var msg = new JsonObject
        {
            ["type"] = "host",
            ["taskbarHeight"] = tbHeight
        };
        _webView.CoreWebView2.PostWebMessageAsJson(msg.ToJsonString());
    }

    private void PushUiSettingsToWeb(JsonObject uiPayload)
    {
        if (!CanPostToWeb()) return;
        var msg = new JsonObject
        {
            ["type"] = "ui",
            ["payload"] = uiPayload
        };
        _webView.CoreWebView2.PostWebMessageAsJson(msg.ToJsonString());
    }

    private void TriggerPopup(string? kind)
    {
        if (!CanPostToWeb()) return;
        var msg = new JsonObject
        {
            ["type"] = "test_popup",
            ["kind"] = kind
        };
        _webView.CoreWebView2.PostWebMessageAsJson(msg.ToJsonString());
    }

    private void TriggerTestRefill(string? nodeKey)
    {
        if (!CanPostToWeb()) return;
        var msg = new JsonObject
        {
            ["type"] = "test_refill",
            ["node"] = nodeKey ?? "gemini"
        };
        _webView.CoreWebView2.PostWebMessageAsJson(msg.ToJsonString());
    }

    private async Task RunMagiCheckWithAnimationAsync(bool alreadyStartedInWeb = false)
    {
        if (_checkBusy) return;
        _checkBusy = true;
        try
        {
            if (!alreadyStartedInWeb && CanPostToWeb())
            {
                _webView.CoreWebView2.PostWebMessageAsJson(new JsonObject { ["type"] = "magi_check_start" }.ToJsonString());
            }

            await RunPythonCollectorCoreAsync();

            if (!IsDisposed && CanPostToWeb())
            {
                JsonNode? payload = null;
                if (File.Exists(_limitsPath))
                {
                    try { payload = JsonNode.Parse(File.ReadAllText(_limitsPath, Encoding.UTF8)); } catch { }
                }
                var doneMsg = new JsonObject { ["type"] = "magi_check_done" };
                if (payload != null) doneMsg["payload"] = payload;
                _webView.CoreWebView2.PostWebMessageAsJson(doneMsg.ToJsonString());
            }
        }
        finally
        {
            _checkBusy = false;
        }
    }

    private async Task PollMediaAsync()
    {
        if (_mediaBusy || !CanPostToWeb()) return;
        _mediaBusy = true;
        try
        {
            var snap = await MediaTracker.GetCurrentAsync();
            var msg = new JsonObject
            {
                ["type"] = "media",
                ["payload"] = new JsonObject
                {
                    ["title"] = snap.Title,
                    ["artist"] = snap.Artist,
                    ["playing"] = snap.Playing,
                    ["position"] = snap.Position,
                    ["duration"] = snap.Duration
                }
            };
            if (CanPostToWeb())
                _webView.CoreWebView2.PostWebMessageAsJson(msg.ToJsonString());
        }
        catch { }
        finally { _mediaBusy = false; }
    }

    private void SetupLimitsWatcher()
    {
        if (!Directory.Exists(_rootDir)) return;
        _watcher = new FileSystemWatcher(_rootDir, "limits.json")
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };
        FileSystemEventHandler onChanged = (_, _) =>
        {
            if (IsDisposed) return;
            BeginInvoke(() => { _debounceTimer.Stop(); _debounceTimer.Start(); });
        };
        _watcher.Changed += onChanged;
        _watcher.Created += onChanged;
        _watcher.Renamed += (_, _) => onChanged(this, new FileSystemEventArgs(WatcherChangeTypes.Changed, _rootDir, "limits.json"));
    }

    private void PushLimitsToWeb()
    {
        if (!CanPostToWeb() || !File.Exists(_limitsPath)) return;
        try
        {
            var payload = JsonNode.Parse(File.ReadAllText(_limitsPath, Encoding.UTF8));
            if (payload == null) return;
            var envelope = new JsonObject { ["type"] = "limits", ["payload"] = payload };
            _webView.CoreWebView2.PostWebMessageAsJson(envelope.ToJsonString());

            int pollSec = payload["poll_interval_seconds"]?.GetValue<int>() ?? 120;
            _pollTimer.Interval = Math.Max(15, pollSec) * 1000;
        }
        catch { }
    }

    private async Task RunPythonCollectorCoreAsync()
    {
        if (!File.Exists(_pythonScriptPath)) return;
        await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "python",
                    Arguments = $"\"{_pythonScriptPath}\"",
                    WorkingDirectory = _rootDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(45_000);
            }
            catch { }
        });
    }

    private async Task RunPythonCollectorAsync()
    {
        await RunPythonCollectorCoreAsync();
        if (!IsDisposed) BeginInvoke(PushLimitsToWeb);
    }

    private static void OpenFileInShell(string path)
    {
        if (!File.Exists(path)) return;
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRegKey, false);
        return key?.GetValue(StartupValueName) != null;
    }

    private void ToggleStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupRegKey, true);
        if (key == null) return;
        if (IsStartupEnabled())
        {
            key.DeleteValue(StartupValueName, false);
            _miStartup.Checked = false;
        }
        else
        {
            string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
            key.SetValue(StartupValueName, $"\"{exePath}\"");
            _miStartup.Checked = true;
        }
    }

    private void ExitApp()
    {
        _isExiting = true;
        _trayIcon.Visible = false;
        _watcher?.Dispose();
        _desktopClickHook?.Dispose();
        _pollTimer.Stop();
        _mediaTimer.Stop();
        _settingsForm?.Close();
        if (!_isPreviewMode)
        {
            Win32Wallpaper.DetachFromDesktop(Handle);
            Win32Wallpaper.RefreshDesktop();
        }
        Close();
        Application.Exit();
    }

    private void WallpaperForm_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_isExiting && _isPreviewMode && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            TogglePreviewMode();
            return;
        }
        _trayIcon.Visible = false;
        _watcher?.Dispose();
        _desktopClickHook?.Dispose();
        if (!_isPreviewMode)
        {
            Win32Wallpaper.DetachFromDesktop(Handle);
            Win32Wallpaper.RefreshDesktop();
        }
    }

    private static Icon CreateMagiIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(18, 4, 5));
            var pts = new PointF[6];
            for (int i = 0; i < 6; i++)
            {
                double a = i * Math.PI / 3.0;
                pts[i] = new PointF(16f + 13f * (float)Math.Cos(a), 16f + 13f * (float)Math.Sin(a));
            }
            using var fill = new SolidBrush(Color.FromArgb(40, 240, 135, 36));
            using var pen = new Pen(Color.FromArgb(240, 135, 36), 2.2f);
            g.FillPolygon(fill, pts);
            g.DrawPolygon(pen, pts);
            using var dot = new SolidBrush(Color.FromArgb(8, 156, 240));
            g.FillRectangle(dot, 13, 13, 6, 6);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}

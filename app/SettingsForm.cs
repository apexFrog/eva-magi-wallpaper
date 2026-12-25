using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EvaMagiWallpaper;

internal sealed class SettingsForm : Form
{
    private static readonly Color BgDark = Color.FromArgb(14, 5, 6);
    private static readonly Color BgPanel = Color.FromArgb(24, 9, 10);
    private static readonly Color AccentAmber = Color.FromArgb(240, 135, 36);
    private static readonly Color TextMain = Color.FromArgb(244, 232, 220);
    private static readonly Color TextMuted = Color.FromArgb(176, 152, 138);

    private readonly string _configPath;
    private readonly Action<JsonObject> _onApplyUi;
    private readonly Action _onRefreshLimits;
    private readonly Action<string?> _onTestPopup;
    private readonly Action<string?> _onTestRefill;

    // Appearance controls
    private ComboBox _cbTheme = null!;
    private ComboBox _cbMagiPreset = null!;
    private TrackBar _trMagiScale = null!;
    private Label _lblMagiScale = null!;
    private CheckBox _chkFx = null!;
    private CheckBox _chkStripes = null!;
    private NumericUpDown _numTaskbar = null!;
    private CheckBox _chkKanji = null!;
    private TrackBar _trKanjiOp = null!;
    private Label _lblKanjiOp = null!;
    private CheckBox _chkHex = null!;
    private TrackBar _trHexOp = null!;
    private Label _lblHexOp = null!;
    private TrackBar _trHexDens = null!;
    private Label _lblHexDens = null!;

    // Popups controls
    private CheckBox _chkPopEnabled = null!;
    private NumericUpDown _numPopInterval = null!;
    private NumericUpDown _numPopDuration = null!;
    private TrackBar _trPopScale = null!;
    private Label _lblPopScale = null!;
    private CheckBox _chkPopTimer = null!;
    private CheckBox _chkPopNowPlaying = null!;
    private CheckBox _chkPopTelemetry = null!;
    private CheckBox _chkPopCaptions = null!;
    private CheckBox _chkPopPhase = null!;
    private CheckBox _chkPopAtField = null!;
    private CheckBox _chkPopOffset = null!;
    private CheckBox _chkPopTable = null!;

    // Providers controls
    private NumericUpDown _numPollSec = null!;
    private ComboBox _cbHeadlinePriority = null!;
    private readonly Dictionary<string, (TextBox Name, ComboBox Source, NumericUpDown Pri, NumericUpDown Sec, string[] Keys)> _provUi = new();
    private bool _syncingPreset;

    public SettingsForm(
        string configPath,
        Action<JsonObject> onApplyUi,
        Action onRefreshLimits,
        Action<string?> onTestPopup,
        Action<string?> onTestRefill)
    {
        _configPath = configPath;
        _onApplyUi = onApplyUi;
        _onRefreshLimits = onRefreshLimits;
        _onTestPopup = onTestPopup;
        _onTestRefill = onTestRefill;

        Text = "MAGI // Настройки обоев";
        Size = new Size(680, 620);
        MinimumSize = new Size(640, 580);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        BackColor = BgDark;
        ForeColor = TextMain;
        Font = new Font("Segoe UI", 9.5f);

        BuildLayout();
        LoadFromConfig();
    }

    private void BuildLayout()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = BgPanel, Padding = new Padding(16, 10, 16, 8) };
        header.Controls.Add(new Label
        {
            Text = "NERV MAGI-01  //  КОНФИГУРАЦИЯ ОБОЕВ",
            Dock = DockStyle.Fill,
            ForeColor = AccentAmber,
            Font = new Font("Consolas", 11.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        });

        var tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 6) };
        tabs.TabPages.Add(BuildAppearanceTab());
        tabs.TabPages.Add(BuildPopupsTab());
        tabs.TabPages.Add(BuildProvidersTab());

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = BgPanel,
            Padding = new Padding(12, 9, 12, 9)
        };

        var btnSave = MakeButton("Сохранить и закрыть", true);
        btnSave.Click += (_, _) => { SaveAndApply(true); Close(); };

        var btnApply = MakeButton("Применить", false);
        btnApply.Click += (_, _) => SaveAndApply(false);

        var btnCancel = MakeButton("Отмена", false);
        btnCancel.Click += (_, _) => Close();

        footer.Controls.Add(btnSave);
        footer.Controls.Add(btnApply);
        footer.Controls.Add(btnCancel);

        Controls.Add(tabs);
        Controls.Add(header);
        Controls.Add(footer);
    }

    private TabPage BuildAppearanceTab()
    {
        var page = new TabPage("Внешний вид") { BackColor = BgDark, ForeColor = TextMain, Padding = new Padding(16) };
        int y = 14;

        AddLabel(page, "Тема оформления:", 16, y + 3);
        _cbTheme = new ComboBox { Left = 220, Top = y, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = BgPanel, ForeColor = TextMain };
        _cbTheme.Items.AddRange(new object[] { "NERV Original", "Modern Minimal" });
        page.Controls.Add(_cbTheme);
        y += 38;

        AddLabel(page, "Размер панели лимитов (MAGI):", 16, y + 3, AccentAmber);
        _cbMagiPreset = new ComboBox { Left = 220, Top = y, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = BgPanel, ForeColor = TextMain };
        _cbMagiPreset.Items.AddRange(new object[] { "Полный экран (100%)", "Стандартный (92%)", "Средний (80%)", "Компактный (70%)", "Мини (60%)", "Свой масштаб" });
        _cbMagiPreset.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingPreset) return;
            int? val = _cbMagiPreset.SelectedIndex switch { 0 => 100, 1 => 92, 2 => 80, 3 => 70, 4 => 60, _ => null };
            if (val.HasValue) SetSlider(_trMagiScale, _lblMagiScale, val.Value);
        };
        page.Controls.Add(_cbMagiPreset);
        y += 34;

        (_trMagiScale, _lblMagiScale) = AddSlider(page, "Точный масштаб MAGI:", 36, y, 55, 100, 92);
        _trMagiScale.ValueChanged += (_, _) =>
        {
            _syncingPreset = true;
            _cbMagiPreset.SelectedIndex = _trMagiScale.Value switch { 100 => 0, 92 => 1, 80 => 2, 70 => 3, 60 => 4, _ => 5 };
            _syncingPreset = false;
        };
        y += 40;

        _chkFx = AddCheck(page, "Эффекты CRT (сканлайны и свечение)", 16, y); y += 28;
        _chkStripes = AddCheck(page, "Полосы предупреждения сверху и снизу", 16, y); y += 30;

        AddLabel(page, "Отступ нижней полосы от низа (px, -1 = авто панель задач):", 36, y + 3, TextMuted);
        _numTaskbar = MakeNum(425, y, -1, 140, -1);
        page.Controls.Add(_numTaskbar);
        y += 36;

        _chkKanji = AddCheck(page, "Вертикальные японские надписи слева и справа (EVA)", 16, y); y += 28;
        (_trKanjiOp, _lblKanjiOp) = AddSlider(page, "Прозрачность надписей:", 36, y, 10, 100, 55); y += 38;

        _chkHex = AddCheck(page, "Активные соты EVA на фоне за рамкой MAGI (выкл. по умолчанию)", 16, y); y += 28;
        (_trHexOp, _lblHexOp) = AddSlider(page, "Яркость сот:", 36, y, 10, 100, 55); y += 36;
        (_trHexDens, _lblHexDens) = AddSlider(page, "Плотность активных сот:", 36, y, 10, 90, 45);

        return page;
    }

    private TabPage BuildPopupsTab()
    {
        var page = new TabPage("Всплывающие окна") { BackColor = BgDark, ForeColor = TextMain, Padding = new Padding(16) };
        int y = 12;

        _chkPopEnabled = AddCheck(page, "Включить всплывающие окна NERV / ff.bio (без перекрытия лимитов)", 16, y); y += 32;

        AddLabel(page, "Интервал (сек):", 16, y + 3);
        _numPopInterval = MakeNum(135, y, 8, 300, 22);
        page.Controls.Add(_numPopInterval);

        AddLabel(page, "Показ (сек):", 240, y + 3);
        _numPopDuration = MakeNum(335, y, 3, 30, 8);
        page.Controls.Add(_numPopDuration);
        y += 36;

        (_trPopScale, _lblPopScale) = AddSlider(page, "Размер всплывающих окон:", 16, y, 50, 130, 82); y += 42;

        AddLabel(page, "Включённые виджеты EVA и ff.bio/ui/evangelion:", 16, y, AccentAmber); y += 24;

        // Two clean columns of checkboxes
        _chkPopTimer = AddCheck(page, "Таймер трека / сброса (7-seg)", 20, y);
        _chkPopPhase = AddCheck(page, "Phase Harmonics (осциллограф)", 320, y); y += 28;

        _chkPopNowPlaying = AddCheck(page, "Текущий трек (NOW PLAYING)", 20, y);
        _chkPopAtField = AddCheck(page, "A.T. Field Radar (радар)", 320, y); y += 28;

        _chkPopTelemetry = AddCheck(page, "Level Bars (уровни квот)", 20, y);
        _chkPopOffset = AddCheck(page, "Offset Strips (полосы статуса)", 320, y); y += 28;

        _chkPopCaptions = AddCheck(page, "NERV Alert (японские баннеры)", 20, y);
        _chkPopTable = AddCheck(page, "Tactical Quota (таблица узлов)", 320, y); y += 38;

        AddLabel(page, "Тест окон прямо сейчас (случайные свободные места):", 16, y, TextMuted); y += 24;
        var row = new FlowLayoutPanel { Left = 12, Top = y, Width = 620, Height = 82, BackColor = BgDark };
        (string lbl, string kind)[] tests =
        {
            ("Таймер", "timer"), ("Трек", "now_playing"), ("Level Bars", "telemetry"), ("NERV Alert", "caption"),
            ("Phase Scope", "phase_scope"), ("A.T. Field", "at_field"), ("Offset Strips", "offset_strips"), ("Tactical Table", "tactical_table")
        };
        foreach (var (lbl, kind) in tests)
        {
            var b = MakeButton(lbl, false);
            b.Click += (_, _) => _onTestPopup(kind);
            row.Controls.Add(b);
        }
        page.Controls.Add(row);

        return page;
    }

    private TabPage BuildProvidersTab()
    {
        var page = new TabPage("Узлы MAGI и лимиты") { BackColor = BgDark, ForeColor = TextMain, Padding = new Padding(16) };
        int y = 14;

        AddLabel(page, "Автообновление лимитов (сек):", 16, y + 3);
        _numPollSec = MakeNum(235, y, 30, 1800, 120);
        page.Controls.Add(_numPollSec);

        var btnRefresh = MakeButton("Проверить MAGI", false);
        btnRefresh.Left = 330;
        btnRefresh.Top = y - 2;
        btnRefresh.Click += (_, _) => _onRefreshLimits();
        page.Controls.Add(btnRefresh);

        var btnTestRefill = MakeButton("Тест: 100%", false);
        btnTestRefill.Left = 485;
        btnTestRefill.Top = y - 2;
        btnTestRefill.Click += (_, _) => _onTestRefill("gemini");
        page.Controls.Add(btnTestRefill);
        y += 42;

        AddLabel(page, "Приоритет главного % и заливки:", 16, y + 3, AccentAmber);
        _cbHeadlinePriority = new ComboBox { Left = 245, Top = y, Width = 240, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = BgPanel, ForeColor = TextMain };
        _cbHeadlinePriority.Items.AddRange(new object[]
        {
            "Минимум (наименьший лимит)",
            "5-часовой лимит (5H)",
            "Недельный / месячный (WK / MO)"
        });
        page.Controls.Add(_cbHeadlinePriority);
        y += 42;

        AddLabel(page, "Узел", 16, y, AccentAmber);
        AddLabel(page, "Название на обоях", 82, y, AccentAmber);
        AddLabel(page, "Источник лимитов", 245, y, AccentAmber);
        AddLabel(page, "5H %", 455, y, AccentAmber);
        AddLabel(page, "WK %", 542, y, AccentAmber);
        y += 28;

        (string pid, string label, string[] keys, string[] titles)[] rows =
        {
            ("codex", "Сверху",
                new[] { "codex_cli", "antigravity_3p", "auto", "manual" },
                new[] { "Codex CLI (~/.codex)", "Antigravity (Claude/GPT)", "Авто (Codex → AGY)", "Вручную (% справа)" }),
            ("claude", "Слева",
                new[] { "antigravity_3p", "claude_app", "auto", "manual" },
                new[] { "Antigravity (Claude/GPT)", "Приложение Claude / CLI", "Авто (Claude → AGY)", "Вручную (% справа)" }),
            ("gemini", "Справа",
                new[] { "antigravity_gemini", "auto", "manual" },
                new[] { "Antigravity (Gemini)", "Авто (AGY Gemini)", "Вручную (% справа)" })
        };

        foreach (var (pid, label, keys, titles) in rows)
        {
            AddLabel(page, label, 16, y + 4, TextMuted);
            var tb = new TextBox { Left = 82, Top = y, Width = 152, BackColor = BgPanel, ForeColor = TextMain, BorderStyle = BorderStyle.FixedSingle };
            var cb = new ComboBox { Left = 245, Top = y, Width = 198, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = BgPanel, ForeColor = TextMain };
            cb.Items.AddRange(titles);
            var n1 = MakeNum(455, y, 0, 100, 100);
            var n2 = MakeNum(542, y, 0, 100, 100);
            page.Controls.AddRange(new Control[] { tb, cb, n1, n2 });
            _provUi[pid] = (tb, cb, n1, n2, keys);
            y += 42;
        }

        AddLabel(page,
            "• Antigravity: официальный CLI (agy -p \"/usage\") — живые лимиты Gemini и Claude/GPT.\n" +
            "• Приложение Claude / CLI: читает локальные логи Claude Code (~/.claude) или кэш приложения Claude.\n" +
            "• Codex CLI: читает лимиты из ~/.codex/sessions.  • Вручную: использует 5H % и WK % из таблицы выше.",
            16, y + 10, TextMuted, 610, 62);
        return page;
    }

    private void LoadFromConfig()
    {
        if (!File.Exists(_configPath)) return;
        var root = JsonNode.Parse(File.ReadAllText(_configPath, Encoding.UTF8)) as JsonObject;
        if (root == null) return;

        _cbTheme.SelectedIndex = (root["theme"]?.GetValue<string>() == "modern") ? 1 : 0;
        int magiPct = (int)Math.Round((root["magi_scale"]?.GetValue<double>() ?? 0.92) * 100);
        SetSlider(_trMagiScale, _lblMagiScale, magiPct);
        _chkFx.Checked = root["fx_enabled"]?.GetValue<bool>() ?? true;
        _chkStripes.Checked = root["hazard_stripes"]?.GetValue<bool>() ?? true;
        _numTaskbar.Value = ClampDec(root["taskbar_offset_px"]?.GetValue<int>() ?? -1, _numTaskbar);
        _chkKanji.Checked = root["vertical_kanji"]?.GetValue<bool>() ?? true;
        SetSlider(_trKanjiOp, _lblKanjiOp, (int)Math.Round((root["vertical_kanji_opacity"]?.GetValue<double>() ?? 0.55) * 100));
        _chkHex.Checked = root["hex_background"]?.GetValue<bool>() ?? false;
        SetSlider(_trHexOp, _lblHexOp, (int)Math.Round((root["hex_opacity"]?.GetValue<double>() ?? 0.55) * 100));
        SetSlider(_trHexDens, _lblHexDens, (int)Math.Round((root["hex_density"]?.GetValue<double>() ?? 0.45) * 100));

        var pop = root["popups"] as JsonObject;
        _chkPopEnabled.Checked = pop?["enabled"]?.GetValue<bool>() ?? true;
        _numPopInterval.Value = ClampDec(pop?["interval_seconds"]?.GetValue<int>() ?? 22, _numPopInterval);
        _numPopDuration.Value = ClampDec(pop?["duration_seconds"]?.GetValue<int>() ?? 8, _numPopDuration);
        SetSlider(_trPopScale, _lblPopScale, (int)Math.Round((pop?["scale"]?.GetValue<double>() ?? 0.82) * 100));
        _chkPopTimer.Checked = pop?["show_timer"]?.GetValue<bool>() ?? true;
        _chkPopNowPlaying.Checked = pop?["show_now_playing"]?.GetValue<bool>() ?? true;
        _chkPopTelemetry.Checked = pop?["show_telemetry"]?.GetValue<bool>() ?? true;
        _chkPopCaptions.Checked = pop?["show_captions"]?.GetValue<bool>() ?? true;
        _chkPopPhase.Checked = pop?["show_phase_scope"]?.GetValue<bool>() ?? true;
        _chkPopAtField.Checked = pop?["show_at_field"]?.GetValue<bool>() ?? true;
        _chkPopOffset.Checked = pop?["show_offset_strips"]?.GetValue<bool>() ?? true;
        _chkPopTable.Checked = pop?["show_tactical_table"]?.GetValue<bool>() ?? true;

        _numPollSec.Value = ClampDec(root["poll_interval_seconds"]?.GetValue<int>() ?? 120, _numPollSec);
        string prio = root["headline_priority"]?.GetValue<string>() ?? "min";
        _cbHeadlinePriority.SelectedIndex = prio switch { "5h" => 1, "weekly" => 2, _ => 0 };
        var provs = root["providers"] as JsonObject;
        foreach (var (pid, ui) in _provUi)
        {
            var p = provs?[pid] as JsonObject;
            ui.Name.Text = p?["display_name"]?.GetValue<string>() ?? p?["node_id"]?.GetValue<string>() ?? pid.ToUpper();
            string src = p?["source"]?.GetValue<string>() ?? p?["mode"]?.GetValue<string>() ?? ui.Keys[0];
            int idx = Array.IndexOf(ui.Keys, src);
            ui.Source.SelectedIndex = idx >= 0 ? idx : 0;
            ui.Pri.Value = ClampDec(p?["primary"]?["remaining_pct"]?.GetValue<int>() ?? 100, ui.Pri);
            ui.Sec.Value = ClampDec(p?["secondary"]?["remaining_pct"]?.GetValue<int>() ?? 100, ui.Sec);
        }
    }

    private void SaveAndApply(bool triggerLimitsSync)
    {
        var root = File.Exists(_configPath)
            ? (JsonNode.Parse(File.ReadAllText(_configPath, Encoding.UTF8)) as JsonObject ?? new JsonObject())
            : new JsonObject();

        root["theme"] = _cbTheme.SelectedIndex == 1 ? "modern" : "nerv";
        root["magi_scale"] = Math.Round(_trMagiScale.Value / 100.0, 2);
        root["fx_enabled"] = _chkFx.Checked;
        root["hazard_stripes"] = _chkStripes.Checked;
        root["taskbar_offset_px"] = (int)_numTaskbar.Value;
        root["vertical_kanji"] = _chkKanji.Checked;
        root["vertical_kanji_opacity"] = Math.Round(_trKanjiOp.Value / 100.0, 2);
        root["hex_background"] = _chkHex.Checked;
        root["hex_opacity"] = Math.Round(_trHexOp.Value / 100.0, 2);
        root["hex_density"] = Math.Round(_trHexDens.Value / 100.0, 2);
        root["poll_interval_seconds"] = (int)_numPollSec.Value;
        root["headline_priority"] = _cbHeadlinePriority.SelectedIndex switch { 1 => "5h", 2 => "weekly", _ => "min" };

        var pop = new JsonObject
        {
            ["enabled"] = _chkPopEnabled.Checked,
            ["interval_seconds"] = (int)_numPopInterval.Value,
            ["duration_seconds"] = (int)_numPopDuration.Value,
            ["scale"] = Math.Round(_trPopScale.Value / 100.0, 2),
            ["show_timer"] = _chkPopTimer.Checked,
            ["show_now_playing"] = _chkPopNowPlaying.Checked,
            ["show_telemetry"] = _chkPopTelemetry.Checked,
            ["show_captions"] = _chkPopCaptions.Checked,
            ["show_phase_scope"] = _chkPopPhase.Checked,
            ["show_at_field"] = _chkPopAtField.Checked,
            ["show_offset_strips"] = _chkPopOffset.Checked,
            ["show_tactical_table"] = _chkPopTable.Checked
        };
        root["popups"] = pop;

        var provs = root["providers"] as JsonObject ?? new JsonObject();
        root["providers"] = provs;
        foreach (var (pid, ui) in _provUi)
        {
            var p = provs[pid] as JsonObject ?? new JsonObject();
            provs[pid] = p;
            p["display_name"] = ui.Name.Text.Trim();
            p["node_id"] = ui.Name.Text.Trim();
            string srcKey = ui.Source.SelectedIndex >= 0 && ui.Source.SelectedIndex < ui.Keys.Length
                ? ui.Keys[ui.Source.SelectedIndex]
                : ui.Keys[0];
            p["source"] = srcKey;
            p["mode"] = srcKey == "manual" ? "manual" : "auto";
            var pri = p["primary"] as JsonObject ?? new JsonObject();
            var sec = p["secondary"] as JsonObject ?? new JsonObject();
            p["primary"] = pri;
            p["secondary"] = sec;
            pri["remaining_pct"] = (int)ui.Pri.Value;
            sec["remaining_pct"] = (int)ui.Sec.Value;
        }

        File.WriteAllText(_configPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine, Encoding.UTF8);

        var uiPayload = new JsonObject
        {
            ["theme"] = root["theme"]!.DeepClone(),
            ["headline_priority"] = root["headline_priority"]!.DeepClone(),
            ["magi_scale"] = root["magi_scale"]!.DeepClone(),
            ["fx_enabled"] = root["fx_enabled"]!.DeepClone(),
            ["hazard_stripes"] = root["hazard_stripes"]!.DeepClone(),
            ["taskbar_offset_px"] = root["taskbar_offset_px"]!.DeepClone(),
            ["vertical_kanji"] = root["vertical_kanji"]!.DeepClone(),
            ["vertical_kanji_opacity"] = root["vertical_kanji_opacity"]!.DeepClone(),
            ["hex_background"] = root["hex_background"]!.DeepClone(),
            ["hex_opacity"] = root["hex_opacity"]!.DeepClone(),
            ["hex_density"] = root["hex_density"]!.DeepClone(),
            ["popups"] = pop.DeepClone()
        };
        _onApplyUi(uiPayload);
        if (triggerLimitsSync) _onRefreshLimits();
    }

    private static Label AddLabel(Control parent, string text, int x, int y, Color? color = null, int w = 0, int h = 22)
    {
        var l = new Label { Text = text, Left = x, Top = y, AutoSize = w == 0, ForeColor = color ?? TextMain };
        if (w > 0) { l.Width = w; l.Height = h; }
        parent.Controls.Add(l);
        return l;
    }

    private static CheckBox AddCheck(Control parent, string text, int x, int y)
    {
        var c = new CheckBox { Text = text, Left = x, Top = y, AutoSize = true, ForeColor = TextMain };
        parent.Controls.Add(c);
        return c;
    }

    private static (TrackBar, Label) AddSlider(Control parent, string text, int x, int y, int min, int max, int val)
    {
        AddLabel(parent, text, x, y + 4, TextMuted);
        var tb = new TrackBar { Left = x + 185, Top = y, Width = 240, Minimum = min, Maximum = max, Value = val, TickStyle = TickStyle.None, BackColor = BgDark };
        var lbl = AddLabel(parent, val + "%", x + 435, y + 4, AccentAmber);
        tb.ValueChanged += (_, _) => lbl.Text = tb.Value + "%";
        parent.Controls.Add(tb);
        return (tb, lbl);
    }

    private static void SetSlider(TrackBar tb, Label lbl, int val)
    {
        tb.Value = Math.Max(tb.Minimum, Math.Min(tb.Maximum, val));
        lbl.Text = tb.Value + "%";
    }

    private static NumericUpDown MakeNum(int x, int y, int min, int max, int val) =>
        new() { Left = x, Top = y, Width = 78, Minimum = min, Maximum = max, Value = val, BackColor = BgPanel, ForeColor = TextMain, BorderStyle = BorderStyle.FixedSingle };

    private static Button MakeButton(string text, bool primary) =>
        new()
        {
            Text = text,
            AutoSize = true,
            Padding = new Padding(9, 4, 9, 4),
            Margin = new Padding(5, 3, 0, 3),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? AccentAmber : BgDark,
            ForeColor = primary ? BgDark : TextMain,
            FlatAppearance = { BorderColor = AccentAmber, BorderSize = 1 }
        };

    private static decimal ClampDec(int v, NumericUpDown n) => Math.Max(n.Minimum, Math.Min(n.Maximum, v));
}

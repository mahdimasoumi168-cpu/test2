using System.Data;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace YarBotNobat;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args.Any(x => x.Equals("--background", StringComparison.OrdinalIgnoreCase))));
    }
}

internal sealed class ApplicantProfile
{
    public int Id { get; set; }
    public Dictionary<string, string> Values { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string DocumentPath { get; set; } = "";
    public string Get(string key) => Values.TryGetValue(key, out var value) ? value : "";
}

internal sealed record ChoiceOption(string Label, string Value)
{
    public override string ToString() => Label;
}

internal sealed record FieldDefinition(string Name, string Caption, bool Required = true, string Kind = "text", ChoiceOption[]? Options = null);

internal static class FormFields
{
    private static ChoiceOption[] Choices(params (string Label, string Value)[] items) =>
        items.Select(x => new ChoiceOption(x.Label, x.Value)).ToArray();

    public static readonly FieldDefinition[] All =
    [
        new("name", "نام"),
        new("surname", "تخلص"),
        new("fathers_name", "نام پدر"),
        new("grandfathers_name", "نام پدربزرگ"),
        new("mothers_name", "نام مادر"),
        new("date_of_birth", "تاریخ تولد (YYYY/MM/DD)"),
        new("gender", "جنسیت", true, "select", Choices(("مرد", "Male"), ("زن", "Female"))),
        new("occupation", "وظیفه", true, "select", Choices(("شغل آزاد", "self-employed"), ("کارگر ماهر", "skilledworker"), ("بیکار", "Unemployed"), ("دیگر", "other"))),
        new("religion", "دین"),
        new("country", "کشور محل تولد"),
        new("province", "ولایت محل تولد"),
        new("city", "شهر / ولسوالی محل تولد"),
        new("duration_of_residence_abroad", "مدت زندگی در خارج"),
        new("last_return_date_to_afghanistan", "تاریخ آخرین بازگشت (میلادی)", true, "date"),
        new("current_residenced", "سکونت فعلی"),
        new("Number_of_children", "تعداد اعضای فامیل", false, "number"),
        new("Ch_names", "نام اعضای فامیل", false, "multiline"),
        new("marital_status", "حالت مدنی", true, "select", Choices(("متأهل", "Married"), ("مجرد", "Unmarried"))),
        new("mother_tongue", "زبان مادری"),
        new("thumbprint", "قوم (فیلد thumbprint در فرم)"),
        new("phone_number", "شماره تماس"),
        new("email_address", "ایمیل", false, "email"),
        new("post_address", "آدرس پوستی"),
        new("team", "محل ثبت‌نام", true, "select", Choices(("زاهدان", "team2"), ("مشهد", "team3"))),
        new("team2_detail", "نوع سند برای زاهدان", false, "select", Choices(("سند خارجی", "foreign"), ("دیگر", "other"))),
        new("team3_detail", "نوع سند برای مشهد", false, "select", Choices(("سند خارجی", "foreign"), ("دیگر", "other"))),
        new("foreign_document_number", "شماره سند خارجی")
    ];
}

internal static class LocalStore
{
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YarBotNobat");
    private static readonly string DbPath = Path.Combine(Root, "yarbotnobat.db");

    public static void Initialize()
    {
        Directory.CreateDirectory(Root);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS applicants(id INTEGER PRIMARY KEY AUTOINCREMENT, payload BLOB NOT NULL, created_utc TEXT NOT NULL, updated_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS activity_log(id INTEGER PRIMARY KEY AUTOINCREMENT, level TEXT NOT NULL, message TEXT NOT NULL, created_utc TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
    }

    private static SqliteConnection Open()
    {
        var c = new SqliteConnection($"Data Source={DbPath};Cache=Shared");
        c.Open();
        return c;
    }

    private static byte[] Protect(string value) =>
        ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser);

    private static string Unprotect(byte[] value) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(value, null, DataProtectionScope.CurrentUser));

    public static void Save(ApplicantProfile p)
    {
        var payload = Protect(JsonSerializer.Serialize(new StoredProfile(p.Values, p.DocumentPath)));
        var now = DateTime.UtcNow.ToString("O");
        using var c = Open();
        using var cmd = c.CreateCommand();
        if (p.Id == 0)
        {
            cmd.CommandText = "INSERT INTO applicants(payload,created_utc,updated_utc) VALUES($p,$t,$t);";
            cmd.Parameters.Add("$p", SqliteType.Blob).Value = payload;
            cmd.Parameters.AddWithValue("$t", now);
            cmd.ExecuteNonQuery();
            using var idCmd = c.CreateCommand();
            idCmd.CommandText = "SELECT last_insert_rowid();";
            p.Id = Convert.ToInt32(idCmd.ExecuteScalar());
        }
        else
        {
            cmd.CommandText = "UPDATE applicants SET payload=$p,updated_utc=$t WHERE id=$id;";
            cmd.Parameters.Add("$p", SqliteType.Blob).Value = payload;
            cmd.Parameters.AddWithValue("$t", now);
            cmd.Parameters.AddWithValue("$id", p.Id);
            cmd.ExecuteNonQuery();
        }
    }

    public static List<ApplicantProfile> LoadAll()
    {
        var list = new List<ApplicantProfile>();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,payload FROM applicants ORDER BY id DESC;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            try
            {
                var stored = JsonSerializer.Deserialize<StoredProfile>(Unprotect((byte[])r["payload"]));
                if (stored == null) continue;
                list.Add(new ApplicantProfile
                {
                    Id = r.GetInt32(0),
                    Values = new Dictionary<string, string>(stored.Values, StringComparer.OrdinalIgnoreCase),
                    DocumentPath = stored.DocumentPath ?? ""
                });
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException)
            {
                // A profile encrypted by another Windows account cannot be opened here.
            }
        }
        return list;
    }

    public static ApplicantProfile? Load(int id) => LoadAll().FirstOrDefault(p => p.Id == id);

    public static void Delete(int id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM applicants WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public static void AddLog(string level, string message)
    {
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO activity_log(level,message,created_utc) VALUES($l,$m,$t);";
            cmd.Parameters.AddWithValue("$l", level);
            cmd.Parameters.AddWithValue("$m", message);
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        catch { }
    }

    public static DataTable RecentLogs()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT datetime(created_utc,'localtime') AS "زمان", level AS "سطح", message AS "رویداد"
            FROM activity_log ORDER BY id DESC LIMIT 150;
            """;
        using var r = cmd.ExecuteReader();
        var table = new DataTable();
        table.Load(r);
        return table;
    }

    private sealed record StoredProfile(Dictionary<string, string> Values, string? DocumentPath);
}

internal sealed class ProfileEditorForm : Form
{
    private readonly Dictionary<string, Control> fields = new(StringComparer.OrdinalIgnoreCase);
    private readonly ApplicantProfile profile;
    private readonly TextBox filePath = new() { ReadOnly = true, Dock = DockStyle.Fill };
    public ApplicantProfile Result => profile;

    public ProfileEditorForm(ApplicantProfile? source)
    {
        profile = source == null ? new ApplicantProfile() : new ApplicantProfile
        {
            Id = source.Id,
            Values = new Dictionary<string, string>(source.Values, StringComparer.OrdinalIgnoreCase),
            DocumentPath = source.DocumentPath
        };
        Text = source == null ? "ثبت پرونده متقاضی" : "ویرایش پرونده متقاضی";
        Width = 850; Height = 850; MinimumSize = new Size(720, 650);
        StartPosition = FormStartPosition.CenterParent;
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Font = new Font("Segoe UI", 9.5F);
        BuildForm();
    }

    private void BuildForm()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(10) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        Controls.Add(root);
        root.Controls.Add(new Label
        {
            Text = "اطلاعات را مطابق مدرک هویتی وارد کنید. این مرحله فقط پرونده را ذخیره می‌کند.",
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight
        }, 0, 0);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        root.Controls.Add(scroll, 0, 1);
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RightToLeft = RightToLeft.Yes, Padding = new Padding(4) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        scroll.Controls.Add(table);

        foreach (var def in FormFields.All)
        {
            Control input;
            if (def.Kind == "select")
            {
                var combo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
                combo.Items.Add(new ChoiceOption("انتخاب کنید", ""));
                if (def.Options != null) combo.Items.AddRange(def.Options);
                input = combo;
            }
            else
            {
                input = new TextBox
                {
                    Dock = DockStyle.Fill,
                    Multiline = def.Kind == "multiline",
                    Height = def.Kind == "multiline" ? 66 : 30,
                    ScrollBars = def.Kind == "multiline" ? ScrollBars.Vertical : ScrollBars.None
                };
            }
            fields[def.Name] = input;
            if (profile.Values.TryGetValue(def.Name, out var value)) SetValue(input, value);
            table.Controls.Add(new Label
            {
                Text = def.Caption + (def.Required ? " *" : ""),
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, AutoSize = true, Padding = new Padding(3)
            }, 0, table.RowCount);
            table.Controls.Add(input, 1, table.RowCount);
            table.RowCount++;
        }

        filePath.Text = profile.DocumentPath;
        var filePanel = new Panel { Dock = DockStyle.Fill, Height = 38 };
        var browse = new Button { Text = "انتخاب تصویر تذکره", Width = 150, Dock = DockStyle.Right };
        browse.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog
            {
                Title = "انتخاب فایل تذکره",
                Filter = "فایل‌های تصویر و PDF|*.jpg;*.jpeg;*.png;*.pdf|همه فایل‌ها|*.*"
            };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                profile.DocumentPath = dialog.FileName;
                filePath.Text = dialog.FileName;
            }
        };
        filePanel.Controls.Add(filePath);
        filePanel.Controls.Add(browse);
        table.Controls.Add(new Label { Text = "فایل تذکره", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight }, 0, table.RowCount);
        table.Controls.Add(filePanel, 1, table.RowCount);
        table.RowCount++;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        var save = new Button { Text = "ذخیره پرونده", Width = 145, Height = 40, DialogResult = DialogResult.OK };
        save.Click += (_, _) =>
        {
            profile.Values.Clear();
            foreach (var item in fields) profile.Values[item.Key] = ReadValue(item.Value);
            var missing = FormFields.All.Where(x => x.Required && string.IsNullOrWhiteSpace(profile.Values.GetValueOrDefault(x.Name)))
                .Select(x => x.Caption).ToList();
            if (missing.Count > 0)
            {
                var confirm = MessageBox.Show(
                    "فیلدهای زیر خالی هستند:\n" + string.Join("، ", missing) + "\n\nبه‌صورت پیش‌نویس ذخیره شود؟",
                    "پرونده ناقص", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) DialogResult = DialogResult.None;
            }
        };
        var cancel = new Button { Text = "انصراف", Width = 110, Height = 40, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([save, cancel]);
        root.Controls.Add(buttons, 0, 2);
        AcceptButton = save; CancelButton = cancel;
    }

    private static void SetValue(Control control, string value)
    {
        if (control is TextBox text) text.Text = value;
        else if (control is ComboBox combo)
            for (var i = 0; i < combo.Items.Count; i++)
                if (combo.Items[i] is ChoiceOption option && option.Value == value) { combo.SelectedIndex = i; break; }
    }

    private static string ReadValue(Control control) => control switch
    {
        TextBox text => text.Text.Trim(),
        ComboBox combo when combo.SelectedItem is ChoiceOption option => option.Value,
        _ => ""
    };
}

internal sealed class MainForm : Form
{
    private const string OfficialUrl = "http://ivsf.gsia.gov.af/appointment_form";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly bool startHidden;
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    private readonly DataGridView applicantsGrid = new();
    private readonly DataGridView logsGrid = new();
    private readonly WebView2 browser = new() { Dock = DockStyle.Fill };
    private readonly Label monitorStatus = new() { AutoSize = true, Padding = new Padding(8) };
    private readonly Label browserStatus = new() { AutoSize = true, Padding = new Padding(8) };
    private readonly NumericUpDown intervalBox = new() { Minimum = 2, Maximum = 60, Value = 5, Width = 72 };
    private readonly CheckBox startupCheck = new() { Text = "اجرای خودکار هنگام ورود به ویندوز", AutoSize = true };
    private readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "یار بات نوبت", Visible = true };
    private readonly SemaphoreSlim checkGate = new(1, 1);
    private CancellationTokenSource? monitorCts;
    private int intervalMinutes = 5;
    private string? previousFingerprint;
    private string? lastAlert;
    private bool exitRequested;
    private bool webReady;

    public MainForm(bool hidden)
    {
        startHidden = hidden;
        Text = "یار بات نوبت | سامانه نوبت تثبیت هویت";
        Width = 1480; Height = 940; MinimumSize = new Size(1120, 720);
        StartPosition = FormStartPosition.CenterScreen;
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Font = new Font("Segoe UI", 9.5F);
        LocalStore.Initialize();
        BuildUi();
        ConfigureTray();
        Shown += async (_, _) =>
        {
            await InitializeBrowserAsync();
            StartMonitoring();
            if (startHidden) Hide();
        };
        FormClosing += OnFormClosing;
    }

    private void BuildUi()
    {
        BackColor = Color.FromArgb(244, 247, 251);
        tabs.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        Controls.Add(tabs);
        BuildApplicantsTab();
        BuildMonitorTab();
        BuildBrowserTab();
        BuildSettingsTab();
    }

    private void BuildApplicantsTab()
    {
        var page = new TabPage("پرونده متقاضیان");
        tabs.TabPages.Add(page);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(10) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(root);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        actions.Controls.Add(MakeButton("ثبت متقاضی", true, (_, _) => EditProfile(null)));
        actions.Controls.Add(MakeButton("ویرایش پرونده", false, (_, _) => EditSelected()));
        actions.Controls.Add(MakeButton("حذف پرونده", false, (_, _) => DeleteSelected()));
        actions.Controls.Add(MakeButton("تکمیل فرم انتخاب‌شده", true, async (_, _) => await FillSelectedProfileAsync()));
        actions.Controls.Add(MakeButton("به‌روزرسانی", false, (_, _) => ReloadProfiles()));
        root.Controls.Add(actions, 0, 0);

        applicantsGrid.Dock = DockStyle.Fill;
        applicantsGrid.ReadOnly = true;
        applicantsGrid.AllowUserToAddRows = false;
        applicantsGrid.AllowUserToDeleteRows = false;
        applicantsGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        applicantsGrid.MultiSelect = false;
        applicantsGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        applicantsGrid.RowHeadersVisible = false;
        applicantsGrid.BackgroundColor = Color.White;
        applicantsGrid.CellDoubleClick += (_, _) => EditSelected();
        root.Controls.Add(applicantsGrid, 0, 1);
        ReloadProfiles();
    }

    private void BuildMonitorTab()
    {
        var page = new TabPage("پایش ۲۴ ساعته");
        tabs.TabPages.Add(page);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(root);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        toolbar.Controls.Add(new Label { Text = "فاصله بررسی (دقیقه):", AutoSize = true, Padding = new Padding(5, 10, 2, 0) });
        toolbar.Controls.Add(intervalBox);
        intervalBox.ValueChanged += (_, _) => intervalMinutes = (int)intervalBox.Value;
        toolbar.Controls.Add(MakeButton("شروع پایش", true, (_, _) => StartMonitoring()));
        toolbar.Controls.Add(MakeButton("توقف پایش", false, (_, _) => StopMonitoring()));
        toolbar.Controls.Add(MakeButton("بررسی همین حالا", false, async (_, _) => await CheckNowAsync()));
        root.Controls.Add(toolbar, 0, 0);

        monitorStatus.Text = "پایش هنگام اجرای برنامه فعال می‌شود.";
        monitorStatus.Dock = DockStyle.Fill;
        monitorStatus.TextAlign = ContentAlignment.MiddleRight;
        monitorStatus.ForeColor = Color.FromArgb(30, 64, 175);
        root.Controls.Add(monitorStatus, 0, 1);

        logsGrid.Dock = DockStyle.Fill;
        logsGrid.ReadOnly = true;
        logsGrid.AllowUserToAddRows = false;
        logsGrid.AllowUserToDeleteRows = false;
        logsGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        logsGrid.RowHeadersVisible = false;
        logsGrid.BackgroundColor = Color.White;
        root.Controls.Add(logsGrid, 0, 2);
        RefreshLogs();
    }

    private void BuildBrowserTab()
    {
        var page = new TabPage("فرم رسمی سامانه");
        tabs.TabPages.Add(page);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(6) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(root);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
        toolbar.Controls.Add(MakeButton("بازکردن / تازه‌سازی سامانه", true, async (_, _) => await NavigateOfficialAsync()));
        toolbar.Controls.Add(MakeButton("انتقال پرونده انتخاب‌شده", false, async (_, _) => await FillSelectedProfileAsync()));
        toolbar.Controls.Add(MakeButton("راهنمای ارسال", false, (_, _) => ShowSubmitGuidance()));
        toolbar.Controls.Add(browserStatus);
        root.Controls.Add(toolbar, 0, 0);
        root.Controls.Add(browser, 0, 1);
    }

    private void BuildSettingsTab()
    {
        var page = new TabPage("تنظیمات و راهنما");
        tabs.TabPages.Add(page);
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24), AutoScroll = true };
        page.Controls.Add(panel);
        panel.Controls.Add(new Label
        {
            Text = "تنظیمات یار بات نوبت",
            Font = new Font("Segoe UI", 17, FontStyle.Bold),
            AutoSize = true, Location = new Point(24, 20)
        });
        startupCheck.Location = new Point(24, 82);
        startupCheck.Checked = IsStartupEnabled();
        startupCheck.CheckedChanged += (_, _) => SetStartup(startupCheck.Checked);
        panel.Controls.Add(startupCheck);
        panel.Controls.Add(new Label
        {
            Text =
                "۱) برای پایش ۲۴ ساعته، ویندوز باید روشن و برنامه در حال اجرا باشد.\n" +
                "۲) می‌توانید برنامه را به نوار اعلان‌ها کوچک کنید.\n" +
                "۳) برای شروع دوباره پس از ورود به ویندوز، اجرای خودکار را فعال کنید.\n" +
                "۴) فاصله پیش‌فرض پایش ۵ دقیقه و حداقل فاصله ۲ دقیقه است.\n" +
                "۵) تغییر محتوای صفحه به معنی ظرفیت آزاد نیست؛ برنامه فقط تغییر را گزارش می‌کند.\n" +
                "۶) CAPTCHA و ارسال نهایی در اختیار اپراتور می‌ماند.\n" +
                "۷) اطلاعات پرونده با DPAPI مخصوص حساب فعلی ویندوز محافظت می‌شود.\n\n" +
                "سامانه هدف:\n" + OfficialUrl + "\n\n" +
                "محل ذخیره:\n" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YarBotNobat"),
            AutoSize = true, MaximumSize = new Size(1000, 0),
            Location = new Point(24, 130), ForeColor = Color.FromArgb(55, 65, 81)
        });
    }

    private Button MakeButton(string text, bool primary, EventHandler click)
    {
        var button = new Button
        {
            Text = text,
            Width = Math.Max(125, Math.Min(245, text.Length * 11)),
            Height = 40,
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Color.FromArgb(37, 99, 235) : Color.White,
            ForeColor = primary ? Color.White : Color.FromArgb(30, 41, 59),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(5)
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.Click += click;
        return button;
    }

    private void ReloadProfiles()
    {
        applicantsGrid.DataSource = LocalStore.LoadAll().Select(p => new
        {
            شناسه = p.Id,
            نام = p.Get("name"),
            تخلص = p.Get("surname"),
            پدر = p.Get("fathers_name"),
            تماس = p.Get("phone_number"),
            محل = p.Get("team") == "team3" ? "مشهد" : p.Get("team") == "team2" ? "زاهدان" : "",
            شماره_سند = p.Get("foreign_document_number"),
            فایل_تذکره = string.IsNullOrWhiteSpace(p.DocumentPath) ? "انتخاب نشده" : "انتخاب شده"
        }).ToList();
        if (applicantsGrid.Columns["شناسه"] != null) applicantsGrid.Columns["شناسه"].Visible = false;
    }

    private int? SelectedId()
    {
        if (applicantsGrid.CurrentRow == null) return null;
        var value = applicantsGrid.CurrentRow.Cells["شناسه"]?.Value;
        return value == null ? null : Convert.ToInt32(value);
    }

    private ApplicantProfile? SelectedProfile()
    {
        var id = SelectedId();
        return id.HasValue ? LocalStore.Load(id.Value) : null;
    }

    private void EditSelected()
    {
        var profile = SelectedProfile();
        if (profile == null) { MessageBox.Show("ابتدا یک پرونده انتخاب کنید."); return; }
        EditProfile(profile);
    }

    private void EditProfile(ApplicantProfile? profile)
    {
        using var editor = new ProfileEditorForm(profile);
        if (editor.ShowDialog(this) != DialogResult.OK) return;
        LocalStore.Save(editor.Result);
        LocalStore.AddLog("اطلاعات", $"پرونده با شناسه {editor.Result.Id} ذخیره شد.");
        ReloadProfiles();
        RefreshLogs();
    }

    private void DeleteSelected()
    {
        var id = SelectedId();
        if (!id.HasValue) { MessageBox.Show("ابتدا یک پرونده انتخاب کنید."); return; }
        if (MessageBox.Show("پرونده از این رایانه حذف شود؟", "تأیید حذف", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        LocalStore.Delete(id.Value);
        LocalStore.AddLog("اطلاعات", $"پرونده شناسه {id.Value} حذف شد.");
        ReloadProfiles();
        RefreshLogs();
    }

    private async Task InitializeBrowserAsync()
    {
        try
        {
            await browser.EnsureCoreWebView2Async();
            browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            webReady = true;
            await NavigateOfficialAsync();
        }
        catch (Exception ex)
        {
            browserStatus.Text = "مرورگر آماده نشد.";
            LocalStore.AddLog("خطا", "راه‌اندازی WebView2 ناموفق بود: " + ex.Message);
            RefreshLogs();
            MessageBox.Show("برای مرورگر داخلی، Microsoft Edge WebView2 Runtime لازم است.\n" + ex.Message,
                "خطای مرورگر", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task NavigateOfficialAsync()
    {
        tabs.SelectedIndex = 2;
        if (!webReady || browser.CoreWebView2 == null)
        {
            browserStatus.Text = "مرورگر هنوز آماده نیست.";
            return;
        }
        browserStatus.Text = "در حال بازکردن سامانه...";
        browser.Source = new Uri(OfficialUrl);
        LocalStore.AddLog("سامانه", "فرم رسمی در مرورگر داخلی باز شد.");
        RefreshLogs();
        await Task.CompletedTask;
    }

    private async Task FillSelectedProfileAsync()
    {
        var p = SelectedProfile();
        if (p == null) { MessageBox.Show("ابتدا پرونده متقاضی را انتخاب کنید."); return; }
        tabs.SelectedIndex = 2;
        if (!webReady || browser.CoreWebView2 == null)
        {
            MessageBox.Show("مرورگر داخلی هنوز آماده نیست.");
            return;
        }

        var missing = FormFields.All.Where(x => x.Required && string.IsNullOrWhiteSpace(p.Get(x.Name))).Select(x => x.Caption).ToList();
        var data = JsonSerializer.Serialize(p.Values);
        var script = """
            (function(values) {
              const form = document.querySelector('form.appointment-form');
              if (!form) return 'FORM_NOT_FOUND';
              let count = 0;
              for (const [name, value] of Object.entries(values)) {
                const el = form.querySelector('[name="' + CSS.escape(name) + '"]');
                if (!el || el.type === 'file' || el.type === 'hidden' || el.disabled) continue;
                el.value = value;
                el.dispatchEvent(new Event('input', {bubbles:true}));
                el.dispatchEvent(new Event('change', {bubbles:true}));
                count++;
              }
              if (typeof window.showSubOptions === 'function') window.showSubOptions();
              return 'FILLED:' + count;
            })(__DATA__);
            """.Replace("__DATA__", data);

        try
        {
            var result = await browser.CoreWebView2.ExecuteScriptAsync(script);
            if (result.Contains("FORM_NOT_FOUND", StringComparison.Ordinal))
            {
                MessageBox.Show("فرم نوبت پیدا نشد. صفحه سامانه را تازه‌سازی کنید.");
                return;
            }
            browserStatus.Text = $"اطلاعات پرونده {p.Id} منتقل شد.";
            LocalStore.AddLog("فرم", $"اطلاعات پرونده {p.Id} به فرم جاری منتقل شد.");
            RefreshLogs();
            var message = "اطلاعات متنی به فرم منتقل شد.\n\n";
            if (missing.Count > 0) message += "فیلدهای الزامی خالی: " + string.Join("، ", missing) + "\n\n";
            message += "فایل تذکره را در صفحه رسمی انتخاب کنید، اطلاعات را بازبینی و CAPTCHA را شخصاً تکمیل کنید. ارسال نهایی با شماست.";
            MessageBox.Show(message, "یار بات نوبت", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LocalStore.AddLog("خطا", "انتقال اطلاعات فرم ناموفق بود: " + ex.Message);
            RefreshLogs();
            MessageBox.Show(ex.Message, "خطا");
        }
    }

    private void ShowSubmitGuidance()
    {
        MessageBox.Show(
            "۱) اطلاعات را با مدارک اصلی تطبیق دهید.\n" +
            "۲) فایل تذکره را در فیلد بارگذاری خود سامانه انتخاب کنید.\n" +
            "۳) CAPTCHA را شخصاً تکمیل کنید.\n" +
            "۴) پس از بازبینی، در صورت صحت، دکمه ارسال سامانه را بزنید.\n\n" +
            "برنامه CAPTCHA را دور نمی‌زند و ارسال خودکار انجام نمی‌دهد.",
            "راهنمای ارسال", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void StartMonitoring()
    {
        if (monitorCts != null) return;
        monitorCts = new CancellationTokenSource();
        LocalStore.AddLog("پایش", $"پایش شروع شد؛ فاصله بررسی {intervalMinutes} دقیقه.");
        monitorStatus.Text = $"پایش فعال است؛ هر {intervalMinutes} دقیقه. ظرفیت آزاد به‌صورت خودکار تأیید نمی‌شود.";
        RefreshLogs();
        _ = Task.Run(() => MonitorLoopAsync(monitorCts.Token));
    }

    private void StopMonitoring()
    {
        if (monitorCts == null) return;
        monitorCts.Cancel();
        monitorCts.Dispose();
        monitorCts = null;
        SetMonitorStatus("پایش متوقف شد.");
        LocalStore.AddLog("پایش", "پایش به درخواست کاربر متوقف شد.");
        RefreshLogs();
    }

    private async Task MonitorLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var delay = TimeSpan.FromMinutes(intervalMinutes);
            try
            {
                var recommended = await CheckSiteAsync(token);
                if (recommended.HasValue) delay = recommended.Value;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                LocalStore.AddLog("خطا", "خطای پایش: " + ex.Message);
                NotifyOnce("monitor-error", "خطای پایش", "ارتباط با سامانه ناموفق بود؛ جزئیات در گزارش‌ها ثبت شد.");
                SetMonitorStatus("خطا در پایش؛ تلاش بعدی با فاصله احتیاطی.");
                RefreshLogsSafe();
                delay = TimeSpan.FromMinutes(10);
            }
            try { await Task.Delay(delay, token); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task CheckNowAsync()
    {
        try
        {
            var wait = await CheckSiteAsync(CancellationToken.None);
            if (wait.HasValue) SetMonitorStatus("پاسخ محدودکننده دریافت شد؛ فاصله احتیاطی اعمال شد.");
        }
        catch (Exception ex) { SetMonitorStatus("بررسی ناموفق: " + ex.Message); }
    }

    private async Task<TimeSpan?> CheckSiteAsync(CancellationToken token)
    {
        await checkGate.WaitAsync(token);
        try
        {
            using var response = await Http.GetAsync(OfficialUrl, HttpCompletionOption.ResponseContentRead, token);
            var code = (int)response.StatusCode;
            if (code == 429 || code == 403)
            {
                var minutes = 30;
                LocalStore.AddLog("محدودیت", $"پاسخ HTTP {code} دریافت شد؛ پایش برای {minutes} دقیقه متوقف می‌شود.");
                NotifyOnce("http-" + code, "محدودیت سامانه", $"پاسخ {code} دریافت شد؛ برنامه {minutes} دقیقه صبر می‌کند و محدودیت را دور نمی‌زند.");
                SetMonitorStatus($"HTTP {code}؛ توقف احتیاطی {minutes} دقیقه‌ای.");
                RefreshLogsSafe();
                return TimeSpan.FromMinutes(minutes);
            }
            if (!response.IsSuccessStatusCode)
            {
                LocalStore.AddLog("خطا", $"پاسخ HTTP {code} از سامانه دریافت شد.");
                SetMonitorStatus($"پاسخ سامانه HTTP {code}؛ بررسی بعدی با فاصله احتیاطی.");
                RefreshLogsSafe();
                return TimeSpan.FromMinutes(10);
            }

            var html = await response.Content.ReadAsStringAsync(token);
            var hasForm = html.Contains("appointment-form", StringComparison.OrdinalIgnoreCase);
            if (!hasForm)
            {
                LocalStore.AddLog("تغییر صفحه", "صفحه پاسخ داد اما نشانه فرم نوبت پیدا نشد؛ بررسی دستی لازم است.");
                NotifyOnce("form-missing", "ساختار صفحه تغییر کرده", "فرم نوبت شناسایی نشد. ظرفیت آزاد تأیید نشده است.");
                SetMonitorStatus("صفحه در دسترس است اما فرم شناسایی نشد؛ نیازمند بررسی انسانی.");
                RefreshLogsSafe();
                return TimeSpan.FromMinutes(10);
            }

            var fingerprint = Fingerprint(html);
            var changed = previousFingerprint != null && previousFingerprint != fingerprint;
            previousFingerprint = fingerprint;
            if (changed)
            {
                LocalStore.AddLog("تغییر محتوا", "متن قابل مشاهده صفحه نسبت به بررسی قبلی تغییر کرده است؛ این به معنی ظرفیت آزاد نیست.");
                NotifyOnce("content-change", "تغییر محتوای سامانه", "محتوای صفحه تغییر کرده است. سامانه را بازبینی کنید؛ نوبت آزاد هنوز تأیید نشده است.");
            }
            else lastAlert = null;

            SetMonitorStatus($"سامانه در دسترس است و فرم پیدا شد. آخرین بررسی: {DateTime.Now:yyyy/MM/dd HH:mm:ss}. " +
                (changed ? "تغییر محتوا دیده شد؛ ظرفیت تأیید نشده است." : "تغییر قابل تشخیص در متن صفحه نیست."));
            RefreshLogsSafe();
            return null;
        }
        finally { checkGate.Release(); }
    }

    private static string Fingerprint(string html)
    {
        var text = Regex.Replace(html, @"<script\b[\s\S]*?</script>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<style\b[\s\S]*?</style>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<input\b[^>]*type\s*=\s*[""']hidden[""'][^>]*>", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private void SetMonitorStatus(string message)
    {
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired) BeginInvoke(new Action(() => monitorStatus.Text = message));
            else monitorStatus.Text = message;
        }
        catch { }
    }

    private void RefreshLogsSafe()
    {
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired) BeginInvoke(new Action(RefreshLogs));
            else RefreshLogs();
        }
        catch { }
    }

    private void RefreshLogs() => logsGrid.DataSource = LocalStore.RecentLogs();

    private void NotifyOnce(string key, string title, string message)
    {
        if (lastAlert == key) return;
        lastAlert = key;
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired) BeginInvoke(new Action(() => ShowBalloon(title, message)));
            else ShowBalloon(title, message);
        }
        catch { }
    }

    private void ShowBalloon(string title, string message)
    {
        tray.BalloonTipTitle = title;
        tray.BalloonTipText = message;
        tray.BalloonTipIcon = ToolTipIcon.Info;
        tray.ShowBalloonTip(8000);
    }

    private void ConfigureTray()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("بازکردن یار بات نوبت", null, (_, _) => RestoreFromTray());
        menu.Items.Add("توقف پایش", null, (_, _) => StopMonitoring());
        menu.Items.Add("خروج کامل", null, (_, _) =>
        {
            exitRequested = true;
            StopMonitoring();
            tray.Visible = false;
            Close();
        });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => RestoreFromTray();
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (exitRequested) return;
        e.Cancel = true;
        Hide();
        tray.BalloonTipTitle = "یار بات نوبت فعال است";
        tray.BalloonTipText = "برنامه در نوار اعلان‌ها به پایش ادامه می‌دهد. برای خروج کامل از منوی آیکون استفاده کنید.";
        tray.ShowBalloonTip(5000);
    }

    private bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false);
            return key?.GetValue("YarBotNobat") != null;
        }
        catch { return false; }
    }

    private void SetStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe))
                {
                    MessageBox.Show("مسیر فایل اجرایی شناسایی نشد.");
                    return;
                }
                key.SetValue("YarBotNobat", "\"" + exe + "\" --background");
            }
            else key.DeleteValue("YarBotNobat", false);
            LocalStore.AddLog("تنظیمات", enabled ? "اجرای خودکار ویندوز فعال شد." : "اجرای خودکار ویندوز غیرفعال شد.");
            RefreshLogs();
        }
        catch (Exception ex) { MessageBox.Show("تغییر تنظیم اجرای خودکار ناموفق بود:\n" + ex.Message); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { monitorCts?.Cancel(); monitorCts?.Dispose(); } catch { }
            tray.Visible = false;
            tray.Dispose();
            browser.Dispose();
            checkGate.Dispose();
        }
        base.Dispose(disposing);
    }
}
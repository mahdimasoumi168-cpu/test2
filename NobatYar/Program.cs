using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Data;
using System.Text;

namespace NobatYar;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public sealed class MainForm : Form
{
    private readonly string dbPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NobatYar", "nobatyar.db");
    private readonly DataGridView grid = new();
    private readonly TextBox nameBox = new();
    private readonly TextBox surnameBox = new();
    private readonly TextBox fatherBox = new();
    private readonly TextBox phoneBox = new();
    private readonly TextBox documentBox = new();
    private readonly TextBox searchBox = new();
    private readonly Label statusLabel = new();
    private readonly Label totalValue = new();
    private readonly Label bookedValue = new();
    private readonly Label waitingValue = new();
    private readonly Label attentionValue = new();
    private readonly Panel pageHost = new();
    private readonly DataGridView queueGrid = new();
    private readonly Panel sidebar = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 60000 };
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private bool checking;
    private bool darkMode;
    private string currentPage = "dashboard";

    private Color Bg => darkMode ? Color.FromArgb(15, 23, 42) : Color.FromArgb(244, 247, 251);
    private Color Surface => darkMode ? Color.FromArgb(30, 41, 59) : Color.White;
    private Color TextMain => darkMode ? Color.FromArgb(241, 245, 249) : Color.FromArgb(30, 41, 59);
    private Color TextMuted => darkMode ? Color.FromArgb(148, 163, 184) : Color.FromArgb(100, 116, 139);
    private Color BorderColor => darkMode ? Color.FromArgb(51, 65, 85) : Color.FromArgb(226, 232, 240);
    private Color Accent => Color.FromArgb(37, 99, 235);

    public MainForm()
    {
        Text = "نوبت‌یار | مدیریت نوبت تثبیت هویت";
        Width = 1000; Height = 700; MinimumSize = new Size(900, 650);
        StartPosition = FormStartPosition.CenterScreen;
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        Font = new Font("Segoe UI", 9.5F);
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        InitializeDatabase();
        BuildShell();
        ShowPage("dashboard");
        timer.Tick += async (_, _) => await CheckSiteAsync();
        Shown += (_, _) => { timer.Start(); _ = CheckSiteAsync(); };
        FormClosing += (_, _) => timer.Stop();
        RefreshStatistics();
    }

    private void BuildShell()
    {
        BackColor = Bg;
        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Bg, Padding = new Padding(12) };
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(shell);

        sidebar.Dock = DockStyle.Fill;
        sidebar.Padding = new Padding(12);
        sidebar.BackColor = Surface;
        sidebar.Margin = new Padding(0, 0, 12, 0);
        shell.Controls.Add(sidebar, 0, 0);

        var sideLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9, BackColor = Surface };
        sideLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 88));
        for (int i = 0; i < 6; i++) sideLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        sideLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sideLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        sidebar.Controls.Add(sideLayout);

        var brand = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        brand.Controls.Add(new Label { Text = "نوبت‌یار", Font = new Font("Segoe UI", 21, FontStyle.Bold), ForeColor = Accent, AutoSize = true, Location = new Point(8, 7) });
        brand.Controls.Add(new Label { Text = "سامانه مدیریت تثبیت هویت", Font = new Font("Segoe UI", 8.5F), ForeColor = TextMuted, AutoSize = true, Location = new Point(10, 47) });
        sideLayout.Controls.Add(brand, 0, 0);

        AddNav(sideLayout, "نمای کلی", "dashboard", 1);
        AddNav(sideLayout, "مدیریت متقاضیان", "applicants", 2);
        AddNav(sideLayout, "پایش سامانه", "monitor", 3);
        AddNav(sideLayout, "گزارش‌ها و خروجی", "reports", 4);
        AddNav(sideLayout, "تنظیمات", "settings", 5);
        AddNav(sideLayout, "صف پردازش", "queue", 6);

        var spacer = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        sideLayout.Controls.Add(spacer, 0, 7);
        var sideFooter = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        sideFooter.Controls.Add(new Label { Text = "نسخه ویندوز | آزمایشی", ForeColor = TextMuted, AutoSize = true, Location = new Point(4, 8) });
        sideFooter.Controls.Add(new Label { Text = "ذخیره‌سازی محلی و خصوصی", ForeColor = TextMuted, AutoSize = true, Location = new Point(4, 32) });
        sideLayout.Controls.Add(sideFooter, 0, 8);

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Bg };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.Controls.Add(content, 1, 0);

        var top = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        var heading = new Label { Text = "پنل مدیریت", Font = new Font("Segoe UI", 15, FontStyle.Bold), ForeColor = TextMain, AutoSize = true, Location = new Point(8, 16) };
        top.Controls.Add(heading);
        var themeButton = MakeButton("◐  تغییر پوسته", false);
        themeButton.Size = new Size(140, 38);
        themeButton.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        themeButton.Location = new Point(205, 10);
        themeButton.Click += (_, _) => { darkMode = !darkMode; ApplyTheme(); ShowPage(currentPage); };
        top.Controls.Add(themeButton);
        var siteButton = MakeButton("سامانه رسمی ↗", true);
        siteButton.Size = new Size(145, 38);
        siteButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        siteButton.Location = new Point(Width - 430, 10);
        siteButton.Click += (_, _) => OpenOfficialSite();
        top.Controls.Add(siteButton);
        top.Resize += (_, _) => siteButton.Left = top.ClientSize.Width - siteButton.Width - 8;
        content.Controls.Add(top, 0, 0);

        pageHost.Dock = DockStyle.Fill;
        pageHost.BackColor = Bg;
        content.Controls.Add(pageHost, 0, 1);
        ApplyTheme();
    }

    private void AddNav(TableLayoutPanel layout, string caption, string key, int row)
    {
        var b = new Button { Text = "   " + caption, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 10, FontStyle.Regular), Cursor = Cursors.Hand, Tag = key };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => ShowPage(key);
        layout.Controls.Add(b, 0, row);
        StyleNavButton(b);
    }

    private void StyleNavButton(Button b)
    {
        bool selected = Equals(b.Tag, currentPage);
        b.BackColor = selected ? (darkMode ? Color.FromArgb(30, 64, 115) : Color.FromArgb(232, 240, 255)) : Surface;
        b.ForeColor = selected ? (darkMode ? Color.FromArgb(147, 197, 253) : Accent) : TextMuted;
    }

    private void ShowPage(string page)
    {
        currentPage = page;
        foreach (Control c in sidebar.Controls)
            if (c is TableLayoutPanel tl)
                foreach (Control item in tl.Controls)
                    if (item is Button nav) StyleNavButton(nav);

        pageHost.Controls.Clear();
        pageHost.BackColor = Bg;
        switch (page)
        {
            case "dashboard": BuildDashboard(); break;
            case "applicants": BuildApplicantsPage(); break;
            case "monitor": BuildMonitorPage(); break;
            case "reports": BuildReportsPage(); break;
            case "settings": BuildSettingsPage(); break;
            case "queue": BuildQueuePage(); break;
        }
    }

    private void BuildDashboard()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Bg, Padding = new Padding(4) };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 145));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        page.Controls.Add(SectionTitle("نمای کلی وضعیت پرونده‌ها", "خلاصه وضعیت ثبت و پیگیری متقاضیان"), 0, 0);

        var cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, BackColor = Bg };
        for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        cards.Controls.Add(StatCard("کل پرونده‌ها", totalValue, "تعداد ثبت‌شده در بانک اطلاعاتی", Accent), 0, 0);
        cards.Controls.Add(StatCard("نوبت دریافت‌شده", bookedValue, "پرونده‌های دارای کد نوبت", Color.FromArgb(5, 150, 105)), 1, 0);
        cards.Controls.Add(StatCard("در انتظار پیگیری", waitingValue, "پرونده‌های بدون نتیجه نهایی", Color.FromArgb(217, 119, 6)), 2, 0);
        cards.Controls.Add(StatCard("نیازمند بررسی", attentionValue, "موارد خطادار یا ناقص", Color.FromArgb(220, 38, 38)), 3, 0);
        page.Controls.Add(cards, 0, 1);

        var lower = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Bg };
        lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        lower.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        var quick = CardPanel();
        quick.Controls.Add(new Label { Text = "دسترسی سریع", Font = new Font("Segoe UI", 12, FontStyle.Bold), ForeColor = TextMain, Dock = DockStyle.Top, Height = 38 });
        var quickButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 12, 0, 0) };
        var add = MakeButton("＋  ثبت متقاضی", true); add.Size = new Size(160, 44); add.Click += (_, _) => ShowPage("applicants");
        var monitor = MakeButton("◉  پایش سامانه", false); monitor.Size = new Size(160, 44); monitor.Click += (_, _) => ShowPage("monitor");
        var import = MakeButton("⇧  ورود CSV", false); import.Size = new Size(130, 44); import.Click += (_, _) => ImportCsv();
        quickButtons.Controls.AddRange([add, monitor, import]); quick.Controls.Add(quickButtons);
        lower.Controls.Add(quick, 0, 0);

        var info = CardPanel();
        info.Controls.Add(new Label { Text = "وضعیت اتصال سامانه", Font = new Font("Segoe UI", 12, FontStyle.Bold), ForeColor = TextMain, Dock = DockStyle.Top, Height = 38 });
        var state = new Label { Text = "برای بررسی دسترسی، بخش پایش سامانه را باز کنید.\nاین نسخه وضعیت HTTP صفحه را بررسی می‌کند و ظرفیت نوبت را از سامانه استخراج نمی‌کند.", ForeColor = TextMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
        info.Controls.Add(state); lower.Controls.Add(info, 1, 0);
        page.Controls.Add(lower, 0, 2);

        var note = new Label { Text = "اطلاعات پرونده‌ها روی همین رایانه ذخیره می‌شود. پیش از استفاده عملی، نسخه پشتیبان تهیه کنید.", ForeColor = TextMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
        page.Controls.Add(note, 0, 3);
        pageHost.Controls.Add(page);
        RefreshStatistics();
    }

    private Control StatCard(string title, Label value, string subtitle, Color accent)
    {
        var card = CardPanel();
        card.Margin = new Padding(4, 0, 8, 0);
        var strip = new Panel { Dock = DockStyle.Right, Width = 5, BackColor = accent };
        card.Controls.Add(strip);
        card.Controls.Add(new Label { Text = title, ForeColor = TextMuted, Font = new Font("Segoe UI", 9), AutoSize = true, Location = new Point(18, 16) });
        value.Font = new Font("Segoe UI", 25, FontStyle.Bold); value.ForeColor = TextMain; value.AutoSize = true; value.Location = new Point(18, 43);
        card.Controls.Add(value);
        card.Controls.Add(new Label { Text = subtitle, ForeColor = TextMuted, Font = new Font("Segoe UI", 8), AutoSize = true, Location = new Point(18, 102) });
        return card;
    }

    private void BuildApplicantsPage()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Bg, Padding = new Padding(4) };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(SectionTitle("مدیریت متقاضیان", "ثبت، جست‌وجو، ورود و خروجی پرونده‌ها"), 0, 0);

        var entry = CardPanel();
        var fields = new TableLayoutPanel { Dock = DockStyle.Top, Height = 72, ColumnCount = 5, RowCount = 2, BackColor = Surface };
        for (int i = 0; i < 5; i++) fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
        AddField(fields, "نام", nameBox, 0); AddField(fields, "تخلص", surnameBox, 1); AddField(fields, "نام پدر", fatherBox, 2); AddField(fields, "شماره تماس", phoneBox, 3); AddField(fields, "شماره سند خارجی", documentBox, 4);
        entry.Controls.Add(fields);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, BackColor = Surface };
        var add = MakeButton("ثبت پرونده", true); add.Size = new Size(125, 38); add.Click += (_, _) => AddApplicant();
        var import = MakeButton("ورود CSV", false); import.Size = new Size(110, 38); import.Click += (_, _) => ImportCsv();
        var export = MakeButton("خروجی CSV", false); export.Size = new Size(110, 38); export.Click += (_, _) => ExportCsv();
        var delete = MakeButton("حذف پرونده", false); delete.Size = new Size(110, 38); delete.Click += (_, _) => DeleteSelected();
        var assistant = MakeButton("تکمیل فرم رسمی", true); assistant.Size = new Size(145, 38); assistant.Click += (_, _) => OpenSelectedFormAssistant();
        var enqueue = MakeButton("افزودن به صف", false); enqueue.Size = new Size(125, 38); enqueue.Click += (_, _) => EnqueueSelectedApplicant();
        actions.Controls.AddRange([add, import, export, delete, assistant, enqueue]); entry.Controls.Add(actions);
        page.Controls.Add(entry, 0, 1);

        var tablePanel = CardPanel();
        var toolbar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Surface };
        searchBox.PlaceholderText = "جست‌وجو بر اساس نام، تماس یا شماره سند";
        searchBox.Width = 330; searchBox.Location = new Point(8, 8); searchBox.TextChanged += (_, _) => LoadApplicants();
        toolbar.Controls.Add(searchBox);
        toolbar.Controls.Add(new Label { Text = "فهرست پرونده‌ها", ForeColor = TextMain, Font = new Font("Segoe UI", 11, FontStyle.Bold), AutoSize = true, Location = new Point(360, 14) });
        tablePanel.Controls.Add(grid); tablePanel.Controls.Add(toolbar);
        grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false; grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; grid.RowHeadersVisible = false;
        grid.BackgroundColor = Surface; grid.BorderStyle = BorderStyle.None; grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersHeight = 38; grid.RowTemplate.Height = 34;
        page.Controls.Add(tablePanel, 0, 2);
        pageHost.Controls.Add(page);
        LoadApplicants();
        ApplyGridTheme();
    }

    private void BuildMonitorPage()
    {
        var panel = CardPanel(); panel.Dock = DockStyle.Top; panel.Height = 260; panel.Padding = new Padding(22);
        panel.Controls.Add(new Label { Text = "پایش دسترسی سامانه رسمی", Font = new Font("Segoe UI", 16, FontStyle.Bold), ForeColor = TextMain, AutoSize = true, Location = new Point(22, 22) });
        statusLabel.Text = "پایش شروع نشده است"; statusLabel.ForeColor = TextMuted; statusLabel.AutoSize = true; statusLabel.Location = new Point(24, 82); panel.Controls.Add(statusLabel);
        var start = MakeButton("شروع پایش", true); start.Size = new Size(135, 42); start.Location = new Point(24, 125);
        start.Click += (_, _) => { timer.Start(); statusLabel.Text = "پایش فعال است؛ فاصله بررسی ۶۰ ثانیه"; _ = CheckSiteAsync(); };
        var stop = MakeButton("توقف پایش", false); stop.Size = new Size(135, 42); stop.Location = new Point(170, 125);
        stop.Click += (_, _) => { timer.Stop(); statusLabel.Text = "پایش متوقف شد."; };
        var open = MakeButton("باز کردن سامانه", false); open.Size = new Size(150, 42); open.Location = new Point(316, 125); open.Click += (_, _) => OpenOfficialSite();
        panel.Controls.AddRange([start, stop, open]);
        var disclaimer = new Label { Text = "نکته فنی: در این مرحله فقط پاسخ HTTP صفحه بررسی می‌شود؛ برنامه هنوز ظرفیت واقعی نوبت یا زمان‌های آزاد را نمی‌خواند. فاصله درخواست‌ها ۶۰ ثانیه نگه داشته شده تا از فشار غیرمجاز به سامانه جلوگیری شود. اگر سامانه محدودیت دیگری اعلام کند، همان محدودیت ملاک است.", ForeColor = TextMuted, AutoSize = false, Size = new Size(750, 55), Location = new Point(24, 185) };
        panel.Controls.Add(disclaimer);
        pageHost.Controls.Add(panel);
    }

    private void EnqueueSelectedApplicant()
    {
        if (grid.CurrentRow == null) { MessageBox.Show("ابتدا یک پرونده را انتخاب کنید."); return; }
        try
        {
            var applicantId = Convert.ToInt64(grid.CurrentRow.Cells["شناسه"].Value);
            var jobId = WorkflowQueue.Enqueue(dbPath, applicantId);
            MessageBox.Show($"پرونده در صف پایدار قرار دارد. شناسه صف: {jobId}");
            ShowPage("queue");
        }
        catch (Exception ex) { MessageBox.Show("افزودن به صف انجام نشد: " + ex.Message); }
    }

    private void BuildQueuePage()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Bg, Padding = new Padding(4) };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(SectionTitle("صف پایدار پردازش", "درخواست‌ها در SQLite نگهداری می‌شوند و پس از راه‌اندازی دوباره از بین نمی‌روند."), 0, 0);
        var toolbar = CardPanel();
        var counts = WorkflowQueue.GetCounts(dbPath);
        toolbar.Controls.Add(new Label { Text = $"در صف: {counts.queued}     نیازمند بررسی: {counts.review}     تکمیل‌شده: {counts.completed}     ناموفق: {counts.failed}", Dock = DockStyle.Top, Height = 34, ForeColor = TextMain, Font = new Font("Segoe UI", 10, FontStyle.Bold) });
        var refresh = MakeButton("به‌روزرسانی", true); refresh.Size = new Size(130, 38); refresh.Location = new Point(12, 42);
        refresh.Click += (_, _) => ShowPage("queue");
        var retry = MakeButton("بازگرداندن به صف", false); retry.Size = new Size(160, 38); retry.Location = new Point(152, 42);
        retry.Click += (_, _) =>
        {
            if (queueGrid.CurrentRow == null) { MessageBox.Show("یک ردیف را انتخاب کنید."); return; }
            var id = Convert.ToInt64(queueGrid.CurrentRow.Cells["شناسه"].Value);
            if (WorkflowQueue.Retry(dbPath, id) > 0) ShowPage("queue");
            else MessageBox.Show("این مورد در وضعیت قابل بازگردانی نیست.");
        };
        toolbar.Controls.AddRange([refresh, retry]);
        page.Controls.Add(toolbar, 0, 1);
        var list = CardPanel();
        queueGrid.Dock = DockStyle.Fill; queueGrid.ReadOnly = true; queueGrid.AllowUserToAddRows = false;
        queueGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; queueGrid.MultiSelect = false;
        queueGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; queueGrid.RowHeadersVisible = false;
        queueGrid.DataSource = WorkflowQueue.GetRecent(dbPath);
        list.Controls.Add(queueGrid); page.Controls.Add(list, 0, 2);
        pageHost.Controls.Add(page);
    }

    private void BuildReportsPage()
    {
        var panel = CardPanel(); panel.Dock = DockStyle.Top; panel.Height = 220; panel.Padding = new Padding(22);
        panel.Controls.Add(new Label { Text = "گزارش‌ها و خروجی اطلاعات", Font = new Font("Segoe UI", 15, FontStyle.Bold), ForeColor = TextMain, AutoSize = true, Location = new Point(22, 20) });
        panel.Controls.Add(new Label { Text = "در این نسخه، خروجی پرونده‌ها با قالب CSV در دسترس است. گزارش‌های آماری تفصیلی و خروجی Excel در مرحله بعد اضافه می‌شوند.", ForeColor = TextMuted, AutoSize = true, Location = new Point(22, 70) });
        var export = MakeButton("دریافت خروجی CSV", true); export.Size = new Size(180, 42); export.Location = new Point(22, 115); export.Click += (_, _) => ExportCsv();
        panel.Controls.Add(export); pageHost.Controls.Add(panel);
    }

    private void BuildSettingsPage()
    {
        var panel = CardPanel(); panel.Dock = DockStyle.Top; panel.Height = 310; panel.Padding = new Padding(22);
        panel.Controls.Add(new Label { Text = "تنظیمات برنامه", Font = new Font("Segoe UI", 15, FontStyle.Bold), ForeColor = TextMain, AutoSize = true, Location = new Point(22, 20) });
        panel.Controls.Add(new Label { Text = "پوسته ظاهری", ForeColor = TextMain, AutoSize = true, Location = new Point(22, 78) });
        var theme = MakeButton(darkMode ? "فعال‌سازی پوسته روشن" : "فعال‌سازی پوسته تیره", false);
        theme.Size = new Size(190, 40); theme.Location = new Point(22, 108);
        theme.Click += (_, _) => { darkMode = !darkMode; ApplyTheme(); ShowPage("settings"); };
        panel.Controls.Add(theme);
        panel.Controls.Add(new Label { Text = "محل پایگاه داده:", ForeColor = TextMuted, AutoSize = true, Location = new Point(22, 172) });
        panel.Controls.Add(new Label { Text = dbPath, ForeColor = TextMuted, AutoSize = true, Location = new Point(22, 198) });
        var backup = MakeButton("پشتیبان‌گیری از بانک اطلاعاتی", true); backup.Size = new Size(230, 42); backup.Location = new Point(22, 235);
        backup.Click += (_, _) => BackupDatabase(); panel.Controls.Add(backup);
        pageHost.Controls.Add(panel);
    }

    private Control SectionTitle(string title, string subtitle)
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = Bg };
        p.Controls.Add(new Label { Text = title, Font = new Font("Segoe UI", 14, FontStyle.Bold), ForeColor = TextMain, AutoSize = true, Location = new Point(4, 3) });
        p.Controls.Add(new Label { Text = subtitle, Font = new Font("Segoe UI", 8.5F), ForeColor = TextMuted, AutoSize = true, Location = new Point(5, 33) });
        return p;
    }

    private Panel CardPanel() => new() { Dock = DockStyle.Fill, BackColor = Surface, Padding = new Padding(14), Margin = new Padding(4), BorderStyle = BorderStyle.FixedSingle };

    private Button MakeButton(string text, bool primary)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9.5F, FontStyle.Bold), Cursor = Cursors.Hand, BackColor = primary ? Accent : Surface, ForeColor = primary ? Color.White : TextMain };
        b.FlatAppearance.BorderSize = primary ? 0 : 1;
        b.FlatAppearance.BorderColor = BorderColor;
        return b;
    }

    private static void AddField(TableLayoutPanel panel, string label, TextBox box, int col)
    {
        var p = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };
        p.Controls.Add(new Label { Text = label, Dock = DockStyle.Top, Height = 24 });
        box.Dock = DockStyle.Top; box.BorderStyle = BorderStyle.FixedSingle;
        p.Controls.Add(box); panel.Controls.Add(p, col, 0);
    }

    private void InitializeDatabase()
    {
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
        CREATE TABLE IF NOT EXISTS applicants(
          id INTEGER PRIMARY KEY AUTOINCREMENT,
          name TEXT NOT NULL, surname TEXT NOT NULL, father_name TEXT NOT NULL,
          phone TEXT NOT NULL, foreign_document_number TEXT NOT NULL,
          status TEXT NOT NULL DEFAULT 'آماده بررسی',
          appointment_code TEXT, created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
        );
        """;
        cmd.ExecuteNonQuery();
        WorkflowQueue.Initialize(dbPath);
    }

    private void AddApplicant()
    {
        var values = new[] { nameBox.Text.Trim(), surnameBox.Text.Trim(), fatherBox.Text.Trim(), phoneBox.Text.Trim(), documentBox.Text.Trim() };
        if (values.Any(string.IsNullOrWhiteSpace)) { MessageBox.Show("همه فیلدها را تکمیل کنید."); return; }
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO applicants(name,surname,father_name,phone,foreign_document_number) VALUES($n,$s,$f,$p,$d)";
        cmd.Parameters.AddWithValue("$n", values[0]); cmd.Parameters.AddWithValue("$s", values[1]); cmd.Parameters.AddWithValue("$f", values[2]); cmd.Parameters.AddWithValue("$p", values[3]); cmd.Parameters.AddWithValue("$d", values[4]);
        cmd.ExecuteNonQuery();
        foreach (var box in new[] { nameBox, surnameBox, fatherBox, phoneBox, documentBox }) box.Clear();
        LoadApplicants(); RefreshStatistics();
    }

    private void LoadApplicants()
    {
        if (grid.IsDisposed) return;
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id AS شناسه,name AS نام,surname AS تخلص,father_name AS نام_پدر,phone AS تماس,foreign_document_number AS شماره_سند,status AS وضعیت,appointment_code AS کد_نوبت FROM applicants WHERE ($q='' OR name LIKE $like OR surname LIKE $like OR phone LIKE $like OR foreign_document_number LIKE $like) ORDER BY id DESC";
        var q = searchBox.Text.Trim(); cmd.Parameters.AddWithValue("$q", q); cmd.Parameters.AddWithValue("$like", "%" + q + "%");
        using var reader = cmd.ExecuteReader(); var table = new DataTable(); table.Load(reader); grid.DataSource = table;
        ApplyGridTheme();
    }

    private void RefreshStatistics()
    {
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*), SUM(CASE WHEN appointment_code IS NOT NULL AND appointment_code<>'' THEN 1 ELSE 0 END), SUM(CASE WHEN appointment_code IS NULL OR appointment_code='' THEN 1 ELSE 0 END), SUM(CASE WHEN status LIKE '%خطا%' OR status LIKE '%ناقص%' THEN 1 ELSE 0 END) FROM applicants";
        using var r = cmd.ExecuteReader();
        if (r.Read())
        {
            totalValue.Text = r.IsDBNull(0) ? "۰" : Convert.ToString(r.GetInt32(0));
            bookedValue.Text = r.IsDBNull(1) ? "۰" : Convert.ToString(r.GetInt32(1));
            waitingValue.Text = r.IsDBNull(2) ? "۰" : Convert.ToString(r.GetInt32(2));
            attentionValue.Text = r.IsDBNull(3) ? "۰" : Convert.ToString(r.GetInt32(3));
        }
    }

    private void OpenSelectedFormAssistant()
    {
        if (grid.CurrentRow == null) { MessageBox.Show("ابتدا یک پرونده را انتخاب کنید."); return; }
        var row = grid.CurrentRow;
        var initial = new Dictionary<string,string> {
            ["name"] = Convert.ToString(row.Cells["نام"].Value) ?? "",
            ["surname"] = Convert.ToString(row.Cells["تخلص"].Value) ?? "",
            ["fathers_name"] = Convert.ToString(row.Cells["نام_پدر"].Value) ?? "",
            ["phone_number"] = Convert.ToString(row.Cells["تماس"].Value) ?? "",
            ["foreign_document_number"] = Convert.ToString(row.Cells["شماره_سند"].Value) ?? ""
        };
        using var form = new FormAssistantForm(Convert.ToString(row.Cells["شناسه"].Value) ?? "0", initial);
        form.ShowDialog(this);
    }

    private void DeleteSelected()
    {
        if (grid.CurrentRow == null) return;
        var id = Convert.ToInt64(grid.CurrentRow.Cells["شناسه"].Value);
        if (MessageBox.Show("این پرونده حذف شود؟", "تأیید حذف", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "DELETE FROM applicants WHERE id=$id"; cmd.Parameters.AddWithValue("$id", id); cmd.ExecuteNonQuery();
        LoadApplicants(); RefreshStatistics();
    }

    private void ImportCsv()
    {
        using var dlg = new OpenFileDialog { Filter = "CSV (*.csv)|*.csv" };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        int added = 0, skipped = 0;
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var tx = c.BeginTransaction();
        using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(dlg.FileName, Encoding.UTF8)
        {
            TextFieldType = Microsoft.VisualBasic.FileIO.FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        if (!parser.EndOfData) _ = parser.ReadFields(); // header
        while (!parser.EndOfData)
        {
            string[]? p;
            try { p = parser.ReadFields(); }
            catch (Microsoft.VisualBasic.FileIO.MalformedLineException) { skipped++; continue; }
            if (p == null || p.Length < 5 || p.Take(5).Any(string.IsNullOrWhiteSpace)) { skipped++; continue; }
            using var cmd = c.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO applicants(name,surname,father_name,phone,foreign_document_number) VALUES($n,$s,$f,$p,$d)";
            string[] keys = ["$n", "$s", "$f", "$p", "$d"];
            for (int i = 0; i < 5; i++) cmd.Parameters.AddWithValue(keys[i], p[i].Trim());
            cmd.ExecuteNonQuery(); added++;
        }
        tx.Commit(); LoadApplicants(); RefreshStatistics();
        MessageBox.Show($"تعداد {added} پرونده وارد شد. موارد ردشده: {skipped}");
    }

    private void ExportCsv()
    {
        using var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "NobatYar-Applicants.csv" };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT name,surname,father_name,phone,foreign_document_number,status,appointment_code FROM applicants";
        using var r = cmd.ExecuteReader(); using var w = new StreamWriter(dlg.FileName, false, new UTF8Encoding(true));
        w.WriteLine("نام,تخلص,نام پدر,تماس,شماره سند,وضعیت,کد نوبت");
        while (r.Read()) w.WriteLine(string.Join(",", Enumerable.Range(0, r.FieldCount).Select(i => Csv(r.IsDBNull(i) ? "" : Convert.ToString(r.GetValue(i)) ?? ""))));
        MessageBox.Show("فایل خروجی ذخیره شد.");
    }

    private static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    private async Task CheckSiteAsync()
    {
        if (checking) return;
        checking = true;
        try
        {
            using var response = await http.GetAsync("https://ivsf.gsia.gov.af/appointment_form", HttpCompletionOption.ResponseHeadersRead);
            var message = $"آخرین بررسی: {(int)response.StatusCode} {response.StatusCode} | {DateTime.Now:yyyy/MM/dd HH:mm:ss}";
            if (!IsDisposed) statusLabel.Text = message;
        }
        catch (Exception ex) { if (!IsDisposed) statusLabel.Text = $"خطا در دسترسی: {ex.GetType().Name} | {DateTime.Now:HH:mm:ss}"; }
        finally { checking = false; }
    }

    private void OpenOfficialSite() => Process.Start(new ProcessStartInfo("https://ivsf.gsia.gov.af/appointment_form") { UseShellExecute = true });

    private void BackupDatabase()
    {
        using var dlg = new SaveFileDialog { Filter = "SQLite database (*.db)|*.db", FileName = $"NobatYar-Backup-{DateTime.Now:yyyyMMdd-HHmm}.db" };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        var temporaryPath = dlg.FileName + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var source = new SqliteConnection($"Data Source={dbPath};Mode=ReadWrite"))
            {
                source.Open();
                using var destination = new SqliteConnection($"Data Source={temporaryPath}");
                destination.Open();
                source.BackupDatabase(destination);

                using var verify = destination.CreateCommand();
                verify.CommandText = "PRAGMA integrity_check;";
                var integrity = Convert.ToString(verify.ExecuteScalar());
                if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("بررسی سلامت نسخه پشتیبان ناموفق بود: " + integrity);
            }

            File.Move(temporaryPath, dlg.FileName, true);
            MessageBox.Show("نسخه پشتیبان تهیه و سلامت آن بررسی شد.");
        }
        catch (Exception ex)
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); } catch { }
            MessageBox.Show("تهیه نسخه پشتیبان ناموفق بود: " + ex.Message, "خطا", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyTheme()
    {
        BackColor = Bg;
        ApplyThemeTo(this);
        if (pageHost != null) pageHost.BackColor = Bg;
        ApplyGridTheme();
    }

    private void ApplyThemeTo(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is Button b)
            {
                if (b.Tag is string key) StyleNavButton(b);
                else if (b.BackColor != Accent) { b.BackColor = Surface; b.ForeColor = TextMain; b.FlatAppearance.BorderColor = BorderColor; }
            }
            else if (c is TextBox) { c.BackColor = Surface; c.ForeColor = TextMain; }
            else if (c is DataGridView) { ApplyGridTheme(); }
            else if (c is Panel || c is TableLayoutPanel || c is FlowLayoutPanel) c.BackColor = (c.Parent == sidebar || c == sidebar) ? Surface : Bg;
            else { c.BackColor = Bg; c.ForeColor = TextMain; }
            if (c.HasChildren) ApplyThemeTo(c);
        }
    }

    private void ApplyGridTheme()
    {
        if (grid.IsDisposed) return;
        grid.BackgroundColor = Surface; grid.GridColor = BorderColor;
        grid.DefaultCellStyle.BackColor = Surface; grid.DefaultCellStyle.ForeColor = TextMain;
        grid.DefaultCellStyle.SelectionBackColor = darkMode ? Color.FromArgb(30, 64, 115) : Color.FromArgb(219, 234, 254);
        grid.DefaultCellStyle.SelectionForeColor = TextMain;
        grid.ColumnHeadersDefaultCellStyle.BackColor = darkMode ? Color.FromArgb(30, 41, 59) : Color.FromArgb(241, 245, 249);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = TextMain;
        grid.AlternatingRowsDefaultCellStyle.BackColor = darkMode ? Color.FromArgb(24, 35, 54) : Color.FromArgb(248, 250, 252);
    }
}
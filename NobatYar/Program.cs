using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace NobatYar;

internal static class Program
{
    [STAThread]
    static void Main()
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
    private readonly Label status = new() { AutoSize = true, Text = "پایش هنوز شروع نشده است" };
    private readonly Label count = new() { AutoSize = true };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 60000 };
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private bool checking;

    public MainForm()
    {
        Text = "نوبت‌یار تثبیت هویت ویژه";
        Width = 1180; Height = 760; MinimumSize = new Size(900, 600);
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        BuildUi();
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        InitializeDatabase();
        LoadApplicants();
        timer.Tick += async (_, _) => await CheckSiteAsync();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(14) };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill };
        var title = new Label { Text = "نوبت‌یار تثبیت هویت ویژه", Font = new Font("Segoe UI", 19, FontStyle.Bold), AutoSize = true, Dock = DockStyle.Right };
        var site = new LinkLabel { Text = "باز کردن سامانه رسمی", AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(8, 14, 8, 0) };
        site.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo("http://ivsf.gsia.gov.af/appointment_form") { UseShellExecute = true });
        header.Controls.Add(title); header.Controls.Add(site); root.Controls.Add(header, 0, 0);

        var form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 3, Padding = new Padding(4) };
        for (int i = 0; i < 6; i++) form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 16.66f));
        for (int i = 0; i < 3; i++) form.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));
        AddField(form, "نام", nameBox, 0, 0); AddField(form, "تخلص", surnameBox, 1, 0);
        AddField(form, "نام پدر", fatherBox, 2, 0); AddField(form, "شماره تماس", phoneBox, 3, 0);
        AddField(form, "شماره سند خارجی", documentBox, 4, 0);
        var add = new Button { Text = "افزودن متقاضی", Dock = DockStyle.Fill, BackColor = Color.FromArgb(25, 105, 180), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        add.Click += (_, _) => AddApplicant();
        form.Controls.Add(add, 5, 0);
        var import = new Button { Text = "ورود CSV", Dock = DockStyle.Fill };
        import.Click += (_, _) => ImportCsv();
        form.Controls.Add(import, 5, 1);
        var export = new Button { Text = "خروجی CSV", Dock = DockStyle.Fill };
        export.Click += (_, _) => ExportCsv();
        form.Controls.Add(export, 4, 1);
        var delete = new Button { Text = "حذف انتخاب‌شده", Dock = DockStyle.Fill };
        delete.Click += (_, _) => DeleteSelected();
        form.Controls.Add(delete, 3, 1);
        var start = new Button { Text = "شروع پایش", Dock = DockStyle.Fill };
        start.Click += (_, _) => { timer.Start(); status.Text = "پایش فعال است؛ فاصله بررسی ۶۰ ثانیه"; _ = CheckSiteAsync(); };
        form.Controls.Add(start, 2, 1);
        var stop = new Button { Text = "توقف پایش", Dock = DockStyle.Fill };
        stop.Click += (_, _) => { timer.Stop(); status.Text = "پایش متوقف شد"; };
        form.Controls.Add(stop, 1, 1);
        var note = new Label { Text = "پایش فقط وضعیت دسترسی صفحه را بررسی می‌کند؛ ثبت نهایی، کپچا و تأییدهای سامانه باید از مسیر رسمی انجام شوند.", Dock = DockStyle.Fill, ForeColor = Color.DarkSlateGray, TextAlign = ContentAlignment.MiddleRight };
        form.Controls.Add(note, 0, 2); form.SetColumnSpan(note, 6);
        root.Controls.Add(form, 0, 1);

        grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.RightToLeft = RightToLeft.Yes;
        root.Controls.Add(grid, 0, 2);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(4, 12, 4, 0) };
        footer.Controls.Add(count); footer.Controls.Add(new Label { Text = "     " }); footer.Controls.Add(status);
        root.Controls.Add(footer, 0, 3);
    }

    private static void AddField(TableLayoutPanel panel, string label, TextBox box, int col, int row)
    {
        var p = new Panel { Dock = DockStyle.Fill };
        var l = new Label { Text = label, Dock = DockStyle.Top, Height = 24 };
        box.Dock = DockStyle.Top;
        p.Controls.Add(box); p.Controls.Add(l); panel.Controls.Add(p, col, row);
    }

    private void InitializeDatabase()
    {
        using var c = new SqliteConnection($"Data Source={dbPath}");
        c.Open();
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
    }

    private void AddApplicant()
    {
        if (new[] { nameBox.Text, surnameBox.Text, fatherBox.Text, phoneBox.Text, documentBox.Text }.Any(string.IsNullOrWhiteSpace))
        { MessageBox.Show("همه فیلدهای نمایش‌داده‌شده را تکمیل کنید."); return; }
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO applicants(name,surname,father_name,phone,foreign_document_number) VALUES($n,$s,$f,$p,$d)";
        cmd.Parameters.AddWithValue("$n", nameBox.Text.Trim()); cmd.Parameters.AddWithValue("$s", surnameBox.Text.Trim());
        cmd.Parameters.AddWithValue("$f", fatherBox.Text.Trim()); cmd.Parameters.AddWithValue("$p", phoneBox.Text.Trim());
        cmd.Parameters.AddWithValue("$d", documentBox.Text.Trim()); cmd.ExecuteNonQuery();
        foreach (var b in new[] { nameBox, surnameBox, fatherBox, phoneBox, documentBox }) b.Clear();
        LoadApplicants();
    }

    private void LoadApplicants()
    {
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT id AS شناسه,name AS نام,surname AS تخلص,father_name AS نام_پدر,phone AS تماس,foreign_document_number AS شماره_سند,status AS وضعیت,appointment_code AS کد_نوبت FROM applicants ORDER BY id DESC";
        using var reader = cmd.ExecuteReader(); var table = new System.Data.DataTable(); table.Load(reader);
        grid.DataSource = table; count.Text = $"تعداد پرونده‌ها: {table.Rows.Count} از ۴۰۰";
    }

    private void DeleteSelected()
    {
        if (grid.CurrentRow == null) return;
        var id = Convert.ToInt64(grid.CurrentRow.Cells["شناسه"].Value);
        if (MessageBox.Show("این پرونده حذف شود؟", "تأیید", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "DELETE FROM applicants WHERE id=$id"; cmd.Parameters.AddWithValue("$id", id); cmd.ExecuteNonQuery();
        LoadApplicants();
    }

    private void ImportCsv()
    {
        using var dlg = new OpenFileDialog { Filter = "CSV (*.csv)|*.csv" };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        int added = 0;
        foreach (var line in File.ReadLines(dlg.FileName).Skip(1))
        {
            var p = line.Split(',');
            if (p.Length < 5 || p.Take(5).Any(string.IsNullOrWhiteSpace)) continue;
            using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO applicants(name,surname,father_name,phone,foreign_document_number) VALUES($n,$s,$f,$p,$d)";
            string[] keys = ["$n", "$s", "$f", "$p", "$d"];
            for (int i=0;i<5;i++) cmd.Parameters.AddWithValue(keys[i], p[i].Trim());
            cmd.ExecuteNonQuery(); added++;
        }
        LoadApplicants(); MessageBox.Show($"{added} پرونده وارد شد.");
    }

    private void ExportCsv()
    {
        using var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "Applicants.csv" };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "SELECT name,surname,father_name,phone,foreign_document_number,status,appointment_code FROM applicants";
        using var r = cmd.ExecuteReader(); using var w = new StreamWriter(dlg.FileName, false, System.Text.Encoding.UTF8);
        w.WriteLine("نام,تخلص,نام پدر,تماس,شماره سند,وضعیت,کد نوبت");
        while (r.Read()) w.WriteLine(string.Join(",", Enumerable.Range(0, r.FieldCount).Select(i => Csv(r.IsDBNull(i) ? "" : r.GetString(i)))));
        MessageBox.Show("خروجی ذخیره شد.");
    }

    private static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    private async Task CheckSiteAsync()
    {
        if (checking) return; checking = true;
        try
        {
            using var response = await http.GetAsync("http://ivsf.gsia.gov.af/appointment_form", HttpCompletionOption.ResponseHeadersRead);
            status.Text = $"پاسخ سامانه: {(int)response.StatusCode} {response.StatusCode} | {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex) { status.Text = $"عدم دسترسی/خطا: {ex.GetType().Name} | {DateTime.Now:HH:mm:ss}"; }
        finally { checking = false; }
    }
}
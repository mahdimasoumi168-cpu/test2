using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;

namespace NobatYar;

public sealed class FormAssistantForm : Form
{
    private const string OfficialUrl = "https://ivsf.gsia.gov.af/appointment_form";
    private readonly string profilePath;
    private readonly WebView2 browser = new();
    private readonly Dictionary<string, Control> fields = new();
    private readonly Label state = new();

    private sealed record Field(string Name, string Caption, string Kind = "text", string[]? Options = null);
    private static readonly Field[] Definitions =
    [
        new("name","نام"), new("surname","تخلص"), new("fathers_name","نام پدر"),
        new("grandfathers_name","نام پدربزرگ"), new("mothers_name","نام مادر"),
        new("date_of_birth","تاریخ تولد (YYYY/MM/DD)"), new("gender","جنسیت","select",["Male","Female"]),
        new("occupation","وظیفه","select",["self-employed","skilledworker","Unemployed","other"]),
        new("religion","دین"), new("country","کشور محل تولد"), new("province","ولایت محل تولد"),
        new("city","شهر / ولسوالی محل تولد"), new("duration_of_residence_abroad","مدت زندگی در خارج"),
        new("last_return_date_to_afghanistan","تاریخ آخرین بازگشت","date"), new("current_residenced","سکونت فعلی"),
        new("Number_of_children","تعداد اعضای فامیل","number"), new("Ch_names","نام اعضای فامیل","multiline"),
        new("marital_status","حالت مدنی","select",["Married","Unmarried"]),
        new("mother_tongue","زبان مادری"), new("thumbprint","قوم"), new("phone_number","شماره تماس"),
        new("email_address","ایمیل","email"), new("post_address","آدرس پوستی"),
        new("team","محل ثبت‌نام","select",["team2","team3"]),
        new("team2_detail","نوع سند برای زاهدان","select",["foreign","other"]),
        new("team3_detail","نوع سند برای مشهد","select",["foreign","other"]),
        new("foreign_document_number","شماره سند خارجی")
    ];

    public FormAssistantForm(string id, Dictionary<string,string> initial)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NobatYar", "Profiles");
        Directory.CreateDirectory(folder);
        profilePath = Path.Combine(folder, $"profile-{id}.json");
        Text = "نوبت‌یار | تکمیل فرم رسمی تثبیت هویت";
        Width = 1000; Height = 700; MinimumSize = new Size(900, 620);
        StartPosition = FormStartPosition.CenterParent;
        RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
        BuildLayout(initial);
        Shown += async (_, _) => await InitializeBrowserAsync();
    }

    private void BuildLayout(Dictionary<string,string> initial)
    {
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterDistance = 620, FixedPanel = FixedPanel.Panel2, Panel2MinSize = 300, Panel1MinSize = 450 };
        Controls.Add(split);
        browser.Dock = DockStyle.Fill;
        split.Panel1.Controls.Add(browser);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        split.Panel2.Controls.Add(right);
        right.Controls.Add(new Label { Text = "اطلاعات کامل متقاضی", Dock = DockStyle.Top, Height = 38, Font = new Font("Segoe UI", 13, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight });

        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 112, FlowDirection = FlowDirection.RightToLeft };
        var open = new Button { Text = "بازکردن فرم رسمی", Width = 145, Height = 36 };
        open.Click += async (_, _) => await NavigateOfficialAsync();
        var fill = new Button { Text = "انتقال اطلاعات به فرم", Width = 165, Height = 36 };
        fill.Click += async (_, _) => await FillOfficialFormAsync();
        var save = new Button { Text = "ذخیره پیش‌نویس", Width = 130, Height = 36 };
        save.Click += (_, _) => SaveProfile();
        actions.Controls.AddRange([open, fill, save]);
        right.Controls.Add(actions);
        state.Dock = DockStyle.Bottom; state.Height = 42; state.TextAlign = ContentAlignment.MiddleRight;
        state.Text = "اطلاعات را وارد کنید و سپس انتقال دهید.";
        right.Controls.Add(state);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        right.Controls.Add(scroll);
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RightToLeft = RightToLeft.Yes, Padding = new Padding(3) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        scroll.Controls.Add(table);
        foreach (var def in Definitions)
        {
            var label = new Label { Text = def.Caption, Dock = DockStyle.Fill, AutoSize = true, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(2) };
            Control control = def.Kind switch
            {
                "select" => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, RightToLeft = RightToLeft.Yes },
                "multiline" => new TextBox { Multiline = true, Height = 58, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill },
                "date" => new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd", Dock = DockStyle.Fill },
                _ => new TextBox { Dock = DockStyle.Fill }
            };
            if (control is ComboBox cb)
            {
                cb.Items.Add("");
                if (def.Name == "team") cb.Items.AddRange(["team2 | زاهدان", "team3 | مشهد"]);
                else if (def.Name.EndsWith("_detail")) cb.Items.AddRange(["foreign | سند خارجی", "other | دیگر"]);
                else if (def.Options != null) cb.Items.AddRange(def.Options);
            }
            if (initial.TryGetValue(def.Name, out var value) && control is TextBox tb) tb.Text = value;
            fields[def.Name] = control;
            table.Controls.Add(label, 0, table.RowCount);
            table.Controls.Add(control, 1, table.RowCount);
            table.RowCount++;
        }
        LoadProfileIfExists();
    }

    private async Task InitializeBrowserAsync()
    {
        try
        {
            await browser.EnsureCoreWebView2Async();
            browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            await NavigateOfficialAsync();
        }
        catch (Exception ex)
        {
            state.Text = "مرورگر داخلی راه‌اندازی نشد: " + ex.Message;
            MessageBox.Show("برای استفاده از مرورگر داخلی، Microsoft Edge WebView2 Runtime لازم است.\n" + ex.Message);
        }
    }

    private async Task NavigateOfficialAsync()
    {
        if (browser.CoreWebView2 == null) return;
        browser.Source = new Uri(OfficialUrl);
        state.Text = "در حال بازکردن سامانه رسمی...";
        await Task.Delay(1200);
        state.Text = "فرم اصلی در سمت چپ باز شده است.";
    }

    private async Task FillOfficialFormAsync()
    {
        if (browser.CoreWebView2 == null) { MessageBox.Show("ابتدا منتظر بارگذاری سامانه بمانید."); return; }
        var values = new Dictionary<string,string>();
        foreach (var item in fields)
        {
            var value = item.Value switch
            {
                TextBox tb => tb.Text.Trim(),
                ComboBox cb => SelectedValue(cb),
                DateTimePicker dp => dp.Value.ToString("yyyy-MM-dd"),
                _ => ""
            };
            if (!string.IsNullOrWhiteSpace(value)) values[item.Key] = value;
        }
        var json = JsonSerializer.Serialize(values);
        var script = """
        (function(values) {
          const form = document.querySelector('form.appointment-form');
          if (!form) return 'FORM_NOT_FOUND';
          for (const [name, value] of Object.entries(values)) {
            const el = form.querySelector('[name="' + CSS.escape(name) + '"]');
            if (!el || el.type === 'file' || el.type === 'hidden') continue;
            el.value = value;
            el.dispatchEvent(new Event('input', {bubbles:true}));
            el.dispatchEvent(new Event('change', {bubbles:true}));
          }
          if (typeof window.showSubOptions === 'function') window.showSubOptions();
          return 'OK';
        })
        """ + "(" + json + ");";
        var result = await browser.CoreWebView2.ExecuteScriptAsync(script);
        if (result.Contains("FORM_NOT_FOUND")) { state.Text = "فرم اصلی شناسایی نشد؛ صفحه سامانه را بررسی کنید."; return; }
        state.Text = "اطلاعات متنی منتقل شد؛ فایل تذکره را در خود سامانه انتخاب کنید.";
        MessageBox.Show("اطلاعات متنی به فرم اصلی منتقل شد.\n\n۱) تصویر تذکره را در فیلد بارگذاری انتخاب کنید.\n۲) اطلاعات را بازبینی کنید.\n۳) CAPTCHA را شخصاً تکمیل کنید.\n۴) ارسال نهایی فقط با اقدام شما انجام می‌شود.", "انتقال اطلاعات");
    }

    private static string SelectedValue(ComboBox cb)
    {
        return NormalizeOption(cb.SelectedItem?.ToString() ?? "");
    }

    private static string NormalizeOption(string value)
    {
        return value.Contains(" | ", StringComparison.Ordinal) ? value.Split(" | ")[0] : value;
    }

    private void SaveProfile()
    {
        var values = fields.ToDictionary(x => x.Key, x => x.Value switch
        {
            TextBox tb => tb.Text,
            ComboBox cb => SelectedValue(cb),
            DateTimePicker dp => dp.Value.ToString("yyyy-MM-dd"),
            _ => ""
        });
        File.WriteAllText(profilePath, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
        state.Text = "پیش‌نویس روی همین رایانه ذخیره شد.";
    }

    private void LoadProfileIfExists()
    {
        if (!File.Exists(profilePath)) return;
        try
        {
            var values = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(profilePath));
            if (values == null) return;
            foreach (var item in values)
            {
                if (!fields.TryGetValue(item.Key, out var control)) continue;
                if (control is TextBox tb) tb.Text = item.Value;
                else if (control is ComboBox cb)
                {
                    for (int i = 0; i < cb.Items.Count; i++)
                    {
                        if (NormalizeOption(cb.Items[i]?.ToString() ?? "") == item.Value) { cb.SelectedIndex = i; break; }
                    }
                }
                else if (control is DateTimePicker dp && DateTime.TryParse(item.Value, out var date)) dp.Value = date;
            }
            state.Text = "پیش‌نویس ذخیره‌شده بارگذاری شد.";
        }
        catch { state.Text = "خواندن پیش‌نویس قبلی ناموفق بود."; }
    }
}

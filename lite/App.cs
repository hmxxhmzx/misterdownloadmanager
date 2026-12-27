// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

sealed class App : Form {
    static readonly string language = CultureInfo.CurrentUICulture.Name;
    static string T(string cn, string en) {
        return language == "zh-CN" || language == "zh-SG" || language.StartsWith("zh-Hans") ? cn : en;
    }
    const string Settings = @"HKEY_CURRENT_USER\Software\MDMLite";
    readonly NotifyIcon tray = new NotifyIcon();
    readonly TextBox input = new TextBox { Dock = DockStyle.Fill };
    readonly ListView tasks = new ListView { Dock = DockStyle.Fill, View = View.Details,
        FullRowSelect = true, GridLines = false, BorderStyle = BorderStyle.None };
    int active;

    [STAThread]
    static void Main(string[] args) {
        if (Bridge.Native(args)) return;
        bool first;
        using (var mutex = new Mutex(true, Bridge.Pipe, out first)) {
            if (!first) {
                try { Bridge.ShowList(); } catch (Exception) {}
                return;
            }
            ServicePointManager.DefaultConnectionLimit = 64;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var app = new App()) {
                try { Bridge.Register(true); }
                catch (Exception) { MessageBox.Show(T("无法注册开机启动或 Chrome 接管。", "Startup or Chrome registration failed.")); }
                var handle = app.Handle;
                new Thread(() => Bridge.Listen(app, app.Receive)) { IsBackground = true }.Start();
                if (args.Length == 0) app.OpenList();
                Application.Run();
            }
        }
    }

    App() {
        Text = "MDM Lite";
        Font = new Font("Segoe UI", 10);
        MinimumSize = new Size(640, 360);
        Size = new Size(760, 460);
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(16);
        BackColor = Color.White;
        Icon = SystemIcons.Application;
        var bar = new Panel { Dock = DockStyle.Top, Height = 46 };
        var add = new Button { Text = T("添加下载", "Add download"), Dock = DockStyle.Right,
            Width = 140, BackColor = Color.FromArgb(0, 94, 162), ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat };
        add.Click += async delegate { await ReceiveManual(input.Text.Trim()); };
        AcceptButton = add;
        bar.Controls.Add(input);
        bar.Controls.Add(add);
        bar.Padding = new Padding(0, 3, 0, 10);
        tasks.Columns.Add(T("文件名", "File"), 320);
        tasks.Columns.Add(T("已下载", "Downloaded"), 145);
        tasks.Columns.Add(T("状态", "Status"), 210);
        Controls.Add(tasks);
        Controls.Add(bar);
        FormClosing += (s,e) => {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add(T("任务列表", "Downloads"), null, (s,e) => OpenList());
        menu.Items.Add(T("取消注册并退出", "Unregister and exit"), null, (s,e) => Quit(true));
        menu.Items.Add(T("退出", "Exit"), null, (s,e) => Quit(false));
        tray.ContextMenuStrip = menu;
        tray.Text = Text;
        tray.Icon = Icon;
        tray.DoubleClick += (s,e) => OpenList();
        tray.Visible = true;
    }

    void OpenList() {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        input.Focus();
    }

    void Quit(bool remove) {
        if (active > 0) {
            MessageBox.Show(T("请先完成或取消下载。", "Finish or cancel active downloads first."));
            return;
        }
        if (remove) {
            try {
                Bridge.Register(false);
                Registry.CurrentUser.DeleteSubKey(@"Software\MDMLite", false);
            } catch (Exception) { MessageBox.Show(T("清理失败", "Cleanup failed")); return; }
        }
        tray.Dispose();
        Application.ExitThread();
    }

    static string SafeName(string name) {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Replace('\u202e', '_').Trim().Trim('.');
        return name.Length == 0 || name.Length > 200 ? "download.bin" : name;
    }

    Task Receive(ChromeJob chrome) {
        if (chrome == null) { OpenList(); return Task.FromResult(0); }
        return Save(null, chrome.Host, chrome.Name, chrome);
    }

    async Task ReceiveManual(string url) {
        if (!Transfer.Valid(url)) { MessageBox.Show(T("请输入 HTTP 或 HTTPS 链接。", "Enter an HTTP or HTTPS URL.")); return; }
        var uri = new Uri(url);
        await Save(url, uri.IdnHost, Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath)), null);
    }

    async Task Save(string url, string host, string name, ChromeJob chrome) {
        string folder = Registry.GetValue(Settings, "Folder", "") as string;
        using (var save = new SaveFileDialog {
            Title = T("保存下载", "Save download") + " · " + host,
            InitialDirectory = Directory.Exists(folder) ? folder : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            FileName = SafeName(name), AddExtension = false, RestoreDirectory = true,
            OverwritePrompt = false, Filter = T("所有文件|*.*", "All files|*.*")
        }) {
            do {
                if (save.ShowDialog() != DialogResult.OK) {
                    if (chrome != null) chrome.Reply("cancel");
                    return;
                }
                if (!File.Exists(save.FileName)) break;
                MessageBox.Show(T("文件已存在，请换一个名称。", "File exists. Choose another name."));
            } while (true);
            Registry.SetValue(Settings, "Folder", Path.GetDirectoryName(save.FileName));
            if (input.Text.Trim() == url) input.Clear();
            await Download(url, save.FileName, chrome);
        }
    }

    async Task Download(string url, string path, ChromeJob chrome) {
        active++;
        var job = new Transfer();
        var row = tasks.Items.Add(Path.GetFileName(path));
        var amount = row.SubItems.Add("");
        var status = row.SubItems.Add(T("正在连接", "Connecting"));
        var window = new Form { Text = row.Text, Font = Font, ClientSize = new Size(480, 132),
            StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, Padding = new Padding(16) };
        var detail = new Label { Dock = DockStyle.Top, Height = 30, Text = status.Text };
        var progress = new ProgressBar { Dock = DockStyle.Top, Height = 18 };
        var cancel = new Button { Dock = DockStyle.Bottom, Height = 34, Text = T("取消下载", "Cancel download") };
        window.Controls.AddRange(new Control[] { progress, detail, cancel });
        row.Tag = window;
        window.FormClosing += (s,e) => {
            if (row.Tag != null && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; window.Hide(); }
        };
        using (var source = new CancellationTokenSource())
        using (var timer = new System.Windows.Forms.Timer { Interval = 300 }) {
            cancel.Click += (s,e) => {
                source.Cancel();
                if (chrome != null) {
                    try { chrome.Reply("cancel"); }
                    catch (IOException) {}
                }
            };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            timer.Tick += delegate {
                long done = Interlocked.Read(ref job.Done), size = Interlocked.Read(ref job.Total);
                progress.Style = size > 0 ? ProgressBarStyle.Blocks : ProgressBarStyle.Marquee;
                progress.Value = size > 0 ? (int)Math.Min(100, 100.0 * done / size) : 0;
                amount.Text = (done / 1048576.0).ToString("N2") + " MiB";
                status.Text = (size > 0 ? progress.Value + "%   " : "") +
                    (done / 1048576.0 / clock.Elapsed.TotalSeconds).ToString("N2") + " MiB/s";
                detail.Text = amount.Text + "     " + status.Text;
            };
            window.Show();
            timer.Start();
            try {
                if (chrome == null) await Task.Run(() => job.Run(url, path, source.Token));
                else {
                    await Task.Run(() => chrome.Run(path, job, source.Token));
                    chrome.Reply("done");
                }
                amount.Text = job.Done.ToString("N0") + " B";
                status.Text = T("已完成", "Complete");
            } catch (Exception ex) {
                status.Text = source.IsCancellationRequested ? T("已取消", "Cancelled") :
                    T("失败 · ", "Failed · ") + ex.GetType().Name;
                if (!source.IsCancellationRequested) {
                    if (chrome != null) {
                        try { chrome.Reply("fallback"); } catch (IOException) {}
                        status.Text = T("请检查 Chrome 下载记录", "Check Chrome downloads");
                    }
                    MessageBox.Show(row.Text + "\n" + status.Text, Text);
                }
            } finally {
                timer.Stop();
                row.Tag = null;
                window.Dispose();
                active--;
            }
        }
    }

    protected override void OnLoad(EventArgs e) {
        base.OnLoad(e);
        tasks.DoubleClick += delegate {
            if (tasks.SelectedItems.Count == 0) return;
            var dialog = tasks.SelectedItems[0].Tag as Form;
            if (dialog != null) { dialog.Show(); dialog.Activate(); }
        };
    }
}

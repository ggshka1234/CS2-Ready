using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

[assembly: AssemblyTitle("CS2 Ready")]
[assembly: AssemblyProduct("CS2 Ready")]
[assembly: AssemblyVersion("1.0.0.0")]

internal class Ready : Form
{
    static readonly Dictionary<string, string> Apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
        {"chrome", "Google Chrome"}, {"msedge", "Microsoft Edge"},
        {"Яндекс Музыка", "Яндекс Музыка"}, {"lgc", "Lesta Game Center"},
        {"Telegram", "Telegram Desktop"}, {"Zona", "Zona"},
        {"uTorrent", "µTorrent"}, {"utweb", "µTorrent Web"},
        {"ChatGPT", "ChatGPT / Codex"}
    };
    const string VmName = "qemu-system-x86_64";
    const string AdbHash = "BAE5CE98846B19CAA74A34900850CAA8B21D01976932B2AD83BAEB5DE5651AEE";
    readonly int session = Process.GetCurrentProcess().SessionId;
    readonly ListView list = new ListView();
    readonly Label status = new Label();
    readonly Button close = new Button();
    readonly Button refresh = new Button();
    readonly Timer timer = new Timer { Interval = 5000 };
    List<Process> snapshot = new List<Process>();
    List<Process> pending = new List<Process>();
    bool force;
    bool emulatorSkipped;

    static string EmulatorFolder(Process process)
    {
        string path = process.MainModule.FileName;
        const string suffix = @"\offm\.setup\sdk\emulator\bin\qemu-system-x86_64.exe";
        return path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(Path.GetDirectoryName(path)) : null;
    }

    static bool Running(Process process)
    {
        try { return !process.HasExited; }
        catch (Exception) { return false; }
    }

    List<Process> FindApps()
    {
        var result = new List<Process>();
        foreach (var name in Apps.Keys.Concat(new [] { VmName })) {
            foreach (var p in Process.GetProcessesByName(name)) {
                try {
                    if (p.SessionId == session && (name != VmName || EmulatorFolder(p) != null)) {
                        // Retain a handle to the original process across both confirmations.
                        var handle = p.Handle;
                        if (Running(p)) {
                            result.Add(p);
                            continue;
                        }
                    }
                } catch (System.ComponentModel.Win32Exception) { }
                  catch (InvalidOperationException) { }
                p.Dispose();
            }
        }
        return result;
    }

    static bool ShutdownEmulator(Process vm)
    {
        string folder = EmulatorFolder(vm);
        if (folder == null) return false;
        string adb = Path.Combine(Path.GetDirectoryName(folder), "platform-tools", "adb.exe");
        using (var file = File.OpenRead(adb))
        using (var sha = SHA256.Create()) {
            if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") != AdbHash) return false;
            using (var child = new ManagementObject("Win32_Process.Handle='" + vm.Id + "'"))
            using (var parent = new ManagementObject("Win32_Process.Handle='" + child["ParentProcessId"] + "'")) {
                string launcher = Path.Combine(folder, "emulator.exe");
                if (!String.Equals((string)parent["ExecutablePath"], launcher, StringComparison.OrdinalIgnoreCase))
                    return false;
                var match = Regex.Match((string)parent["CommandLine"], @"(?:^|\s)-port\s+(\d{4})(?:\s|$)");
                if (!match.Success || !Running(vm)) return false;
                int port = Int32.Parse(match.Groups[1].Value);
                if (port < 5554 || port > 5682 || port % 2 != 0) return false;
                var start = new ProcessStartInfo(adb, "-s emulator-" + port + " emu kill") {
                    WorkingDirectory = Path.GetDirectoryName(adb), UseShellExecute = false, CreateNoWindow = true
                };
                using (var proc = Process.Start(start)) {
                    return proc.WaitForExit(3000) && proc.ExitCode == 0;
                }
            }
        }
    }

    Ready()
    {
        Text = "CS2 Ready";
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(552, 534);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Color.FromArgb(245, 247, 250);
        ForeColor = Color.FromArgb(24, 35, 54);
        var title = new Label { Text = "Подготовка к CS2", Font = new Font("Segoe UI", 18, FontStyle.Bold),
            Location = new Point(20, 15), AutoSize = true };
        var intro = new Label { Text = "Снимите галочки с программ, которые хотите оставить.",
            Location = new Point(22, 61), Size = new Size(510, 26) };
        list.SetBounds(24, 95, 504, 272);
        list.View = View.Details;
        list.CheckBoxes = true;
        list.FullRowSelect = true;
        list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        list.Columns.Add("Программа", 316);
        list.Columns.Add("Память, МБ", 150, HorizontalAlignment.Right);
        list.ItemChecked += delegate { UpdateButton(); };
        status.SetBounds(23, 381, 510, 72);
        refresh.SetBounds(24, 466, 130, 44);
        refresh.Text = "Обновить";
        refresh.Click += delegate { Reload(); };
        close.SetBounds(176, 466, 352, 44);
        close.FlatStyle = FlatStyle.Flat;
        close.FlatAppearance.BorderSize = 0;
        close.ForeColor = Color.White;
        close.Click += delegate { ApplySelection(); };
        Controls.AddRange(new Control[] { title, intro, list, status, refresh, close });
        timer.Tick += delegate {
            timer.Stop();
            refresh.Enabled = true;
            Reload();
            var alive = pending.Where(Running).Where(p => p.ProcessName != VmName).ToList();
            if (alive.Count > 0) {
                force = true;
                Display(alive, false);
                status.Text = "Эти программы остались в фоне или ждут ответа. Проверьте их окна. Для принудительного завершения отметьте нужные строки.";
            } else {
                status.Text = "Список обновлён. Проверьте, какие программы ещё работают.";
            }
            if (emulatorSkipped || pending.Any(p => Running(p) && p.ProcessName == VmName))
                status.Text += "\r\nПроверьте эмулятор offm вручную.";
            foreach (var process in pending) process.Dispose();
            pending.Clear();
        };
        Reload();
    }

    void Reload()
    {
        force = false;
        foreach (var p in snapshot) p.Dispose();
        snapshot = FindApps();
        Display(snapshot, true);
        status.Text = list.Items.Count == 0 ? "Программы из списка закрытия не найдены." :
            "Сохраните работу. Закроются все окна отмеченных приложений. Загрузки, звонки и задачи Codex могут прерваться.";
    }

    void Display(List<Process> processes, bool check)
    {
        list.Items.Clear();
        foreach (var group in processes.Where(Running).GroupBy(p => p.ProcessName)) {
            string label = group.Key == VmName ? "Android-эмулятор offm" : Apps[group.Key];
            long bytes = 0;
            foreach (var p in group) {
                try { bytes += p.WorkingSet64; } catch (InvalidOperationException) { }
            }
            var item = new ListViewItem(label) { Tag = group.ToList() };
            item.SubItems.Add((bytes / 1048576.0).ToString("N0"));
            list.Items.Add(item);
            item.Checked = check;
        }
        UpdateButton();
    }

    void UpdateButton()
    {
        close.Enabled = refresh.Enabled && list.CheckedItems.Count > 0;
        close.Text = force ? "Завершить принудительно" : "Закрыть отмеченные";
        close.BackColor = force ? Color.Firebrick : Color.FromArgb(22, 77, 184);
    }

    void ApplySelection()
    {
        var selected = list.CheckedItems.Cast<ListViewItem>().ToList();
        string labels = String.Join("\r\n", selected.Select(row => "• " + row.Text));
        string question = force ? "Завершить принудительно? Несохранённые данные могут быть потеряны."
                                : "Запросить закрытие всех окон этих программ?";
        if (MessageBox.Show(this, question + "\r\n\r\n" + labels, Text, MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        emulatorSkipped = false;
        refresh.Enabled = close.Enabled = list.Enabled = false;
        status.Text = "Проверяю, какие программы завершились…";
        status.Refresh();
        foreach (var p in selected.SelectMany(row => (List<Process>)row.Tag)) {
            if (!Running(p)) continue;
            try {
                if (p.ProcessName == VmName) {
                    emulatorSkipped = true;
                    emulatorSkipped = !ShutdownEmulator(p);
                } else if (force) {
                    p.Kill();
                } else {
                    p.CloseMainWindow();
                }
            } catch (Exception ex) { Trace.WriteLine(ex.Message); }
            pending.Add(p);
            snapshot.Remove(p);
        }
        list.Enabled = true;
        timer.Start();
    }

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var window = new Ready()) {
            if (args.Contains("--preview")) {
                Console.WriteLine(String.Join(", ", window.list.Items.Cast<ListViewItem>().Select(row => row.Text)));
                return;
            }
            Application.Run(window);
        }
    }
}
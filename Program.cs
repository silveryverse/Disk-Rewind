using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace DiskRewind;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = new Mutex(true, @"Local\DiskRewind", out bool firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show("Disk Rewind is already running. Open it from the system tray.", "Disk Rewind");
            return;
        }

        ApplicationConfiguration.Initialize();
        string root = Path.GetPathRoot(Environment.SystemDirectory)!;
        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskRewind");
        Application.Run(new RewindWindow(root, directory));
    }
}

internal sealed class RewindWindow : Form
{
    private readonly string _systemRoot;
    private readonly string _dataDirectory;
    private readonly ComboBox _drive = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = 80, AccessibleName = "Drive"
    };
    private readonly Label _summary = new() { AutoSize = true, Font = new Font("Segoe UI", 16) };
    private readonly Label _details = new() { AutoSize = true };
    private readonly Button _scan = new() { Text = "Scan now", AutoSize = true };
    private readonly Button _open = new() { Text = "Open in Explorer", AutoSize = true };
    private readonly Button _recycle = new() { Text = "Move to Recycle Bin", AutoSize = true, Enabled = false };
    private readonly ListView _files = MakeList();
    private readonly ListView _folders = MakeList();
    private readonly FreeSpaceChart _chart = new() { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 8) };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3600000 };
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private bool _busy;
    private bool _exit;

    public RewindWindow(string systemRoot, string dataDirectory)
    {
        _systemRoot = systemRoot;
        _dataDirectory = dataDirectory;
        Text = "Disk Rewind";
        Font = new Font("Segoe UI", 10);
        MinimumSize = new Size(560, 440);
        ClientSize = new Size(800, 585);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = SystemIcons.Application;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 5
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 145));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _details.Margin = new Padding(3, 6, 3, 12);
        layout.Controls.Add(_summary, 0, 0);
        layout.Controls.Add(_details, 0, 1);
        layout.Controls.Add(_chart, 0, 2);
        AddTab("Files", _files);
        AddTab("Folders", _folders);
        layout.Controls.Add(_tabs, 0, 3);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var driveLabel = new Label { Text = "Drive", AutoSize = true, Margin = new Padding(3, 7, 3, 0) };
        RefreshDrives(systemRoot);
        var coffee = new Button { Text = "Buy me a coffee", AutoSize = true };
        coffee.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://buymeacoffee.com/silveryverse")
                {
                    UseShellExecute = true
                });
            }
            catch (Win32Exception error)
            {
                MessageBox.Show(this, error.Message, "Could not open the support page",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        actions.Controls.AddRange([driveLabel, _drive, _scan, _open, _recycle, coffee]);
        layout.Controls.Add(actions, 0, 4);
        Controls.Add(layout);

        _open.Enabled = false;
        _chart.ScanSelected += point => ShowReport((string)_drive.SelectedItem!, point);
        _scan.Click += async (_, _) => await RefreshReport(scan: true);
        _drive.DropDown += (_, _) => RefreshDrives((string)_drive.SelectedItem!);
        _drive.SelectionChangeCommitted += async (_, _) =>
        {
            _chart.ShowScans([]);
            Fill(_files, []);
            Fill(_folders, []);
            await RefreshReport(scan: false);
        };
        _open.Click += (_, _) => OpenSelection();
        _recycle.Click += (_, _) => RecycleSelection();
        _tabs.SelectedIndexChanged += (_, _) => UpdateOpenButton();
        _timer.Tick += async (_, _) => await RefreshReport(scan: true);
        _menu.Items.Add("Open Disk Rewind", null, (_, _) => RestoreWindow());
        _menu.Items.Add("Exit", null, (_, _) => { _exit = true; Close(); });
        _tray = new NotifyIcon { Icon = Icon, Text = "Disk Rewind", Visible = true, ContextMenuStrip = _menu };
        _tray.DoubleClick += (_, _) => RestoreWindow();
        Shown += async (_, _) => await RefreshReport(scan: false);
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        FormClosing += (_, e) =>
        {
            if (_exit || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
        };
        FormClosed += (_, _) =>
        {
            _tray.Dispose();
            _menu.Dispose();
            _timer.Dispose();
        };
    }

    private void AddTab(string title, ListView list)
    {
        var tab = new TabPage(title);
        tab.Controls.Add(list);
        _tabs.TabPages.Add(tab);
        list.SelectedIndexChanged += (_, _) => UpdateOpenButton();
        list.DoubleClick += (_, _) => OpenSelection();
    }

    private static ListView MakeList()
    {
        var list = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false
        };
        list.Columns.Add("Growth", 108);
        list.Columns.Add("Path", 620);
        return list;
    }

    private void RefreshDrives(string selected)
    {
        string[] roots = DriveInfo.GetDrives()
            .Where(IsScannable)
            .Select(drive => drive.Name)
            .Append(_systemRoot)
            .Append(selected)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (_drive.Items.Cast<string>().SequenceEqual(roots)) return;
        _drive.Items.Clear();
        _drive.Items.AddRange(roots);
        _drive.SelectedItem = selected;
    }

    private static bool IsScannable(DriveInfo drive)
    {
        try
        {
            return drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady &&
                string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private History HistoryFor(string root)
    {
        // Preserve the system drive's original snapshot location.
        if (string.Equals(root, _systemRoot, StringComparison.OrdinalIgnoreCase))
            return new History(_dataDirectory);

        var volumeName = new StringBuilder(50);
        if (!GetVolumeNameForVolumeMountPoint(root, volumeName, volumeName.Capacity))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        string volumePath = volumeName.ToString();
        int idStart = volumePath.IndexOf('{');
        var volumeId = Guid.Parse(volumePath.AsSpan(idStart, 38));
        string directory = Path.Combine(_dataDirectory, "Drives", volumeId.ToString("N"), root[..1]);
        return new History(directory, _dataDirectory);
    }

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW",
        CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder volumeName,
        int capacity);

    private async Task RefreshReport(bool scan)
    {
        if (_busy) return;
        string root = (string)_drive.SelectedItem!;
        _busy = true;
        _scan.Enabled = false;
        _drive.Enabled = false;
        _chart.Enabled = false;
        UpdateOpenButton();
        _details.Text = scan ? $"Scanning {root}…" : $"Reading scan history for {root}…";
        _timer.Stop();
        try
        {
            var points = await Task.Run(() =>
            {
                var history = HistoryFor(root);
                return scan ? history.Scan(root) : history.Read();
            });
            _chart.ShowScans(points);
            if (points.Length == 0) ShowReport(root, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or NotSupportedException)
        {
            _summary.Text = "Could not read the disk report";
            _details.Text = error.Message;
        }
        finally
        {
            _busy = false;
            _scan.Enabled = true;
            _drive.Enabled = true;
            _chart.Enabled = true;
            UpdateOpenButton();
            _timer.Start();
        }
    }

    private void ShowReport(string root, ScanPoint? point)
    {
        var report = point?.Report;
        if (report?.Since is { } since)
        {
            long free = report.FreeChange;
            _summary.Text = free == 0
                ? $"{root} free space held steady"
                : $"{root} {(free < 0 ? "lost" : "gained")} {SizeText(Math.Abs(free))} of free space";
            long unexplained = -free - report.TrackedGrowth;
            _details.Text = $"Since {since.ToLocalTime():MMM d, h:mm tt}  ·  " +
                $"Tracked usage {SignedSize(report.TrackedGrowth)}  ·  Unattributed {SignedSize(unexplained)}";
        }
        else
        {
            _summary.Text = $"Track free space on {root}";
            _details.Text = point is null
                ? "Choose Scan now to save a baseline."
                : "Baseline scan. Choose a later point to see what changed.";
        }
        if (report?.Unreadable > 0)
            _details.Text += $"  ·  {report.Unreadable:N0} unreadable folders";
        Fill(_files, report?.Files ?? []);
        Fill(_folders, report?.Folders ?? []);
    }

    private static void Fill(ListView list, Change[] changes)
    {
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var change in changes)
            list.Items.Add(new ListViewItem([SignedSize(change.Bytes), change.Path]) { Tag = change.Path });
        list.EndUpdate();
    }

    private ListView ActiveList => _tabs.SelectedIndex == 0 ? _files : _folders;
    private void UpdateOpenButton()
    {
        bool selected = ActiveList.SelectedItems.Count == 1;
        _open.Enabled = selected;
        _recycle.Enabled = selected && !_busy && _chart.IsLatestSelected;
    }

    private void RecycleSelection()
    {
        if (_busy || !_chart.IsLatestSelected || ActiveList.SelectedItems.Count != 1) return;
        var row = ActiveList.SelectedItems[0];
        string path = (string)row.Tag!;
        bool folder = ActiveList == _folders;
        _timer.Stop();
        try
        {
            string question = folder
                ? "Move this entire folder and everything in it to the Recycle Bin?"
                : "Move this file to the Recycle Bin?";
            var answer = MessageBox.Show(this, question + "\n\n" + path, "Disk Rewind",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.Directory) != folder ||
                attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("The selected path changed type or now points to a link.");
            for (var parent = Directory.GetParent(path); parent is not null; parent = parent.Parent)
            {
                if (File.GetAttributes(parent.FullName).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("A parent folder now points to a link.");
            }
            if (folder && Path.GetPathRoot(path) == path)
                throw new IOException("A drive root cannot be moved to the Recycle Bin.");
            if (!RecycleBin.Move(path, Handle)) return;
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException("Windows left the selected path in place.");

            foreach (var list in new[] { _files, _folders })
            {
                foreach (var item in list.Items.Cast<ListViewItem>().ToArray())
                {
                    string itemPath = (string)item.Tag!;
                    if (string.Equals(path, itemPath, StringComparison.Ordinal) ||
                        (folder && itemPath.StartsWith(Path.TrimEndingDirectorySeparator(path) + "\\",
                            StringComparison.Ordinal)))
                        item.Remove();
                }
            }
            _details.Text = "Moved to the Recycle Bin. Run a new scan to refresh the report.";
            UpdateOpenButton();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException)
        {
            MessageBox.Show(this, error.Message, "Could not move the selected item",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _timer.Start();
        }
    }

    private void OpenSelection()
    {
        if (ActiveList.SelectedItems.Count == 0) return;
        string path = (string)ActiveList.SelectedItems[0].Tag!;
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            _details.Text = "This path has moved or been removed since the scan.";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe",
                Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            _details.Text = error.Message;
        }
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private static string SignedSize(long bytes) => (bytes >= 0 ? "+" : "−") + SizeText(Math.Abs(bytes));

    internal static string SizeText(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.##} {units[unit]}";
    }
}

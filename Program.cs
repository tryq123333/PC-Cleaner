using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

namespace PCCleaner;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    private readonly Label cleanStatus = MakeStatus();
    private readonly Label analyzeStatus = MakeStatus();
    private readonly Label duplicateStatus = MakeStatus();
    private readonly DataGridView cleanGrid = MakeGrid();
    private readonly DataGridView bigFilesGrid = MakeGrid();
    private readonly DataGridView foldersGrid = MakeGrid();
    private readonly DataGridView duplicateGrid = MakeGrid();
    private readonly BindingList<CleanupItem> cleanRows = new();
    private readonly BindingList<FileRow> bigFileRows = new();
    private readonly BindingList<FolderRow> folderRows = new();
    private readonly BindingList<DuplicateRow> duplicateRows = new();
    private readonly TextBox analyzePath = new() { Width = 430 };
    private readonly TextBox duplicatePath = new() { Width = 430 };
    private CancellationTokenSource? scanCts;
    private bool busy;

    public MainForm()
    {
        Text = "PC 清理助手";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(900, 620);
        Size = new Size(1120, 760);
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.FromArgb(246, 248, 251);

        BuildCleanTab();
        BuildAnalyzerTab();
        BuildDuplicateTab();
        tabs.TabPages.Add(new TabPage("使用说明") { BackColor = Color.White, Controls = { BuildHelpPanel() } });
        Controls.Add(tabs);
    }

    private void BuildCleanTab()
    {
        var page = new TabPage("垃圾清理") { BackColor = Color.White, Padding = new Padding(12) };
        var header = new Label
        {
            Text = "清理可安全重建的临时文件和缓存",
            Dock = DockStyle.Top,
            Height = 34,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 55, 85)
        };
        var note = new Label
        {
            Text = "只列出临时文件、浏览器缓存和应用缓存；不会主动清理浏览记录、Cookie、密码、下载文件或个人文档。",
            Dock = DockStyle.Top,
            Height = 42,
            ForeColor = Color.FromArgb(90, 100, 115)
        };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight };
        var scan = MakeButton("扫描可清理项目", 150);
        var clean = MakeButton("清理已勾选项目", 150, true);
        scan.Click += async (_, _) => await ScanCleanupAsync();
        clean.Click += async (_, _) => await CleanSelectedAsync();
        bar.Controls.Add(scan);
        bar.Controls.Add(clean);
        bar.Controls.Add(new Label { Text = "  先扫描、检查清单，再点击清理。被程序占用的文件会自动跳过。", AutoSize = true, Padding = new Padding(6, 10, 0, 0), ForeColor = Color.DimGray });
        ConfigureGrid(cleanGrid,
            ("Selected", "清理", 55, true),
            ("Category", "类型", 125, false),
            ("SizeText", "可释放空间", 110, false),
            ("Target", "位置", 300, false),
            ("Description", "说明", 330, false));
        cleanGrid.DataSource = cleanRows;
        cleanGrid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (cleanGrid.IsCurrentCellDirty) cleanGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        cleanStatus.Dock = DockStyle.Bottom;
        cleanStatus.Height = 30;
        page.Controls.Add(cleanGrid);
        page.Controls.Add(cleanStatus);
        page.Controls.Add(bar);
        page.Controls.Add(note);
        page.Controls.Add(header);
        tabs.TabPages.Add(page);
    }

    private void BuildAnalyzerTab()
    {
        var page = new TabPage("磁盘空间分析") { BackColor = Color.White, Padding = new Padding(12) };
        var header = new Label
        {
            Text = "找出占用空间最大的文件和文件夹",
            Dock = DockStyle.Top,
            Height = 34,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 55, 85)
        };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, WrapContents = false };
        analyzePath.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        analyzePath.Margin = new Padding(3, 8, 3, 3);
        var browse = MakeButton("选择目录", 95);
        var scan = MakeButton("开始分析", 110, true);
        var cancel = MakeButton("取消", 75);
        browse.Click += (_, _) => BrowseInto(analyzePath);
        scan.Click += async (_, _) => await AnalyzeAsync();
        cancel.Click += (_, _) => scanCts?.Cancel();
        bar.Controls.Add(analyzePath);
        bar.Controls.Add(browse);
        bar.Controls.Add(scan);
        bar.Controls.Add(cancel);

        var subTabs = new TabControl { Dock = DockStyle.Fill };
        ConfigureGrid(bigFilesGrid,
            ("Name", "文件名", 210, false),
            ("SizeText", "大小", 100, false),
            ("Path", "完整路径", 600, false));
        ConfigureGrid(foldersGrid,
            ("Name", "文件夹", 220, false),
            ("SizeText", "占用空间", 120, false),
            ("Path", "位置", 570, false));
        bigFilesGrid.DataSource = bigFileRows;
        foldersGrid.DataSource = folderRows;
        subTabs.TabPages.Add(new TabPage("最大文件") { Controls = { bigFilesGrid } });
        subTabs.TabPages.Add(new TabPage("文件夹排行") { Controls = { foldersGrid } });
        analyzeStatus.Dock = DockStyle.Bottom;
        analyzeStatus.Height = 30;
        page.Controls.Add(subTabs);
        page.Controls.Add(analyzeStatus);
        page.Controls.Add(bar);
        page.Controls.Add(header);
        tabs.TabPages.Add(page);
    }

    private void BuildDuplicateTab()
    {
        var page = new TabPage("重复文件") { BackColor = Color.White, Padding = new Padding(12) };
        var header = new Label
        {
            Text = "查找重复文件和相似图片",
            Dock = DockStyle.Top,
            Height = 34,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = Color.FromArgb(30, 55, 85)
        };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, WrapContents = false };
        duplicatePath.Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        duplicatePath.Margin = new Padding(3, 8, 3, 3);
        var browse = MakeButton("选择目录", 95);
        var exact = MakeButton("查找重复文件", 130, true);
        var similar = MakeButton("查找相似图片", 130);
        var recycle = MakeButton("将勾选项移入回收站", 170);
        browse.Click += (_, _) => BrowseInto(duplicatePath);
        exact.Click += async (_, _) => await FindDuplicatesAsync(false);
        similar.Click += async (_, _) => await FindDuplicatesAsync(true);
        recycle.Click += async (_, _) => await MoveDuplicatesToRecycleBinAsync();
        bar.Controls.Add(duplicatePath);
        bar.Controls.Add(browse);
        bar.Controls.Add(exact);
        bar.Controls.Add(similar);
        bar.Controls.Add(recycle);

        ConfigureGrid(duplicateGrid,
            ("DeleteSelected", "移入回收站", 85, true),
            ("Group", "分组", 65, false),
            ("Kind", "类型", 100, false),
            ("SizeText", "大小", 95, false),
            ("Suggestion", "建议", 90, false),
            ("Path", "文件路径", 600, false));
        duplicateGrid.DataSource = duplicateRows;
        duplicateGrid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (duplicateGrid.IsCurrentCellDirty) duplicateGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        duplicateStatus.Dock = DockStyle.Bottom;
        duplicateStatus.Height = 30;
        page.Controls.Add(duplicateGrid);
        page.Controls.Add(duplicateStatus);
        page.Controls.Add(bar);
        page.Controls.Add(header);
        tabs.TabPages.Add(page);
    }

    private Control BuildHelpPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(24), BackColor = Color.White };
        var help = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 440,
            Font = new Font(Font.FontFamily, 10F),
            Text =
                "PC 清理助手 · Windows 10 / 11 x64\n\n" +
                "1. 垃圾清理：扫描 Windows 和用户临时目录、浏览器缓存、常见软件缓存与显卡着色器缓存。只清理所选项目。\n\n" +
                "2. 磁盘空间分析：递归统计指定目录的文件夹大小，并列出最大的文件。扫描只读，不会删除文件。\n\n" +
                "3. 重复文件：通过 SHA-256 内容校验寻找完全相同的文件；相似图片使用感知哈希初筛。默认保留每组第一个文件。\n\n" +
                "安全说明：清理功能不会碰下载目录、桌面、文档、照片、浏览器 Cookie、保存的密码或浏览历史。被占用或无权访问的文件会跳过。\n\n" +
                "建议：先使用磁盘分析确认文件用途；重复文件先检查路径；删除重复文件时优先移入回收站。系统更新组件、驱动包和休眠文件不做自动清理，以免影响系统稳定性。\n\n" +
                "本程序是独立实现的清理与分析工具，不捆绑 WizTree、BleachBit、Krokiet 等第三方可执行程序。"
        };
        panel.Controls.Add(help);
        return panel;
    }

    private async Task ScanCleanupAsync()
    {
        if (busy) return;
        SetBusy(true);
        cleanRows.Clear();
        cleanStatus.Text = "正在扫描缓存与临时文件……";
        try
        {
            var items = await Task.Run(() =>
            {
                var output = new List<CleanupItem>();
                foreach (var target in BuildCleanupTargets())
                {
                    long size = target.IsRecycleBin ? 0 : GetDirectorySize(target.Path!);
                    output.Add(new CleanupItem
                    {
                        Selected = !target.IsRecycleBin,
                        Category = target.Category,
                        SizeBytes = size,
                        Target = target.IsRecycleBin ? "Windows 回收站" : target.Path!,
                        Description = target.Description,
                        Path = target.Path,
                        IsRecycleBin = target.IsRecycleBin
                    });
                }
                return output.OrderByDescending(x => x.SizeBytes).ToList();
            });
            foreach (var item in items) cleanRows.Add(item);
            var total = items.Sum(x => x.SizeBytes);
            cleanStatus.Text = $"扫描完成：发现 {items.Count} 项，可清理缓存约 {FormatSize(total)}。回收站默认不勾选。";
        }
        catch (Exception ex) { cleanStatus.Text = "扫描失败：" + ex.Message; }
        finally { SetBusy(false); }
    }

    private async Task CleanSelectedAsync()
    {
        if (busy) return;
        var selected = cleanRows.Where(x => x.Selected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("请先勾选要清理的项目。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var estimated = selected.Sum(x => x.SizeBytes);
        var answer = MessageBox.Show(
            $"将清理 {selected.Count} 个项目，当前估算约 {FormatSize(estimated)}。\n\n只会处理列表中勾选的缓存目录。是否继续？",
            "确认清理", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes) return;

        SetBusy(true);
        cleanStatus.Text = "正在清理……";
        try
        {
            var result = await Task.Run(() =>
            {
                long freed = 0;
                int removed = 0;
                int skipped = 0;
                foreach (var item in selected)
                {
                    if (item.IsRecycleBin)
                    {
                        try
                        {
                            var code = SHEmptyRecycleBin(IntPtr.Zero, null, 0x00000001 | 0x00000002 | 0x00000004);
                            if (code == 0) removed++;
                            else skipped++;
                        }
                        catch { skipped++; }
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(item.Path) || !Directory.Exists(item.Path))
                    {
                        skipped++;
                        continue;
                    }
                    var cleaned = CleanDirectoryContents(item.Path);
                    freed += cleaned.Bytes;
                    removed += cleaned.Files;
                    skipped += cleaned.Skipped;
                }
                return (freed, removed, skipped);
            });
            cleanStatus.Text = $"清理结束：释放约 {FormatSize(result.freed)}，删除文件 {result.removed} 个，跳过 {result.skipped} 个受保护或占用项目。";
            SetBusy(false);
            await ScanCleanupAsync();
            cleanStatus.Text = $"清理结束：实际释放约 {FormatSize(result.freed)}；删除 {result.removed} 个文件，跳过 {result.skipped} 项。";
        }
        catch (Exception ex) { cleanStatus.Text = "清理失败：" + ex.Message; }
        finally { SetBusy(false); }
    }

    private async Task AnalyzeAsync()
    {
        if (busy) return;
        var root = analyzePath.Text.Trim();
        if (!Directory.Exists(root))
        {
            MessageBox.Show("请选择一个存在的目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        SetBusy(true);
        scanCts = new CancellationTokenSource();
        bigFileRows.Clear();
        folderRows.Clear();
        analyzeStatus.Text = "正在分析目录……大型磁盘可能需要一些时间。";
        var progress = new Progress<string>(s => analyzeStatus.Text = s);
        try
        {
            var result = await Task.Run(() => ScanDisk(root, scanCts.Token, progress), scanCts.Token);
            foreach (var f in result.Files) bigFileRows.Add(f);
            foreach (var f in result.Folders) folderRows.Add(f);
            analyzeStatus.Text = $"分析完成：检查 {result.FileCount:N0} 个文件，累计 {FormatSize(result.TotalBytes)}；展示前 {result.Files.Count} 个大文件。";
        }
        catch (OperationCanceledException) { analyzeStatus.Text = "扫描已取消。"; }
        catch (Exception ex) { analyzeStatus.Text = "分析失败：" + ex.Message; }
        finally { scanCts?.Dispose(); scanCts = null; SetBusy(false); }
    }

    private async Task FindDuplicatesAsync(bool similarImages)
    {
        if (busy) return;
        var root = duplicatePath.Text.Trim();
        if (!Directory.Exists(root))
        {
            MessageBox.Show("请选择一个存在的目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        SetBusy(true);
        scanCts = new CancellationTokenSource();
        duplicateRows.Clear();
        duplicateStatus.Text = similarImages ? "正在扫描图片并计算感知哈希……" : "正在按文件大小筛选并进行 SHA-256 校验……";
        var progress = new Progress<string>(s => duplicateStatus.Text = s);
        try
        {
            var groups = await Task.Run(
                () => similarImages ? ScanSimilarImages(root, scanCts.Token, progress) : ScanDuplicateFiles(root, scanCts.Token, progress),
                scanCts.Token);
            int groupNo = 1;
            long reclaimable = 0;
            foreach (var group in groups)
            {
                if (group.Count < 2) continue;
                for (int i = 0; i < group.Count; i++)
                {
                    var entry = group[i];
                    duplicateRows.Add(new DuplicateRow
                    {
                        DeleteSelected = !similarImages && i > 0,
                        Group = groupNo,
                        Kind = similarImages ? "相似图片" : "内容完全相同",
                        SizeBytes = entry.Size,
                        Path = entry.Path,
                        Suggestion = i == 0 ? "建议保留" : similarImages ? "相似，需检查" : "可考虑移除"
                    });
                    if (i > 0 && !similarImages) reclaimable += entry.Size;
                }
                groupNo++;
            }
            duplicateStatus.Text = groups.Count == 0
                ? "扫描完成：没有发现重复项目。"
                : similarImages
                    ? $"扫描完成：发现 {groups.Count} 组相似图片；相似图片不会默认勾选，请人工核对后再选择。"
                    : $"扫描完成：发现 {groups.Count} 组，{duplicateRows.Count} 个文件；默认勾选项约 {FormatSize(reclaimable)}。请检查后再移入回收站。";
        }
        catch (OperationCanceledException) { duplicateStatus.Text = "扫描已取消。"; }
        catch (Exception ex) { duplicateStatus.Text = "扫描失败：" + ex.Message; }
        finally { scanCts?.Dispose(); scanCts = null; SetBusy(false); }
    }

    private async Task MoveDuplicatesToRecycleBinAsync()
    {
        if (busy) return;
        var selected = duplicateRows.Where(x => x.DeleteSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("没有勾选需要移入回收站的文件。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var answer = MessageBox.Show(
            $"确定将 {selected.Count} 个文件移入 Windows 回收站吗？\n\n默认建议保留每组第一个文件。你可以在删除前修改勾选状态。",
            "确认移入回收站", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (answer != DialogResult.Yes) return;
        SetBusy(true);
        try
        {
            var result = await Task.Run(() =>
            {
                int moved = 0, failed = 0;
                foreach (var row in selected)
                {
                    try
                    {
                        if (File.Exists(row.Path))
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(row.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                            moved++;
                        }
                        else failed++;
                    }
                    catch { failed++; }
                }
                return (moved, failed);
            });
            foreach (var row in selected) duplicateRows.Remove(row);
            duplicateStatus.Text = $"操作完成：{result.moved} 个文件已移入回收站，失败 {result.failed} 个。";
        }
        finally { SetBusy(false); }
    }

    private static List<CleanupTarget> BuildCleanupTargets()
    {
        var list = new List<CleanupTarget>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string category, string? path, string description)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
            try
            {
                var full = Path.GetFullPath(path);
                if (seen.Add(full)) list.Add(new CleanupTarget(category, full, description, false));
            }
            catch { }
        }

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        Add("系统临时文件", Path.GetTempPath(), "系统和应用生成的临时文件；正在使用的文件会跳过。");
        Add("Windows 临时文件", Path.Combine(windows, "Temp"), "Windows 临时目录；部分文件可能需要管理员权限。");
        Add("DirectX 着色器缓存", Path.Combine(local, "D3DSCache"), "可重新生成的图形着色器缓存。");
        Add("NVIDIA 着色器缓存", Path.Combine(local, "NVIDIA", "DXCache"), "NVIDIA DirectX 缓存，可重新生成。");
        Add("NVIDIA 图形缓存", Path.Combine(local, "NVIDIA", "GLCache"), "NVIDIA OpenGL 缓存，可重新生成。");
        Add("AMD 着色器缓存", Path.Combine(local, "AMD", "DxCache"), "AMD 图形缓存，可重新生成。");
        Add("AMD 图形缓存", Path.Combine(local, "AMD", "GLCache"), "AMD 图形缓存，可重新生成。");

        AddBrowserCaches(list, seen, Path.Combine(local, "Google", "Chrome", "User Data"), "Chrome");
        AddBrowserCaches(list, seen, Path.Combine(local, "Microsoft", "Edge", "User Data"), "Edge");

        string firefox = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
        AddProfiles(list, seen, firefox, "Firefox", p => Path.Combine(p, "cache2"));

        foreach (var app in new[] { "discord", "discordcanary", "discordptb" })
        {
            string root = Path.Combine(roaming, app);
            Add("Discord 缓存", Path.Combine(root, "Cache"), app + " 临时缓存；请先退出 Discord。");
            Add("Discord 代码缓存", Path.Combine(root, "Code Cache"), app + " 可重新生成的代码缓存。");
            Add("Discord 图形缓存", Path.Combine(root, "GPUCache"), app + " 可重新生成的图形缓存。");
        }
        Add("VS Code 缓存", Path.Combine(roaming, "Code", "Cache"), "Visual Studio Code 临时缓存；请先关闭 VS Code。");
        Add("VS Code 代码缓存", Path.Combine(roaming, "Code", "CachedData"), "VS Code 可重新生成的数据缓存。");
        Add("VS Code GPU 缓存", Path.Combine(roaming, "Code", "GPUCache"), "VS Code 图形缓存。");
        Add("Teams 缓存", Path.Combine(roaming, "Microsoft", "Teams", "Cache"), "Teams 旧版客户端缓存。");
        Add("Teams 代码缓存", Path.Combine(roaming, "Microsoft", "Teams", "Code Cache"), "Teams 旧版客户端代码缓存。");

        string epic = Path.Combine(local, "EpicGamesLauncher", "Saved");
        try
        {
            if (Directory.Exists(epic))
                foreach (var p in Directory.GetDirectories(epic, "webcache*", SearchOption.TopDirectoryOnly))
                    Add("Epic 启动器缓存", p, "Epic Games Launcher 网页缓存；请先退出启动器。");
        }
        catch { }

        list.Add(new CleanupTarget("回收站", null, "清空后不能通过回收站还原；默认不勾选。", true));
        return list;
    }

    private static void AddBrowserCaches(List<CleanupTarget> list, HashSet<string> seen, string profilesRoot, string browser)
    {
        AddProfiles(list, seen, profilesRoot, browser, p => Path.Combine(p, "Cache", "Cache_Data"));
        AddProfiles(list, seen, profilesRoot, browser, p => Path.Combine(p, "Code Cache"));
        AddProfiles(list, seen, profilesRoot, browser, p => Path.Combine(p, "GPUCache"));
    }

    private static void AddProfiles(List<CleanupTarget> list, HashSet<string> seen, string root, string browser, Func<string, string> selector)
    {
        if (!Directory.Exists(root)) return;
        try
        {
            foreach (var profile in Directory.GetDirectories(root, "*", SearchOption.TopDirectoryOnly))
            {
                var leaf = Path.GetFileName(profile);
                if (leaf.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                    leaf.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase) ||
                    leaf.StartsWith("Guest Profile", StringComparison.OrdinalIgnoreCase) ||
                    leaf.Equals("Release", StringComparison.OrdinalIgnoreCase) ||
                    leaf.Equals("default-release", StringComparison.OrdinalIgnoreCase))
                {
                    var path = selector(profile);
                    if (Directory.Exists(path))
                    {
                        try
                        {
                            var full = Path.GetFullPath(path);
                            if (seen.Add(full)) list.Add(new CleanupTarget(browser + " 缓存", full, browser + " 的临时缓存；请先退出浏览器。", false));
                        }
                        catch { }
                    }
                }
            }
        }
        catch { }
    }

    private static long GetDirectorySize(string root)
    {
        try
        {
            var rootAttributes = File.GetAttributes(root);
            if ((rootAttributes & FileAttributes.ReparsePoint) != 0 || (rootAttributes & FileAttributes.Directory) == 0) return 0;
        }
        catch { return 0; }
        long total = 0;
        foreach (var file in EnumerateFilesSafe(root, CancellationToken.None))
        {
            try { total += new FileInfo(file).Length; } catch { }
        }
        return total;
    }

    private static IEnumerable<string> EnumerateFilesSafe(string root, CancellationToken token)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var current = pending.Pop();
            string[] entries;
            try { entries = Directory.GetFileSystemEntries(current); }
            catch { continue; }
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                FileAttributes attr;
                try { attr = File.GetAttributes(entry); } catch { continue; }
                if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                if ((attr & FileAttributes.Directory) != 0) pending.Push(entry);
                else yield return entry;
            }
        }
    }

    private static (long Bytes, int Files, int Skipped) CleanDirectoryContents(string root)
    {
        try
        {
            var rootAttributes = File.GetAttributes(root);
            if ((rootAttributes & FileAttributes.ReparsePoint) != 0 || (rootAttributes & FileAttributes.Directory) == 0) return (0, 0, 1);
        }
        catch { return (0, 0, 1); }
        long bytes = 0;
        int files = 0, skipped = 0;
        var dirs = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        dirs.Add(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            string[] entries;
            try { entries = Directory.GetFileSystemEntries(current); }
            catch { skipped++; continue; }
            foreach (var entry in entries)
            {
                try
                {
                    var attr = File.GetAttributes(entry);
                    if ((attr & FileAttributes.ReparsePoint) != 0) { skipped++; continue; }
                    if ((attr & FileAttributes.Directory) != 0)
                    {
                        pending.Push(entry);
                        dirs.Add(entry);
                    }
                    else
                    {
                        long len = 0;
                        try { len = new FileInfo(entry).Length; } catch { }
                        try
                        {
                            File.SetAttributes(entry, FileAttributes.Normal);
                            File.Delete(entry);
                            bytes += len;
                            files++;
                        }
                        catch { skipped++; }
                    }
                }
                catch { skipped++; }
            }
        }
        foreach (var dir in dirs.OrderByDescending(x => x.Length))
        {
            if (string.Equals(dir, root, StringComparison.OrdinalIgnoreCase)) continue;
            try { Directory.Delete(dir, false); } catch { }
        }
        return (bytes, files, skipped);
    }

    private static DiskScanResult ScanDisk(string root, CancellationToken token, IProgress<string> progress)
    {
        var topFolders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var largest = new PriorityQueue<FileRow, long>();
        long total = 0;
        long count = 0;
        var pending = new Stack<(string Path, string Group)>();
        pending.Push((root, "根目录文件"));
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var (dir, group) = pending.Pop();
            string[] entries;
            try { entries = Directory.GetFileSystemEntries(dir); }
            catch { continue; }
            foreach (var entry in entries)
            {
                token.ThrowIfCancellationRequested();
                FileAttributes attr;
                try { attr = File.GetAttributes(entry); } catch { continue; }
                if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                if ((attr & FileAttributes.Directory) != 0)
                {
                    string nextGroup = dir.Equals(root, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(entry) : group;
                    pending.Push((entry, nextGroup));
                }
                else
                {
                    try
                    {
                        var info = new FileInfo(entry);
                        long size = info.Length;
                        total += size;
                        count++;
                        topFolders[group] = topFolders.GetValueOrDefault(group) + size;
                        var row = new FileRow { Name = info.Name, SizeBytes = size, Path = entry };
                        if (largest.Count < 300) largest.Enqueue(row, size);
                        else if (largest.TryPeek(out _, out long min) && size > min)
                        {
                            largest.Dequeue();
                            largest.Enqueue(row, size);
                        }
                        if (count % 5000 == 0) progress.Report($"已检查 {count:N0} 个文件……当前累计 {FormatSize(total)}");
                    }
                    catch { }
                }
            }
        }
        var files = largest.UnorderedItems.Select(x => x.Element).OrderByDescending(x => x.SizeBytes).ToList();
        var folders = topFolders.Select(x => new FolderRow { Name = x.Key, SizeBytes = x.Value, Path = Path.Combine(root, x.Key) })
            .OrderByDescending(x => x.SizeBytes).ToList();
        return new DiskScanResult(files, folders, count, total);
    }

    private static List<List<(string Path, long Size)>> ScanDuplicateFiles(string root, CancellationToken token, IProgress<string> progress)
    {
        var bySize = new Dictionary<long, List<string>>();
        long seen = 0;
        foreach (var file in EnumerateFilesSafe(root, token))
        {
            try
            {
                long size = new FileInfo(file).Length;
                if (size < 1024) continue;
                if (!bySize.TryGetValue(size, out var list)) bySize[size] = list = new List<string>();
                list.Add(file);
                seen++;
                if (seen % 2000 == 0) progress.Report($"已收集 {seen:N0} 个文件，正在筛选相同大小项目……");
            }
            catch { }
        }
        var groups = new List<List<(string Path, long Size)>>();
        long hashed = 0;
        foreach (var pair in bySize.Where(x => x.Value.Count > 1))
        {
            token.ThrowIfCancellationRequested();
            var hashes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var path in pair.Value)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 1024, FileOptions.SequentialScan);
                    string hash = Convert.ToHexString(SHA256.HashData(stream));
                    if (!hashes.TryGetValue(hash, out var list)) hashes[hash] = list = new List<string>();
                    list.Add(path);
                }
                catch { }
                hashed++;
                if (hashed % 300 == 0) progress.Report($"正在校验文件内容：{hashed:N0} 个……");
            }
            foreach (var matches in hashes.Values.Where(x => x.Count > 1))
                groups.Add(matches.Select(p => (p, pair.Key)).ToList());
        }
        return groups.OrderByDescending(g => g.Sum(x => x.Size)).ToList();
    }

    private static List<List<(string Path, long Size)>> ScanSimilarImages(string root, CancellationToken token, IProgress<string> progress)
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };
        var files = EnumerateFilesSafe(root, token).Where(p => extensions.Contains(Path.GetExtension(p))).Take(2501).ToList();
        if (files.Count > 2500)
            throw new InvalidOperationException("图片数量超过 2500 张。请缩小扫描目录后重试，避免扫描时间过长。");
        var hashes = new List<(ulong Hash, string Path, long Size)>();
        int done = 0;
        foreach (var path in files)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                ulong hash = ComputeDifferenceHash(path);
                long size = new FileInfo(path).Length;
                hashes.Add((hash, path, size));
            }
            catch { }
            done++;
            if (done % 100 == 0) progress.Report($"正在分析图片：{done:N0}/{files.Count:N0}……");
        }

        var clusters = new List<List<(ulong Hash, string Path, long Size)>>();
        foreach (var item in hashes)
        {
            token.ThrowIfCancellationRequested();
            var cluster = clusters.FirstOrDefault(c => c.Any(x => BitOperations.PopCount(x.Hash ^ item.Hash) <= 5));
            if (cluster == null) clusters.Add(new List<(ulong, string, long)> { item });
            else cluster.Add(item);
        }
        return clusters.Where(c => c.Count > 1)
            .Select(c => c.Select(x => (x.Path, x.Size)).ToList())
            .OrderByDescending(g => g.Sum(x => x.Size)).ToList();
    }

    private static ulong ComputeDifferenceHash(string path)
    {
        using var image = Image.FromFile(path);
        using var small = new Bitmap(9, 8);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(image, 0, 0, 9, 8);
        }
        ulong hash = 0;
        int bit = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            var left = small.GetPixel(x, y);
            var right = small.GetPixel(x + 1, y);
            int l = (left.R * 299 + left.G * 587 + left.B * 114) / 1000;
            int r = (right.R * 299 + right.G * 587 + right.B * 114) / 1000;
            if (l > r) hash |= 1UL << bit;
            bit++;
        }
        return hash;
    }

    private void BrowseInto(TextBox target)
    {
        using var dialog = new FolderBrowserDialog { Description = "选择要扫描的文件夹", UseDescriptionForTitle = true };
        if (Directory.Exists(target.Text)) dialog.SelectedPath = target.Text;
        if (dialog.ShowDialog(this) == DialogResult.OK) target.Text = dialog.SelectedPath;
    }

    private static DataGridView MakeGrid()
    {
        return new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoGenerateColumns = false,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            GridColor = Color.FromArgb(230, 234, 240),
            EnableHeadersVisualStyles = false,
            ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = Color.FromArgb(45, 55, 72),
                Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
                Padding = new Padding(4)
            },
            DefaultCellStyle = new DataGridViewCellStyle { Padding = new Padding(4), SelectionBackColor = Color.FromArgb(220, 235, 252), SelectionForeColor = Color.Black }
        };
    }

    private static void ConfigureGrid(DataGridView grid, params (string Property, string Header, int Width, bool Check)[] columns)
    {
        grid.Columns.Clear();
        foreach (var c in columns)
        {
            DataGridViewColumn col = c.Check
                ? new DataGridViewCheckBoxColumn { ThreeState = false }
                : new DataGridViewTextBoxColumn();
            col.DataPropertyName = c.Property;
            col.HeaderText = c.Header;
            col.Width = c.Width;
            col.ReadOnly = !c.Check;
            col.SortMode = DataGridViewColumnSortMode.Automatic;
            grid.Columns.Add(col);
        }
    }

    private static Button MakeButton(string text, int width, bool primary = false)
    {
        return new Button
        {
            Text = text,
            Width = width,
            Height = 34,
            Margin = new Padding(3, 5, 6, 3),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Color.FromArgb(38, 105, 190) : Color.FromArgb(241, 245, 249),
            ForeColor = primary ? Color.White : Color.FromArgb(35, 50, 70),
            FlatAppearance = { BorderColor = primary ? Color.FromArgb(38, 105, 190) : Color.FromArgb(210, 218, 228) }
        };
    }

    private static Label MakeStatus() => new()
    {
        Text = "就绪",
        AutoEllipsis = true,
        ForeColor = Color.FromArgb(75, 90, 110),
        BackColor = Color.FromArgb(246, 248, 251),
        Padding = new Padding(8, 6, 8, 4)
    };

    private void SetBusy(bool value)
    {
        busy = value;
        UseWaitCursor = value;
        // Keep the pages enabled so the Cancel buttons remain usable during long scans.
    }

    private static string FormatSize(long size)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = Math.Max(0, size);
        int i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return $"{value:0.##} {units[i]}";
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    private sealed record CleanupTarget(string Category, string? Path, string Description, bool IsRecycleBin);
    private sealed record DiskScanResult(List<FileRow> Files, List<FolderRow> Folders, long FileCount, long TotalBytes);

    private sealed class CleanupItem
    {
        public bool Selected { get; set; }
        public string Category { get; set; } = "";
        public long SizeBytes { get; set; }
        public string SizeText => FormatSize(SizeBytes);
        public string Target { get; set; } = "";
        public string Description { get; set; } = "";
        public string? Path { get; set; }
        public bool IsRecycleBin { get; set; }
    }

    private sealed class FileRow
    {
        public string Name { get; set; } = "";
        public long SizeBytes { get; set; }
        public string SizeText => FormatSize(SizeBytes);
        public string Path { get; set; } = "";
    }

    private sealed class FolderRow
    {
        public string Name { get; set; } = "";
        public long SizeBytes { get; set; }
        public string SizeText => FormatSize(SizeBytes);
        public string Path { get; set; } = "";
    }

    private sealed class DuplicateRow
    {
        public bool DeleteSelected { get; set; }
        public int Group { get; set; }
        public string Kind { get; set; } = "";
        public long SizeBytes { get; set; }
        public string SizeText => FormatSize(SizeBytes);
        public string Suggestion { get; set; } = "";
        public string Path { get; set; } = "";
    }
}
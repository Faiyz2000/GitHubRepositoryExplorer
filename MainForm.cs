using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Data.Sqlite;
using GitHubRepositoryExplorer.Models;
using GitHubRepositoryExplorer.Services;

namespace GitHubRepositoryExplorer;

public sealed class MainForm : Form
{
    private readonly DatabaseService _db = new();
    private readonly GitHubArchiveService _archive;
    private readonly RepositoryReadmeService _readmeService = new();
    private readonly BindingList<RepositoryRecord> _rows = new();
    private readonly DataGridView _grid = new();
    private readonly TextBox _url = new(), _output = new(), _token = new(), _search = new(), _details = new(), _log = new();
    private readonly ProgressBar _progress = new();
    private readonly Label _status = new();
    private readonly Button _downloadButton = new(), _archiveButton = new(), _userDownloadButton = new(), _cancelButton = new(), _refreshButton = new(), _readmeButton = new(), _viewReadmeButton = new();
    private CancellationTokenSource? _cts;
    private float _fontSize = 9.5f;
    private int _sortColumnIndex = 0;
    private bool _sortAscending = true;
    private readonly string _defaultOutput = @"D:\GitHubArchives";

    public MainForm()
    {
        _archive = new GitHubArchiveService(_db);
        Text = "GitHub Repository Explorer — v0.9.0";
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", _fontSize);
        BuildUi();
        _output.Text = _defaultOutput;
        _log.Clear(); // Each launch starts with a clean session log; prior sessions are archived on close.
        FormClosing += (_, _) => SaveSessionLog();
        RefreshRows();
    }

    private void BuildUi()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1, Padding = new Padding(10) };
        Controls.Add(root);

        // The outer splitter makes the entire toolbar region resizable against the workspace.
        // A second horizontal splitter lets the footer height be adjusted independently.
        // The vertical workspace splitter controls the grid/details panel widths.
        var mainSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 8,
            FixedPanel = FixedPanel.None,
            BorderStyle = BorderStyle.FixedSingle
        };
        root.Controls.Add(mainSplit, 0, 0);

        var toolbarSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 8,
            FixedPanel = FixedPanel.None,
            BorderStyle = BorderStyle.FixedSingle,
        };
        mainSplit.Panel1.Controls.Add(toolbarSplit);

        var workspaceSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 8,
            FixedPanel = FixedPanel.None,
            BorderStyle = BorderStyle.FixedSingle
        };
        mainSplit.Panel2.Controls.Add(workspaceSplit);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, AutoSize = true };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var footerSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 8,
            FixedPanel = FixedPanel.None,
            BorderStyle = BorderStyle.FixedSingle,
        };
        workspaceSplit.Panel2.Controls.Add(footerSplit);

        var footerContentSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 6,
            FixedPanel = FixedPanel.None,
            BorderStyle = BorderStyle.FixedSingle,
        };
        footerSplit.Panel1.Controls.Add(footerContentSplit);

        var top = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 5, AutoSize = true };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AddLabeled(top, "GitHub URL", _url, 0, 1);
        AddLabeled(top, "Output folder", _output, 2, 3);
        _url.PlaceholderText = "Repository URL or user profile URL (https://github.com/username)";
        _url.TextChanged += (_, _) => UpdateUrlAvailabilityStatus();
        _url.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                SelectRepositoryFromUrlIfExists();
            }
        };
        top.Controls.Add(MakeButton("Browse…", (_, _) => BrowseOutput()), 4, 0);
        toolbarSplit.Panel1.Controls.Add(WrapWithBorder(top));

        var actionHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(5, 8, 5, 8),
            BorderStyle = BorderStyle.FixedSingle
        };
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0)
        };
        actions.Controls.Add(MakeButton("Add Repository", (_, _) => AddRepository()));
        _downloadButton.Text = "Download Source"; _downloadButton.AutoSize = true;
        _downloadButton.Click += async (_, _) => await DownloadSelectedOrUrlAsync(); actions.Controls.Add(_downloadButton);
        _archiveButton.Text = "Archive Repository"; _archiveButton.AutoSize = true;
        _archiveButton.Click += async (_, _) => await ArchiveSelectedOrUrlAsync(); actions.Controls.Add(_archiveButton);
        _userDownloadButton.Text = "Download User Repositories"; _userDownloadButton.AutoSize = true;
        _userDownloadButton.Click += async (_, _) => await DownloadUserRepositoriesAsync(); actions.Controls.Add(_userDownloadButton);
        actions.Controls.Add(MakeButton("Update Archive", async (_, _) => await ArchiveSelectedOrUrlAsync()));
        actions.Controls.Add(MakeButton("Open Archive", (_, _) => OpenSelected()));
        actions.Controls.Add(MakeButton("Verify Archive", (_, _) => VerifySelected()));
        actions.Controls.Add(MakeButton("Export Website", (_, _) => ExportWebsite()));
        actions.Controls.Add(MakeButton("Remove Repository", (_, _) => RemoveSelected()));
        _cancelButton.Text = "Cancel"; _cancelButton.AutoSize = true; _cancelButton.Enabled = false;
        _cancelButton.Click += (_, _) => _cts?.Cancel(); actions.Controls.Add(_cancelButton);
        actions.Controls.Add(MakeButton("Font −", (_, _) => ChangeFont(-1)));
        actions.Controls.Add(MakeButton("Font +", (_, _) => ChangeFont(1)));
        _refreshButton.Text = "Refresh List"; _refreshButton.AutoSize = true; _refreshButton.Click += async (_, _) => await RefreshListAsync(); actions.Controls.Add(_refreshButton);
        _readmeButton.Text = "Download Repository Info";
        _readmeButton.AutoSize = true;
        _readmeButton.Click += async (_, _) => await DownloadRepositoryInfoAsync();
        actions.Controls.Add(_readmeButton);
        _viewReadmeButton.Text = "View Repository Info";
        _viewReadmeButton.AutoSize = true;
        _viewReadmeButton.Click += async (_, _) => await ViewDownloadedRepositoryInfoAsync();
        actions.Controls.Add(_viewReadmeButton);
        actionHost.Controls.Add(actions);
        toolbarSplit.Panel2.Controls.Add(actionHost);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            SplitterWidth = 8,
            FixedPanel = FixedPanel.None,
            BorderStyle = BorderStyle.FixedSingle,
        };
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize)); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _search.PlaceholderText = "Search repositories by name, description, or language…"; _search.Dock = DockStyle.Top;
        _search.TextChanged += (_, _) => RefreshRows(scanArchiveFolders: false); left.Controls.Add(_search, 0, 0);
        ConfigureGrid(); left.Controls.Add(_grid, 0, 1); split.Panel1.Controls.Add(WrapWithBorder(left));

        var detailsSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterWidth = 8,
            FixedPanel = FixedPanel.None,
            BorderStyle = BorderStyle.FixedSingle,
        };
        var detailsPanel = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        detailsPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        detailsPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        detailsPanel.Controls.Add(new Label { Text = "Selected repository details", AutoSize = true, Padding = new Padding(0, 4, 0, 4) }, 0, 0);
        _details.Multiline = true; _details.ReadOnly = true; _details.ScrollBars = ScrollBars.Both; _details.WordWrap = false; _details.Dock = DockStyle.Fill;
        detailsPanel.Controls.Add(_details, 0, 1);
        var logPanel = new Panel { Dock = DockStyle.Fill };
        _log.Multiline = true; _log.ReadOnly = true; _log.ScrollBars = ScrollBars.Both; _log.WordWrap = false; _log.Dock = DockStyle.Fill;
        logPanel.Controls.Add(_log);
        detailsSplit.Panel1.Controls.Add(WrapWithBorder(detailsPanel));
        detailsSplit.Panel2.Controls.Add(WrapWithBorder(logPanel));
        split.Panel2.Controls.Add(detailsSplit);
        workspaceSplit.Panel1.Controls.Add(split);

        _progress.Dock = DockStyle.Fill;
        footerContentSplit.Panel1.Controls.Add(WrapWithBorder(_progress, new Padding(3)));
        _status.Text = "Ready"; _status.AutoSize = true;
        _status.Dock = DockStyle.Fill;
        footerContentSplit.Panel2.Controls.Add(WrapWithBorder(_status, new Padding(5)));
        var tokenPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        tokenPanel.Controls.Add(new Label { Text = "Optional GitHub token:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        _token.Width = 220; _token.UseSystemPasswordChar = true; _token.PlaceholderText = "Personal access token (optional)";
        tokenPanel.Controls.Add(_token);
        footerSplit.Panel2.Controls.Add(WrapWithBorder(tokenPanel, new Padding(5)));
        _grid.SelectionChanged += (_, _) => ShowSelectedDetails();
        _grid.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _grid.Rows[e.RowIndex].DataBoundItem is RepositoryRecord selected)
                _url.Text = selected.Url;
        };

        // Configure nested splitters only after WinForms has assigned real dimensions.
        // Setting Panel1MinSize/Panel2MinSize in the object initializer can throw while
        // the SplitContainer is still zero-sized during BuildUi().
        Shown += (_, _) =>
        {
            SetSplitterDistance(mainSplit, Math.Clamp(top.PreferredSize.Height + 155, 170, Math.Max(170, mainSplit.Height - 250)));
            ConfigureSplitter(toolbarSplit, 55, 65, top.PreferredSize.Height + 12);
            SetSplitterDistance(workspaceSplit, Math.Clamp(workspaceSplit.Height - 100, 180, Math.Max(180, workspaceSplit.Height - 80)));
            ConfigureSplitter(split, 220, 180, 640);
            ConfigureSplitter(detailsSplit, 100, 80, (int)(detailsSplit.Height * 0.60));
            ConfigureSplitter(footerSplit, 250, 230, footerSplit.Width - 290);
            ConfigureSplitter(footerContentSplit, 25, 25, (int)(footerContentSplit.Height * 0.60));
        };
    }

    private static void ConfigureSplitter(SplitContainer container, int panel1Min, int panel2Min, int desiredDistance)
    {
        var dimension = container.Orientation == Orientation.Vertical ? container.Width : container.Height;
        var available = dimension - container.SplitterWidth;
        if (available < 2)
            return;

        // If the current window is too small for both requested minimums, leave
        // the minimums unset rather than creating an invalid SplitterDistance.
        if (panel1Min + panel2Min > available)
        {
            container.Panel1MinSize = 0;
            container.Panel2MinSize = 0;
            container.SplitterDistance = Math.Clamp(desiredDistance, 1, available - 1);
            return;
        }

        var distance = Math.Clamp(desiredDistance, panel1Min, available - panel2Min);

        // Establish a valid distance before applying minimum sizes; the setters
        // validate the existing distance immediately.
        container.SplitterDistance = distance;
        container.Panel1MinSize = panel1Min;
        container.Panel2MinSize = panel2Min;
        container.SplitterDistance = distance;
    }

    private static void SetSplitterDistance(SplitContainer container, int desiredDistance)
    {
        var dimension = container.Orientation == Orientation.Vertical ? container.Width : container.Height;
        var available = dimension - container.SplitterWidth;
        if (available < 2)
            return;

        container.SplitterDistance = Math.Clamp(desiredDistance, 1, available - 1);
    }

    private static Panel WrapWithBorder(Control content, Padding? innerPadding = null)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = innerPadding ?? new Padding(4),
            Margin = new Padding(3)
        };

        content.Dock = DockStyle.Fill;
        panel.Controls.Add(content);
        return panel;
    }

    private static void AddLabeled(TableLayoutPanel panel, string label, Control control, int labelCol, int controlCol)
    {
        panel.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 6, 8, 0) }, labelCol, 0);
        control.Dock = DockStyle.Fill; panel.Controls.Add(control, controlCol, 0);
    }

    private Button MakeButton(string text, EventHandler handler)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(88, 32), Margin = new Padding(3) };
        b.Click += handler; return b;
    }

    private void ConfigureGrid()
    {
        _grid.Dock = DockStyle.Fill; _grid.AutoGenerateColumns = false; _grid.AllowUserToAddRows = false;
        _grid.ReadOnly = true; _grid.MultiSelect = true; _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        // Size each column to its header and cell contents; prevent manual column resizing.
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.AllCells;
        _grid.AllowUserToResizeColumns = false;
        _grid.RowHeadersVisible = false;
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name="RowNumber", HeaderText="#", ReadOnly=true, SortMode=DataGridViewColumnSortMode.NotSortable, Width=52, MinimumWidth=52 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name="RepositoryInfo", HeaderText="Repository Info", ReadOnly=true, SortMode=DataGridViewColumnSortMode.Programmatic, Width=125, MinimumWidth=125 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Repository", DataPropertyName=nameof(RepositoryRecord.FullName), FillWeight=150, MinimumWidth=130 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Language", DataPropertyName=nameof(RepositoryRecord.Language), FillWeight=65, MinimumWidth=70 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Stars", DataPropertyName=nameof(RepositoryRecord.Stars), FillWeight=45, MinimumWidth=55 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Status", DataPropertyName=nameof(RepositoryRecord.Status), FillWeight=70, MinimumWidth=75 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Last Updated (UTC)", DataPropertyName=nameof(RepositoryRecord.LastUpdatedUtc), FillWeight=110, MinimumWidth=130 });
        for (var i = 2; i < _grid.Columns.Count; i++)
            _grid.Columns[i].SortMode = DataGridViewColumnSortMode.Programmatic;

        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0)
                return;

            if (e.ColumnIndex == 0)
            {
                e.Value = (e.RowIndex + 1).ToString();
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == 1 &&
                     _grid.Rows[e.RowIndex].DataBoundItem is RepositoryRecord repository)
            {
                e.Value = HasRepositoryInfo(repository) ? "(available)" : "(missing)";
                e.FormattingApplied = true;
            }
        };

        _grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.ColumnIndex == 0)
                return;

            if (e.ColumnIndex == 1)
            {
                if (_sortColumnIndex == -1)
                    _sortAscending = !_sortAscending;
                else
                {
                    _sortColumnIndex = -1;
                    _sortAscending = true;
                }

                RefreshRows();
                return;
            }

            var dataColumnIndex = e.ColumnIndex - 2;
            if (_sortColumnIndex == dataColumnIndex)
                _sortAscending = !_sortAscending;
            else
            {
                _sortColumnIndex = dataColumnIndex;
                _sortAscending = true;
            }
            RefreshRows();
        };
        _grid.DataSource = _rows;
    }

    private RepositoryRecord? Selected() => _grid.CurrentRow?.DataBoundItem as RepositoryRecord;

    private List<RepositoryRecord> SelectedRepositories()
    {
        return _grid.SelectedRows
            .Cast<DataGridViewRow>()
            .Select(row => row.DataBoundItem as RepositoryRecord)
            .Where(record => record != null)
            .Cast<RepositoryRecord>()
            .OrderBy(record => record.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private List<RepositoryRecord> GetOperationRepositories()
    {
        var selected = SelectedRepositories();
        if (selected.Count > 0)
            return selected;

        var url = _url.Text.Trim();
        if (!string.IsNullOrWhiteSpace(url) &&
            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2)
            {
                return new List<RepositoryRecord>
                {
                    new RepositoryRecord
                    {
                        FullName = $"{parts[0]}/{parts[1].TrimEnd('/')}",
                        Url = url
                    }
                };
            }
        }

        return new List<RepositoryRecord>();
    }

    private void RefreshRows(bool scanArchiveFolders = true)
    {
        var selectedIds = SelectedRepositories().Select(r => r.RepositoryId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (scanArchiveFolders)
        {
            try
            {
                var root = _output.Text.Trim();
                if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
                    _db.DiscoverArchiveFolders(root);
            }
            catch (Exception ex)
            {
                AppendLog("Archive folder scan warning: " + ex.Message);
            }
        }

        var records = _db.GetRepositories(_search.Text.Trim());
        IOrderedEnumerable<RepositoryRecord> sorted = _sortColumnIndex switch
        {
            -1 => _sortAscending
                ? records.OrderByDescending(HasRepositoryInfo).ThenBy(r => r.FullName, StringComparer.OrdinalIgnoreCase)
                : records.OrderBy(HasRepositoryInfo).ThenBy(r => r.FullName, StringComparer.OrdinalIgnoreCase),
            0 => _sortAscending ? records.OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase) : records.OrderByDescending(r => r.FullName, StringComparer.OrdinalIgnoreCase),
            1 => _sortAscending ? records.OrderBy(r => r.Language, StringComparer.OrdinalIgnoreCase) : records.OrderByDescending(r => r.Language, StringComparer.OrdinalIgnoreCase),
            2 => _sortAscending ? records.OrderBy(r => r.Stars) : records.OrderByDescending(r => r.Stars),
            3 => _sortAscending ? records.OrderBy(r => r.Status, StringComparer.OrdinalIgnoreCase) : records.OrderByDescending(r => r.Status, StringComparer.OrdinalIgnoreCase),
            4 => _sortAscending ? records.OrderBy(r => r.LastUpdatedUtc, StringComparer.OrdinalIgnoreCase) : records.OrderByDescending(r => r.LastUpdatedUtc, StringComparer.OrdinalIgnoreCase),
            _ => records.OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase)
        };

        _rows.RaiseListChangedEvents = false;
        _rows.Clear();
        foreach (var item in sorted) _rows.Add(item);
        _rows.RaiseListChangedEvents = true;
        _rows.ResetBindings();
        var sortGlyphColumn = _sortColumnIndex == -1 ? 1 : _sortColumnIndex + 2;
        for (int i = 0; i < _grid.Columns.Count; i++)
            _grid.Columns[i].HeaderCell.SortGlyphDirection = i == sortGlyphColumn
                ? (_sortAscending ? SortOrder.Ascending : SortOrder.Descending)
                : SortOrder.None;

        if (selectedIds.Count > 0)
        {
            var firstSelectedIndex = -1;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (selectedIds.Contains(_rows[i].RepositoryId))
                {
                    _grid.Rows[i].Selected = true;
                    if (firstSelectedIndex < 0)
                        firstSelectedIndex = i;
                }
            }

            if (firstSelectedIndex >= 0)
                _grid.CurrentCell = _grid.Rows[firstSelectedIndex].Cells[1];
        }
        else if (_grid.Rows.Count > 0)
        {
            _grid.Rows[0].Selected = true;
            _grid.CurrentCell = _grid.Rows[0].Cells[1];
        }

        ShowSelectedDetails();
    }

    private bool HasRepositoryInfo(RepositoryRecord repository)
    {
        if (!TryGetRepositoryFolder(repository.Url, _output.Text.Trim(), out var folder))
            return false;

        return File.Exists(Path.Combine(folder, "README.html")) &&
               File.Exists(Path.Combine(folder, "RepositoryInfoManifest.json"));
    }

    private void ShowSelectedDetails()
    {
        var selected = SelectedRepositories();
        if (selected.Count == 0)
        {
            _details.Clear();
            return;
        }

        var r = selected[0];
        var prefix = selected.Count > 1
            ? $"Selected repositories: {selected.Count}{Environment.NewLine}{Environment.NewLine}"
            : "";

        _details.Text = prefix +
            $"Name: {r.FullName}{Environment.NewLine}URL: {r.Url}{Environment.NewLine}Description: {r.Description}{Environment.NewLine}Language: {r.Language}{Environment.NewLine}Stars: {r.Stars:N0}{Environment.NewLine}Forks: {r.Forks:N0}{Environment.NewLine}Default branch: {r.DefaultBranch}{Environment.NewLine}Status: {r.Status}{Environment.NewLine}Local path: {r.LocalPath}{Environment.NewLine}{Environment.NewLine}{_db.GetDetailsSummary(r.RepositoryId)}";
    }

    private static string? GetRepositoryFullNameFromUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return null;

        var repository = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase)
            ? parts[1][..^4]
            : parts[1];

        return $"{parts[0]}/{repository}";
    }

    private bool SelectRepositoryFromUrlIfExists()
    {
        var fullName = GetRepositoryFullNameFromUrl(_url.Text.Trim());
        if (string.IsNullOrWhiteSpace(fullName))
            return false;

        var existing = _db.GetRepositories()
            .FirstOrDefault(r => r.FullName.Equals(fullName, StringComparison.OrdinalIgnoreCase));

        if (existing == null)
            return false;

        // Remove any active search filter so the matching catalog row can be displayed.
        if (!string.IsNullOrEmpty(_search.Text))
            _search.Clear();
        else
            RefreshRows(scanArchiveFolders: false);

        var matchingRow = _grid.Rows
            .Cast<DataGridViewRow>()
            .FirstOrDefault(row => row.DataBoundItem is RepositoryRecord record &&
                (record.RepositoryId.Equals(existing.RepositoryId, StringComparison.OrdinalIgnoreCase) ||
                 record.FullName.Equals(existing.FullName, StringComparison.OrdinalIgnoreCase)));

        if (matchingRow == null)
            return false;

        _grid.ClearSelection();
        matchingRow.Selected = true;
        _grid.CurrentCell = matchingRow.Cells[1];
        if (matchingRow.Index >= 0)
            _grid.FirstDisplayedScrollingRowIndex = matchingRow.Index;

        _url.Text = existing.Url;
        _status.Text = $"Existing repository selected: {existing.FullName}";
        AppendLog($"Selected existing catalog entry from URL: {existing.FullName}");
        return true;
    }

    private void AddRepository()
    {
        if(!Uri.TryCreate(_url.Text.Trim(),UriKind.Absolute,out var uri)||uri.Host!="github.com"){MessageBox.Show(this,"Enter a valid https://github.com/owner/repository URL.","Invalid URL");return;}
        var p=uri.AbsolutePath.Trim('/').Split('/',StringSplitOptions.RemoveEmptyEntries);
        if(p.Length<2){MessageBox.Show(this,"The URL must include an owner and repository name.");return;}
        var name=$"{p[0]}/{p[1].Replace(".git","")}";
        var r=new RepositoryRecord{RepositoryId="pending:"+name.ToLowerInvariant(),FullName=name,Url=$"https://github.com/{name}",Status="Registered"};
        try{_db.UpsertRepository(r);_db.LogEvent(r.RepositoryId,"Registered","Repository registered from URL.");RefreshRows();AppendLog($"Registered {name}");}
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Could not add repository");}
    }

    private void UpdateUrlAvailabilityStatus()
    {
        var url = _url.Text.Trim();
        if (string.IsNullOrWhiteSpace(url) ||
            !TryGetRepositoryFolder(url, _output.Text.Trim(), out var target))
            return;

        if (Directory.Exists(target) &&
            (File.Exists(Path.Combine(target, "source.zip")) || Directory.Exists(Path.Combine(target, "source"))))
            _status.Text = $"Local copy found: {Path.GetFileName(target)}. Download Source will ask before replacing it.";
        else
            _status.Text = "No local source copy found for this repository. Download Source can download it.";
    }

    private static bool TryGetRepositoryFolder(string url, string outputRoot, out string target)
    {
        target = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
            return false;
        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        var owner = parts[0];
        var repo = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        var folderName = $"{owner}_{repo}";
        foreach (var invalid in Path.GetInvalidFileNameChars())
            folderName = folderName.Replace(invalid, '_');
        target = Path.Combine(outputRoot, folderName);
        return true;
    }

    private async Task DownloadSelectedOrUrlAsync()
    {
        SelectRepositoryFromUrlIfExists();
        var repositories = GetOperationRepositories();
        if (repositories.Count == 0)
        {
            MessageBox.Show(this, "Select one or more repositories, or enter a valid GitHub repository URL.", "Repositories required");
            return;
        }

        try
        {
            Directory.CreateDirectory(_output.Text.Trim());
            _cts = new CancellationTokenSource();
            SetOperationButtons(false);
            _cancelButton.Enabled = true;

            var completed = 0;
            var skipped = 0;
            var failed = new List<string>();
            var total = repositories.Count;
            var stepsPerRepository = GitHubArchiveService.SourceDownloadSteps;

            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Minimum = 0;
            _progress.Maximum = Math.Max(1, total * stepsPerRepository);
            _progress.Value = 0;

            for (var index = 0; index < total; index++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var repository = repositories[index];
                var repositoryNumber = index + 1;
                var baseStep = index * stepsPerRepository;

                if (!TryGetRepositoryFolder(repository.Url, _output.Text.Trim(), out var existingTarget))
                {
                    failed.Add(repository.FullName);
                    AppendLog($"FAILED {repository.FullName}: invalid repository URL.");
                    continue;
                }

                if (Directory.Exists(existingTarget) &&
                    (File.Exists(Path.Combine(existingTarget, "source.zip")) || Directory.Exists(Path.Combine(existingTarget, "source"))))
                {
                    var answer = MessageBox.Show(this,
                        $"Repository {repositoryNumber}/{total} already exists locally:{Environment.NewLine}{existingTarget}{Environment.NewLine}{Environment.NewLine}" +
                        "Choose Yes to replace its source files, or No to skip this repository.",
                        "Repository already exists",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);

                    if (answer != DialogResult.Yes)
                    {
                        skipped++;
                        AppendLog($"SKIPPED {repository.FullName}: local source already exists.");
                        _progress.Value = Math.Min(_progress.Maximum, baseStep + stepsPerRepository);
                        continue;
                    }
                }

                IProgress<string> progress = new Progress<string>(message =>
                {
                    _status.Text = $"{repositoryNumber}/{total} repositories — {_progress.Value}/{_progress.Maximum} stages — {message}";
                    AppendLog(message);
                });

                Action<int> stepProgress = step =>
                {
                    _progress.Value = Math.Clamp(baseStep + step, _progress.Minimum, _progress.Maximum);
                    _status.Text = $"{repositoryNumber}/{total} repositories — {_progress.Value}/{_progress.Maximum} stages completed";
                };

                try
                {
                    await _archive.DownloadSourceAsync(
                        repository.Url,
                        _output.Text.Trim(),
                        _token.Text,
                        progress,
                        _cts.Token,
                        stepProgress);

                    completed++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failed.Add(repository.FullName);
                    AppendLog($"FAILED {repository.FullName}: {ex.Message}");
                    _progress.Value = Math.Min(_progress.Maximum, baseStep + stepsPerRepository);
                }
            }

            _status.Text = $"Download complete: {completed} downloaded, {skipped} skipped, {failed.Count} failed";
            AppendLog($"Batch source download finished: {completed} downloaded, {skipped} skipped, {failed.Count} failed.");

            var summary = $"Source download finished.{Environment.NewLine}" +
                          $"Selected: {total}{Environment.NewLine}" +
                          $"Downloaded: {completed}{Environment.NewLine}" +
                          $"Skipped: {skipped}{Environment.NewLine}" +
                          $"Failed: {failed.Count}";

            if (failed.Count > 0)
                summary += Environment.NewLine + Environment.NewLine + "Failed repositories:" + Environment.NewLine + string.Join(Environment.NewLine, failed);

            MessageBox.Show(this, summary, "Download Source",
                MessageBoxButtons.OK,
                failed.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (OperationCanceledException)
        {
            AppendLog("Batch source download cancelled.");
            _status.Text = "Cancelled";
        }
        catch (Exception ex)
        {
            AppendLog("ERROR: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Download failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            SetOperationButtons(true);
            _cancelButton.Enabled = false;
            _cts?.Dispose();
            _cts = null;
            RefreshRows();
        }
    }

    private async Task DownloadUserRepositoriesAsync()
    {
        var profileUrl = _url.Text.Trim();
        if (string.IsNullOrWhiteSpace(profileUrl))
        {
            MessageBox.Show(this, "Enter a GitHub user profile URL, for example https://github.com/morluto.", "User profile required");
            return;
        }
        try
        {
            Directory.CreateDirectory(_output.Text.Trim());
            _cts = new CancellationTokenSource();
            SetOperationButtons(false);
            _cancelButton.Enabled = true;
            _progress.Style = ProgressBarStyle.Marquee;
            IProgress<string> listingProgress = new Progress<string>(m => { _status.Text = m; AppendLog(m); });
            var urls = await _archive.GetUserRepositoryUrlsAsync(profileUrl, _token.Text, listingProgress, _cts.Token);
            if (urls.Count == 0)
            {
                MessageBox.Show(this, "No public repositories were found for this user.", "Nothing to archive");
                return;
            }
            var answer = MessageBox.Show(this, $"Found {urls.Count} public repositories. Archive them sequentially using the same workflow as a single repository?{Environment.NewLine}{Environment.NewLine}This downloads public source archives directly from GitHub and does not use the GitHub REST API quota.", "Download user repositories", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) { AppendLog("User repository download cancelled before starting."); return; }
            var completed = 0;
            var skipped = 0;
            var processed = 0;
            var failed = new List<string>();
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Minimum = 0;
            var stepsPerRepository = GitHubArchiveService.SourceDownloadSteps;
            _progress.Maximum = Math.Max(1, urls.Count * stepsPerRepository);
            _progress.Value = 0;
            _status.Text = $"0/{urls.Count} repositories processed — 0/{_progress.Maximum} download stages";
            foreach (var repositoryUrl in urls)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var name = new Uri(repositoryUrl).AbsolutePath.Trim('/');
                var repositoryBaseStep = processed * stepsPerRepository;
                IProgress<string> progress = new Progress<string>(m =>
                {
                    _status.Text = $"{processed}/{urls.Count} repositories processed — {_progress.Value}/{_progress.Maximum} stages — {m}";
                    AppendLog(m);
                });
                Action<int> stepProgress = step =>
                {
                    _progress.Value = Math.Clamp(repositoryBaseStep + step, _progress.Minimum, _progress.Maximum);
                    _status.Text = $"{processed}/{urls.Count} repositories processed — {_progress.Value}/{_progress.Maximum} stages completed";
                };
                try
                {
                    if (TryGetRepositoryFolder(repositoryUrl, _output.Text.Trim(), out var existingTarget) &&
                        Directory.Exists(existingTarget) &&
                        (File.Exists(Path.Combine(existingTarget, "source.zip")) || Directory.Exists(Path.Combine(existingTarget, "source"))))
                    {
                        skipped++;
                        AppendLog($"SKIPPED {name}: a local source archive already exists at {existingTarget}");
                    }
                    else
                    {
                        progress.Report($"Downloading {name} ({processed + 1}/{urls.Count})...");
                        await _archive.DownloadSourceAsync(repositoryUrl, _output.Text.Trim(), _token.Text, progress, _cts.Token, stepProgress);
                        completed++;
                        await Task.Delay(300, _cts.Token);
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { failed.Add(name); AppendLog($"FAILED {name}: {ex.Message}"); }

                processed++;
                _progress.Value = Math.Min(_progress.Maximum, processed * stepsPerRepository);
                _status.Text = $"{processed}/{urls.Count} repositories processed — {_progress.Value}/{_progress.Maximum} stages completed";
            }
            var summary = $"User repository download finished.{Environment.NewLine}Downloaded: {completed}{Environment.NewLine}Skipped (already present): {skipped}{Environment.NewLine}Failed: {failed.Count}";
            if (failed.Count > 0) summary += Environment.NewLine + Environment.NewLine + "Failed repositories:" + Environment.NewLine + string.Join(Environment.NewLine, failed);
            _status.Text = $"User download complete: {completed} successful, {failed.Count} failed";
            AppendLog(summary.Replace(Environment.NewLine, " | "));
            MessageBox.Show(this, summary, "Download user repositories", MessageBoxButtons.OK, failed.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (OperationCanceledException) { AppendLog("Bulk user download cancelled."); _status.Text = "Cancelled"; }
        catch (Exception ex) { AppendLog("ERROR: " + ex.Message); MessageBox.Show(this, ex.Message, "User download failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            SetOperationButtons(true); _cancelButton.Enabled = false; _cts?.Dispose(); _cts = null; RefreshRows();
        }
    }

    private async Task DownloadRepositoryInfoAsync()
    {
        var repositories = GetOperationRepositories();
        if (repositories.Count == 0)
        {
            MessageBox.Show(this, "Select one or more repositories, or enter a valid GitHub repository URL.", "Repositories required");
            return;
        }

        try
        {
            Directory.CreateDirectory(_output.Text.Trim());
            _cts = new CancellationTokenSource();
            SetOperationButtons(false);
            _cancelButton.Enabled = true;
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Minimum = 0;
            _progress.Maximum = Math.Max(1, repositories.Count);
            _progress.Value = 0;

            var completed = 0;
            var failed = new List<string>();

            for (var index = 0; index < repositories.Count; index++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var repository = repositories[index];
                var number = index + 1;

                if (!Uri.TryCreate(repository.Url, UriKind.Absolute, out var uri) ||
                    !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
                {
                    failed.Add(repository.FullName);
                    AppendLog($"FAILED {repository.FullName}: invalid GitHub repository URL.");
                    continue;
                }

                _status.Text = $"{number}/{repositories.Count} repositories — downloading repository information";
                IProgress<string> progress = new Progress<string>(message =>
                {
                    _status.Text = $"{number}/{repositories.Count} repositories — {message}";
                    AppendLog(message);
                });

                try
                {
                    var htmlPath = await _readmeService.DownloadRepositoryInfoAsync(
                        repository.Url,
                        _output.Text.Trim(),
                        _token.Text,
                        progress,
                        _cts.Token);

                    completed++;
                    _progress.Value = number;
                    AppendLog($"Repository information saved for {repository.FullName}: {htmlPath}");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failed.Add(repository.FullName);
                    AppendLog($"FAILED {repository.FullName}: {ex.Message}");
                    _progress.Value = number;
                }
            }

            _status.Text = $"Repository information complete: {completed} downloaded, {failed.Count} failed";
            var summary = $"Repository information download finished.{Environment.NewLine}" +
                          $"Selected: {repositories.Count}{Environment.NewLine}" +
                          $"Downloaded: {completed}{Environment.NewLine}" +
                          $"Failed: {failed.Count}";

            if (failed.Count > 0)
                summary += Environment.NewLine + Environment.NewLine + "Failed repositories:" + Environment.NewLine + string.Join(Environment.NewLine, failed);

            MessageBox.Show(this, summary, "Download Repository Info",
                MessageBoxButtons.OK,
                failed.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Repository information download cancelled";
            AppendLog("Batch repository information download cancelled.");
        }
        catch (Exception ex)
        {
            AppendLog("Repository information error: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Repository information failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            SetOperationButtons(true);
            _cancelButton.Enabled = false;
            _cts?.Dispose();
            _cts = null;
            RefreshRows();
        }
    }

    private async Task ViewDownloadedRepositoryInfoAsync()
    {
        var selected = SelectedRepositories();
        if (selected.Count != 1)
        {
            MessageBox.Show(this,
                selected.Count == 0
                    ? "Select one repository first."
                    : "View Repository Info works on one repository at a time. Select exactly one repository.",
                "View Repository Info");
            return;
        }

        var url = selected[0].Url;
        if (!TryGetRepositoryFolder(url, _output.Text.Trim(), out var target))
        {
            MessageBox.Show(this, "The selected repository does not have a valid local repository folder.", "Repository required");
            return;
        }

        var htmlPath = Path.Combine(target, "README.html");
        var manifestPath = Path.Combine(target, "RepositoryInfoManifest.json");

        if (!File.Exists(htmlPath) || !File.Exists(manifestPath))
        {
            var answer = MessageBox.Show(
                this,
                $"No complete downloaded repository information was found for this repository.{Environment.NewLine}{Environment.NewLine}" +
                $"Repository folder:{Environment.NewLine}{target}{Environment.NewLine}{Environment.NewLine}" +
                "Would you like to download the repository information now?",
                "Repository information not found",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);

            if (answer == DialogResult.Yes)
                await DownloadRepositoryInfoAsync();

            return;
        }

        try
        {
            var name = url;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                name = uri.AbsolutePath.Trim('/');

            using var viewer = new RepositoryInfoForm(htmlPath, name);
            viewer.ShowDialog(this);
            _status.Text = "Repository information viewed offline.";
            AppendLog($"Viewed downloaded repository information offline: {htmlPath}");
        }
        catch (Exception ex)
        {
            AppendLog("Offline repository information error: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Could not view repository information", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetOperationButtons(bool enabled)
    {
        _downloadButton.Enabled = enabled;
        _archiveButton.Enabled = enabled;
        _userDownloadButton.Enabled = enabled;
        _refreshButton.Enabled = enabled;
        _readmeButton.Enabled = enabled;
        _viewReadmeButton.Enabled = enabled;
    }

    private async Task RefreshListAsync()
    {
        try
        {
            Directory.CreateDirectory(_output.Text.Trim());
            RefreshRows();
            var records = _db.GetRepositories();
            if (records.Count == 0)
            {
                AppendLog("Refresh List: no repositories found in the selected archive folder or catalog.");
                return;
            }

            _cts = new CancellationTokenSource();
            SetOperationButtons(false);
            _cancelButton.Enabled = true;
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Minimum = 0;
            _progress.Maximum = Math.Max(1, records.Count);
            _progress.Value = 0;
            var completedIndexes = new HashSet<int>();
            IProgress<string> progress = new Progress<string>(message =>
            {
                AppendLog(message);
                _status.Text = message;
                var closeBracket = message.IndexOf(']');
                var slash = message.IndexOf('/');
                if (message.StartsWith("[", StringComparison.Ordinal) && slash > 1 && closeBracket > slash &&
                    int.TryParse(message.AsSpan(1, slash - 1), out var index) && completedIndexes.Add(index))
                    _progress.Value = Math.Min(_progress.Maximum, completedIndexes.Count);
            });

            var updated = await _archive.RefreshPublicMetadataAsync(records, progress, _cts.Token);
            _status.Text = $"Refresh complete: {updated}/{records.Count} repositories updated";
            AppendLog($"Refresh List completed. Existing folder discovery was preserved; public metadata refreshed for {updated}/{records.Count} repositories.");
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Metadata refresh cancelled";
            AppendLog("Metadata refresh cancelled. The repository list and discovered folders remain available.");
        }
        catch (Exception ex)
        {
            AppendLog("Refresh List error: " + ex);
            MessageBox.Show(this, ex.Message, "Refresh List failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Value = 0;
            SetOperationButtons(true);
            _cancelButton.Enabled = false;
            _cts?.Dispose();
            _cts = null;
            RefreshRows();
        }
    }

    private async Task ArchiveSelectedOrUrlAsync()
    {
        var repositories = GetOperationRepositories();
        if (repositories.Count == 0)
        {
            MessageBox.Show(this, "Select one or more repositories, or enter a valid GitHub repository URL.", "Repositories required");
            return;
        }

        try
        {
            Directory.CreateDirectory(_output.Text.Trim());
            _cts = new CancellationTokenSource();
            SetOperationButtons(false);
            _cancelButton.Enabled = true;

            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Minimum = 0;
            _progress.Maximum = Math.Max(1, repositories.Count);
            _progress.Value = 0;

            var completed = 0;
            var failed = new List<string>();

            for (var index = 0; index < repositories.Count; index++)
            {
                _cts.Token.ThrowIfCancellationRequested();
                var repository = repositories[index];
                var number = index + 1;

                IProgress<string> progress = new Progress<string>(message =>
                {
                    _status.Text = $"{number}/{repositories.Count} repositories — {message}";
                    AppendLog(message);
                });

                try
                {
                    var result = await _archive.ArchiveAsync(
                        repository.Url,
                        _output.Text.Trim(),
                        _token.Text,
                        progress,
                        _cts.Token);

                    completed++;
                    _progress.Value = number;
                    AppendLog($"Archived {result.FullName} to {result.LocalPath}");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failed.Add(repository.FullName);
                    AppendLog($"FAILED {repository.FullName}: {ex.Message}");
                    _progress.Value = number;
                }
            }

            _status.Text = $"Archive complete: {completed} archived, {failed.Count} failed";
            var summary = $"Archive operation finished.{Environment.NewLine}" +
                          $"Selected: {repositories.Count}{Environment.NewLine}" +
                          $"Archived: {completed}{Environment.NewLine}" +
                          $"Failed: {failed.Count}";

            if (failed.Count > 0)
                summary += Environment.NewLine + Environment.NewLine + "Failed repositories:" + Environment.NewLine + string.Join(Environment.NewLine, failed);

            MessageBox.Show(this, summary, "Archive Repository",
                MessageBoxButtons.OK,
                failed.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        catch (OperationCanceledException)
        {
            AppendLog("Batch archive operation cancelled.");
            _status.Text = "Cancelled";
        }
        catch (Exception ex)
        {
            AppendLog("ERROR: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Archive failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Style = ProgressBarStyle.Blocks;
            _progress.Value = 0;
            SetOperationButtons(true);
            _cancelButton.Enabled = false;
            _cts?.Dispose();
            _cts = null;
            RefreshRows();
        }
    }

    private void BrowseOutput()
    {
        using var d=new FolderBrowserDialog{SelectedPath=Directory.Exists(_output.Text)?_output.Text:_defaultOutput,Description="Choose where downloaded source files and repository archives are stored"};
        if(d.ShowDialog(this)==DialogResult.OK)_output.Text=d.SelectedPath;
    }

    private void OpenSelected()
    {
        var selected = SelectedRepositories();
        if (selected.Count != 1)
        {
            MessageBox.Show(this,
                selected.Count == 0
                    ? "Select one archived repository first."
                    : "Open Archive works on one repository at a time. Select exactly one repository.",
                "Open Archive");
            return;
        }

        var r = selected[0];
        if (string.IsNullOrWhiteSpace(r.LocalPath) || !Directory.Exists(r.LocalPath))
        {
            MessageBox.Show(this, "The selected repository does not have a local archive folder.", "Open Archive");
            return;
        }

        Process.Start(new ProcessStartInfo("explorer.exe", r.LocalPath) { UseShellExecute = true });
    }

    private void VerifySelected()
    {
        var selected = SelectedRepositories();
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Select one or more repositories first.", "Archive verification");
            return;
        }

        var valid = 0;
        var report = new StringBuilder();

        foreach (var r in selected)
        {
            var exists = !string.IsNullOrWhiteSpace(r.LocalPath) && Directory.Exists(r.LocalPath);
            var zip = exists && File.Exists(Path.Combine(r.LocalPath, "source.zip"));
            if (exists && zip) valid++;

            report.AppendLine($"{r.FullName}: folder={(exists ? "OK" : "MISSING")}, source.zip={(zip ? "OK" : "MISSING")}");
        }

        report.AppendLine();
        report.Append($"Verified {selected.Count} repositories: {valid} complete, {selected.Count - valid} incomplete.");

        AppendLog(report.ToString());
        MessageBox.Show(this, report.ToString(), "Archive verification",
            MessageBoxButtons.OK,
            valid == selected.Count ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void ExportWebsite()
    {
        var selected = SelectedRepositories();
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Select one or more archived repositories first.", "Export Website");
            return;
        }

        var exported = 0;
        var failed = new List<string>();

        foreach (var r in selected)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(r.LocalPath) || !Directory.Exists(r.LocalPath))
                    throw new InvalidOperationException("Archive folder does not exist.");

                var md = Path.Combine(r.LocalPath, "README.md");
                var readme = File.Exists(md) ? File.ReadAllText(md) : "README was not available in the archive.";
                var html = $"<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>{System.Net.WebUtility.HtmlEncode(r.FullName)}</title><style>body{{font:16px/1.6 system-ui;max-width:1000px;margin:2rem auto;padding:0 1rem}}pre{{white-space:pre-wrap;overflow-wrap:anywhere;background:#f4f4f4;padding:1rem}}</style></head><body><h1>{System.Net.WebUtility.HtmlEncode(r.FullName)}</h1><p>{System.Net.WebUtility.HtmlEncode(r.Description)}</p><p>Stars: {r.Stars:N0} · Forks: {r.Forks:N0} · Language: {System.Net.WebUtility.HtmlEncode(r.Language)}</p><p><a href=\"{System.Net.WebUtility.HtmlEncode(r.Url)}\">Original GitHub repository</a></p><h2>README (Markdown source)</h2><pre>{System.Net.WebUtility.HtmlEncode(readme)}</pre><p>Source files are in the adjacent source directory.</p></body></html>";
                var path = Path.Combine(r.LocalPath, "index.html");
                File.WriteAllText(path, html, Encoding.UTF8);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                AppendLog($"Exported local website: {path}");
                exported++;
            }
            catch (Exception ex)
            {
                failed.Add($"{r.FullName}: {ex.Message}");
                AppendLog($"FAILED export {r.FullName}: {ex.Message}");
            }
        }

        var summary = $"Website export finished.{Environment.NewLine}Selected: {selected.Count}{Environment.NewLine}Exported: {exported}{Environment.NewLine}Failed: {failed.Count}";
        if (failed.Count > 0)
            summary += Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, failed);

        MessageBox.Show(this, summary, "Export Website",
            MessageBoxButtons.OK,
            failed.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void RemoveSelected()
    {
        var selected = SelectedRepositories();
        if (selected.Count == 0)
            return;

        var message = selected.Count == 1
            ? $"Remove {selected[0].FullName} from the catalog? Local files will not be deleted."
            : $"Remove {selected.Count} selected repositories from the catalog? Local files will not be deleted.";

        if (MessageBox.Show(this, message, "Confirm removal",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        using var c = new SqliteConnection($"Data Source={_db.CatalogPath}");
        c.Open();

        using var transaction = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "DELETE FROM Repositories WHERE RepositoryId=@id";
        var parameter = cmd.Parameters.Add("@id", SqliteType.Text);

        foreach (var r in selected)
        {
            parameter.Value = r.RepositoryId;
            cmd.ExecuteNonQuery();
            AppendLog($"Removed catalog entry for {r.FullName}; local archive retained.");
        }

        transaction.Commit();
        RefreshRows();
        _status.Text = $"Removed {selected.Count} repository catalog entr{(selected.Count == 1 ? "y" : "ies")}. Local files were retained.";
    }

    private void ChangeFont(int delta)
    {
        _fontSize = Math.Clamp(_fontSize + delta, 7f, 24f);
        ApplyFont(this, new Font("Segoe UI", _fontSize));

        _grid.RowTemplate.Height = Math.Max(22, (int)Math.Ceiling(_fontSize * 2.4));
        _grid.ColumnHeadersHeight = Math.Max(26, (int)Math.Ceiling(_fontSize * 2.8));

        // Recalculate nested AutoSize/FlowLayoutPanel/TableLayoutPanel dimensions
        // after either font increase or decrease so the action rows reflow correctly
        // and the grid never overlaps or covers the buttons.
        PerformLayoutRecursive(this);

        _status.Text = $"Font: {_fontSize:0.#} pt | Catalog: {_db.CatalogPath} | Details: {_db.DetailsPath}";
    }

    private static void ApplyFont(Control parent, Font font)
    {
        parent.Font = font;
        foreach (Control child in parent.Controls)
            ApplyFont(child, font);
    }

    private static void PerformLayoutRecursive(Control parent)
    {
        foreach (Control child in parent.Controls)
            PerformLayoutRecursive(child);

        parent.PerformLayout();
    }
    private void SaveSessionLog()
    {
        var contents = _log.Text;
        if (string.IsNullOrWhiteSpace(contents))
            return;

        try
        {
            const string logDirectory = @"D:\GithubExplorer\Logs";
            Directory.CreateDirectory(logDirectory);

            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var sequence = 1;
            string path;

            do
            {
                path = Path.Combine(logDirectory, $"GitHubExplorer_{timestamp}_{sequence:000}.log");
                sequence++;
            }
            while (File.Exists(path));

            File.WriteAllText(path, contents, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                $"The session log could not be saved.\n\n{ex.Message}",
                "Log save failed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void AppendLog(string message)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => AppendLog(message)));
            return;
        }

        _log.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
    }
}
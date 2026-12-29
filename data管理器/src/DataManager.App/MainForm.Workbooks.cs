using DataManager.Core.Domain;
using DataManager.Core.Workbooks;

namespace DataManager.App;

public sealed partial class MainForm
{
    private bool _workbookBusy;
    private enum PageTransferFormat { Cancel, Workbook, WideCsv, LegacyCsv }

    private async void ImportCsv()
    {
        if (_workbookBusy) return;
        if (!_businessEditor.Visible || _businessKind is not { } kind) { ImportLegacyCsv(); return; }
        if (!PreparePendingEdits() || !_businessEditor.Flush()) return;
        var format = ChoosePageTransferFormat(import: true);
        if (format == PageTransferFormat.LegacyCsv) { ImportLegacyCsv(); return; }
        if (format == PageTransferFormat.WideCsv)
        {
            using var csvDialog = new OpenFileDialog
            {
                Filter = "单表 CSV (*.csv)|*.csv", Title = "导入当前业务页单表 CSV", CheckFileExists = true
            };
            if (csvDialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var result = new PageWideCsvService(_workspace).Import(kind, csvDialog.FileName);
                RefreshSavedNames(); RefreshBusinessSelection(); RefreshDirtyState();
                SetStatus(result.ChangedCells == 0
                    ? "单表 CSV 与当前草稿相同，没有需要导入的字段。"
                    : $"已从单表 CSV 导入 {result.Tables.Count} 张物理表、{result.ChangedCells} 个字段进入一条可撤销草稿。");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "单表 CSV 导入失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            return;
        }
        if (format != PageTransferFormat.Workbook) return;
        using var dialog = new OpenFileDialog { Filter = "业务页工作簿 (*.xlsx)|*.xlsx", Title = "导入当前业务页工作簿", CheckFileExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var service = new PageWorkbookService(_workspace);
            var preview = await RunWorkbookIo(() => service.PreviewImport(kind, dialog.FileName), "正在预检工作簿…");
            if (preview.ChangedCells == 0) { SetStatus("工作簿与当前草稿相同，没有需要导入的字段。"); return; }
            using var review = new WorkbookImportPreviewDialog(preview);
            if (review.ShowDialog(this) != DialogResult.OK) return;
            var count = service.ApplyImport(preview);
            RefreshSavedNames(); RefreshBusinessSelection(); RefreshDirtyState();
            SetStatus($"已将 {count} 个工作簿字段加入一条可撤销草稿；保存后写回游戏文件。");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "工作簿导入失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private async void ExportCsv()
    {
        if (_workbookBusy) return;
        if (!_businessEditor.Visible || _businessKind is not { } kind) { ExportLegacyCsv(); return; }
        if (!PreparePendingEdits() || !_businessEditor.Flush()) return;
        var format = ChoosePageTransferFormat(import: false);
        if (format == PageTransferFormat.LegacyCsv) { ExportLegacyCsv(); return; }
        if (format == PageTransferFormat.WideCsv)
        {
            using var csvDialog = new SaveFileDialog
            {
                Filter = "单表 CSV (*.csv)|*.csv", DefaultExt = "csv", AddExtension = true,
                FileName = PageWideTableService.GetPageDisplayName(kind) + ".csv",
                Title = "导出当前业务页单表 CSV"
            };
            if (csvDialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var result = new PageWideCsvService(_workspace).Export(kind, csvDialog.FileName);
                SetStatus($"当前业务页已导出为单表 CSV：{result.RowCount} 行 × {result.ColumnCount} 列。");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "单表 CSV 导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            return;
        }
        if (format != PageTransferFormat.Workbook) return;
        using var dialog = new SaveFileDialog
        {
            Filter = "业务页工作簿 (*.xlsx)|*.xlsx", DefaultExt = "xlsx", AddExtension = true,
            FileName = string.Concat((_moduleTabs.SelectedTab?.Text ?? kind.ToString()).Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character)) + ".xlsx",
            Title = "导出当前业务页工作簿"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var service = new PageWorkbookService(_workspace);
            await RunWorkbookIo(() => { service.Export(kind, dialog.FileName); return true; }, "正在导出工作簿…");
            SetStatus($"当前业务页已导出为一个工作簿：{dialog.FileName}");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "工作簿导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private PageTransferFormat ChoosePageTransferFormat(bool import)
    {
        using var chooser = new Form
        {
            Text = import ? "导入格式" : "导出格式", StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, ClientSize = new Size(460, 204),
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, AutoScaleMode = AutoScaleMode.Dpi
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), RowCount = 4, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 34));
        layout.Controls.Add(new Label
        {
            Text = "单表 CSV 将一个业务页的全部字段合并为一个宽表，便于直接查找替换；旧 CSV 目录仅用于兼容历史文件。",
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        var wide = new Button { Text = "单表 CSV（整页合并）", DialogResult = DialogResult.Yes, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 4) };
        var workbook = new Button { Text = "Excel 工作簿（多工作表）", DialogResult = DialogResult.OK, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 4) };
        var legacy = new Button { Text = "兼容旧 CSV 目录（每物理表一个文件）", DialogResult = DialogResult.Retry, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 0) };
        layout.Controls.Add(wide, 0, 1); layout.Controls.Add(workbook, 0, 2); layout.Controls.Add(legacy, 0, 3);
        chooser.Controls.Add(layout);
        chooser.AcceptButton = wide;
        return chooser.ShowDialog(this) switch
        {
            DialogResult.Yes => PageTransferFormat.WideCsv,
            DialogResult.OK => PageTransferFormat.Workbook,
            DialogResult.Retry => PageTransferFormat.LegacyCsv,
            _ => PageTransferFormat.Cancel
        };
    }

    private async Task<T> RunWorkbookIo<T>(Func<T> operation, string status)
    {
        _workbookBusy = true; UseWaitCursor = true; SetStatus(status);
        Enabled = false;
        try { return await Task.Run(operation); }
        finally { Enabled = true; UseWaitCursor = false; _workbookBusy = false; }
    }

    internal async Task<int> ImportWorkbookForSmokeTest(BusinessPageKind kind, string path, bool apply)
    {
        if (!PreparePendingEdits() || !_businessEditor.Flush()) throw new InvalidOperationException("当前输入验证失败。");
        var service = new PageWorkbookService(_workspace);
        var preview = await RunWorkbookIo(() => service.PreviewImport(kind, path), "正在预检工作簿…");
        if (!apply) return preview.ChangedCells;
        var count = service.ApplyImport(preview);
        RefreshSavedNames(); RefreshBusinessSelection(); RefreshDirtyState(); return count;
    }

    internal async Task ExportWorkbookForSmokeTest(BusinessPageKind kind, string path)
    {
        if (!PreparePendingEdits() || !_businessEditor.Flush()) throw new InvalidOperationException("当前输入验证失败。");
        await RunWorkbookIo(() => { new PageWorkbookService(_workspace).Export(kind, path); return true; }, "正在导出工作簿…");
    }
}

internal sealed class WorkbookImportPreviewDialog : Form
{
    internal WorkbookImportPreviewDialog(PageWorkbookImportPreview preview)
    {
        Text = $"导入预览 · {preview.ChangedCells} 个字段"; StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1040, 640); MinimumSize = new Size(780, 420); ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            RowHeadersVisible = false, AutoGenerateColumns = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle, SelectionMode = DataGridViewSelectionMode.FullRowSelect
        };
        foreach (var (property, caption, weight) in new[]
        {
            ("Sheet", "工作表", 19f), ("Cell", "单元格", 9f), ("Id", "编号", 9f),
            ("Field", "字段", 19f), ("OldValue", "当前值", 22f), ("NewValue", "导入值", 22f)
        }) grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = property, HeaderText = caption, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.VirtualMode = true;
        grid.CellValueNeeded += (_, args) =>
        {
            if (args.RowIndex < 0 || args.RowIndex >= preview.Changes.Count) return;
            var change = preview.Changes[args.RowIndex];
            args.Value = args.ColumnIndex switch { 0 => change.Sheet, 1 => change.Cell, 2 => change.Id, 3 => change.Field, 4 => change.OldValue, _ => change.NewValue };
        };
        grid.RowCount = preview.ChangedCells;
        if (preview.Warnings.Count > 0)
        {
            var warnings = new TextBox
            {
                Dock = DockStyle.Top, Height = 94, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Info,
                Text = string.Join(Environment.NewLine, preview.Warnings) + "\r\n效果切换只修改效果索引，其余字段按本次导入内容处理。"
            };
            Controls.Add(warnings);
        }
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(8), FlowDirection = FlowDirection.RightToLeft };
        var confirm = new Button { Text = "确认加入草稿", DialogResult = DialogResult.OK, AutoSize = true, Height = 30 };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true, Height = 30 };
        footer.Controls.Add(confirm); footer.Controls.Add(cancel);
        Controls.Add(grid); Controls.Add(footer); AcceptButton = confirm; CancelButton = cancel;
    }
}

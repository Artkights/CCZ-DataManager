using System.Drawing;
using UiManager.Core.Commit;
using UiManager.Core.Dialogs;
using UiManager.Core.Scenes;

namespace UiManager.Core.Editing;

/// <summary>场景编辑会话：所有改动先落在内存 exe 副本，保存时统一交给 UiCommitService。</summary>
public sealed class SceneEditSession
{
    private readonly UiWorkspace _workspace;
    private readonly DialogBaseUnit _unit;
    private readonly byte[] _exe;
    private readonly HashSet<string> _dirty = new(StringComparer.OrdinalIgnoreCase);

    public SceneEditSession(UiWorkspace workspace, DialogBaseUnit unit)
    {
        _workspace = workspace;
        _unit = unit;
        _exe = workspace.ExeBytes.ToArray();
        Undo = new SceneUndoStack();
    }

    public SceneUndoStack Undo { get; }
    public IReadOnlyCollection<string> DirtyDialogs => _dirty;
    public bool HasChanges => _dirty.Count > 0;
    public int ChangeCount => _dirty.Count;
    public byte[] WorkingExe => _exe;
    public DialogBaseUnit Unit => _unit;

    public bool SetControlRect(string dialogKey, DialogItem item, Rectangle targetPx, Rectangle parentPx)
    {
        var resource = _workspace.Dialogs.Find(dialogKey);
        if (resource?.Template == null || resource.Variant == null) return false;

        short x = _unit.FromPxX(targetPx.X - parentPx.X);
        short y = _unit.FromPxY(targetPx.Y - parentPx.Y);
        short cx = (short)Math.Max(1, (int)_unit.FromPxX(targetPx.Width));
        short cy = (short)Math.Max(1, (int)_unit.FromPxY(targetPx.Height));

        var before = (item.X, item.Y, item.Cx, item.Cy);
        if (before == (x, y, cx, cy)) return false;

        ApplyRect(resource, item, x, y, cx, cy);
        Undo.Push($"移动控件 {item.Id}", () => ApplyRect(resource, item, before.X, before.Y, before.Cx, before.Cy),
            () => ApplyRect(resource, item, x, y, cx, cy));
        return true;
    }

    private void ApplyRect(DialogResource resource, DialogItem item, short x, short y, short cx, short cy)
    {
        var original = ResourceBytes(resource);
        var bytes = DialogEditor.SetItemRect(original, resource.Template!, resource.Variant!, item, x, y, cx, cy);
        CommitResource(resource, bytes);
    }

    public bool SetControlText(string dialogKey, DialogItem item, string text)
    {
        var resource = _workspace.Dialogs.Find(dialogKey);
        if (resource?.Template == null || resource.Variant == null) return false;

        var previous = item.Title;
        var next = DialogEditor.FixedText(text, previous.Raw.Length);
        if (previous.Raw.AsSpan().SequenceEqual(next.Raw)) return false;

        var original = ResourceBytes(resource);
        var bytes = DialogEditor.SetItemText(original, resource.Template, resource.Variant, item, text);
        CommitResource(resource, bytes);

        Undo.Push($"改文本 控件 {item.Id}", () =>
        {
            item.Title = previous;
            Reapply(resource);
        }, () =>
        {
            item.Title = next;
            Reapply(resource);
        });
        return true;
    }

    /// <summary>改对话框自身尺寸；默认把贴右/贴下的控件随之平移，表格类控件随宽度增长。</summary>
    public (bool Applied, string Detail) ResizeDialog(string dialogKey, short newCx, short newCy)
    {
        var resource = _workspace.Dialogs.Find(dialogKey);
        if (resource?.Template == null || resource.Variant == null)
            return (false, "对话框不可用。");

        var template = resource.Template;
        if (newCx <= 0 || newCy <= 0) return (false, "尺寸必须为正。");
        if (newCx > 32767 || newCy > 32767) return (false, "超出 int16 上限。");
        if (newCx == template.Cx && newCy == template.Cy) return (false, "尺寸未变化。");

        short oldCx = template.Cx, oldCy = template.Cy;
        int deltaX = newCx - oldCx, deltaY = newCy - oldCy;
        var originals = template.Items.Select(i => (i.X, i.Y, i.Cx, i.Cy)).ToArray();
        var moved = new List<(DialogItem Item, short X, short Y, short Cx, short Cy)>();

        foreach (var item in template.Items)
        {
            short x = item.X, y = item.Y, cx = item.Cx, cy = item.Cy;
            bool nearRight = oldCx - (item.X + item.Cx) <= 4;
            bool nearBottom = oldCy - (item.Y + item.Cy) <= 4;
            bool stretch = IsStretchable(item);

            if (deltaX != 0 && nearRight) x = (short)(item.X + deltaX);
            if (deltaY != 0 && nearBottom) y = (short)(item.Y + deltaY);
            if (deltaX != 0 && stretch) cx = (short)Math.Max(1, item.Cx + deltaX);
            if (deltaY != 0 && stretch && nearBottom) cy = (short)Math.Max(1, item.Cy + deltaY);

            if (x != item.X || y != item.Y || cx != item.Cx || cy != item.Cy)
                moved.Add((item, x, y, cx, cy));
        }

        void ApplyTo(int cx, int cy, IReadOnlyList<(DialogItem Item, short X, short Y, short Cx, short Cy)>? changes)
        {
            template.Cx = (short)cx;
            template.Cy = (short)cy;
            for (int i = 0; i < template.Items.Count; i++)
            {
                var item = template.Items[i];
                item.X = originals[i].X;
                item.Y = originals[i].Y;
                item.Cx = originals[i].Cx;
                item.Cy = originals[i].Cy;
            }
            if (changes != null)
                foreach (var (item, x, y, cx2, cy2) in changes)
                {
                    item.X = x; item.Y = y; item.Cx = cx2; item.Cy = cy2;
                }
            Reapply(resource);
        }

        ApplyTo(newCx, newCy, moved);
        Undo.Push($"对话框 {dialogKey} 尺寸 {oldCx}×{oldCy}→{newCx}×{newCy}",
            () => ApplyTo(oldCx, oldCy, null),
            () => ApplyTo(newCx, newCy, moved));

        return (true, $"尺寸 {oldCx}×{oldCy} → {newCx}×{newCy}，随动控件 {moved.Count} 个");
    }

    private static bool IsStretchable(DialogItem item)
    {
        var text = item.ClassText;
        return text.Contains("ListView", StringComparison.OrdinalIgnoreCase)
               || text.Contains("SysTab", StringComparison.OrdinalIgnoreCase)
               || text.Contains("ListBox", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Edit", StringComparison.OrdinalIgnoreCase);
    }

    private byte[] ResourceBytes(DialogResource resource) =>
        _exe.AsSpan(resource.FileOffset, (int)resource.Size).ToArray();

    private void CommitResource(DialogResource resource, byte[] bytes)
    {
        if (bytes.Length != resource.Size)
            throw new InvalidOperationException(
                $"模板长度变化 {resource.Size}→{bytes.Length}，本期仅支持等长写入。");
        Buffer.BlockCopy(bytes, 0, _exe, resource.FileOffset, bytes.Length);
        _dirty.Add(resource.Key);
    }

    private void Reapply(DialogResource resource)
    {
        var bytes = DialogTemplateWriter.Write(resource.Template!, resource.Variant!);
        CommitResource(resource, bytes);
    }

    /// <summary>把四个标题艺术字位置写入 Ekd5 的标签位置表（必要时先注入代码桩）。</summary>
    public void ApplyTitleLabels(IReadOnlyList<Point> bufferPositions)
    {
        var patched = TitleLabelPatch.Apply(_exe, bufferPositions);
        Buffer.BlockCopy(patched, 0, _exe, 0, _exe.Length);
        _dirty.Add("title-labels");
    }

    /// <summary>恢复标题标签的原始代码/位置表（保存后写入）。</summary>
    public void RestoreTitleLabels()
    {
        var restored = TitleLabelPatch.Restore(_exe);
        Buffer.BlockCopy(restored, 0, _exe, 0, _exe.Length);
        _dirty.Add("title-labels");
    }

    public IReadOnlyList<FileChange> BuildChanges()
    {
        if (_dirty.Count == 0) return Array.Empty<FileChange>();
        return new[] { new FileChange("Ekd5.exe", _workspace.ExeBytes, _exe) };
    }

    public void Discard()
    {
        Array.Copy(_workspace.ExeBytes, _exe, _exe.Length);
        _dirty.Clear();
        Undo.Clear();
    }
}

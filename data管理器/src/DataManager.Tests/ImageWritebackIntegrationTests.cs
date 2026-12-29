using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using DataManager.App;
using DataManager.Core.Binary;
using DataManager.Images;
using ImageManager.App;
using ImageManager.Core;

namespace DataManager.Tests;

/// <summary>Runs the real integrated gallery, modal editor and immediate-save transaction.</summary>
internal static class ImageWritebackIntegrationTests
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static void CheckOrphan(string source, bool crud = false)
    {
        var root = TestSupport.CreateCoreCopy(source, false);
        try
        {
            var path = Path.Combine(root, "Pmapobj.e5");
            File.Copy(Path.Combine(source, "Pmapobj.e5"), path);
            var hash = HashService.Sha256(path);
            var archive = E5Archive.OpenFresh(path);
            var n = archive.Entries.Count;
            var count = n + 2 + n % 2;
            TestSupport.Assert(crud || n % 2 == 1, "本回归需要奇数条目样本");
            var profile = new ProjectProfileService().Detect(root);
            var resource = new ImageCatalogService().BuildCatalog(profile).Single(r => r.Kind == ResourceKind.RComposite);
            var png = Path.Combine(root, "test.png");
            using (var image = new Bitmap(48, 1280))
            {
                using (var g = Graphics.FromImage(image)) g.Clear(Color.Teal);
                image.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            }
            var request = new ImageImportRequest(profile, resource, ImageImportOperation.Append,
                [new(null, "front", png), new(null, "back", png)], ImageImportOutputFormat.Bmp);
            var importer = new ImageImportPreparationService();
            if (n % 2 == 1) foreach (int? wrong in new int?[] { null, n - 2 })
            {
                using var blocked = importer.PrepareAsync(request with { ConfirmedOrphanFront = wrong }).GetAwaiter().GetResult();
                TestSupport.Assert(!blocked.CanCommit, "未经确认或编号过期仍允许补图");
            }
            using var ready = importer.PrepareAsync(request with { ConfirmedOrphanFront = n % 2 == 1 ? n : null }).GetAwaiter().GetResult();
            TestSupport.Assert(ready.CanCommit && HashService.Sha256(path) == hash, string.Join("；", ready.Rows.Select(row => row.Error)));
            var result = ProjectImageHistory.Commit(profile, ready.Plan!);
            TestSupport.Assert(result.Success, string.Join("；", result.Diagnostics));
            var after = E5Archive.OpenFresh(path);
            TestSupport.Assert(after.Entries.Count == count && (n % 2 == 0 || after.ReadDecoded(n+1).AsSpan().SequenceEqual(archive.ReadDecoded(n))),
                "末尾补图或新增数量不正确");
            for (int i = 1; i <= n; i++)
                TestSupport.Assert(after.ReadStored(i).AsSpan().SequenceEqual(archive.ReadStored(i)), $"旧图 {i} 发生变化");
            if (crud)
            {
                LogicalImageAsset Last()
                {
                    var catalog = new ImageCatalogService();
                    return catalog.ReadAssets(profile, catalog.BuildCatalog(profile).Single(r => r.Kind == ResourceKind.RComposite))[^1];
                }
                var front = after.ReadDecoded(count - 1);
                var back = after.ReadDecoded(count);
                var appendedHash = HashService.Sha256(path);
                var second = Path.Combine(root, "new.png");
                using (var image = new Bitmap(48, 1280))
                {
                    using (var g = Graphics.FromImage(image)) g.Clear(Color.Red);
                    image.Save(second, System.Drawing.Imaging.ImageFormat.Png);
                }
                var replace = new ImageImportRequest(profile, resource, ImageImportOperation.Replace,
                    [new(Last(), "front", second)], ImageImportOutputFormat.Bmp);
                using var prep = importer.PrepareAsync(replace).GetAwaiter().GetResult();
                TestSupport.Assert(prep.CanCommit, string.Join("；", prep.Rows.Select(row => row.Error)));
                var changed = ProjectImageHistory.Commit(profile, prep.Plan!);
                TestSupport.Assert(changed.Success, string.Join("；", changed.Diagnostics));
                var current = E5Archive.OpenFresh(path);
                TestSupport.Assert(!current.ReadDecoded(count - 1).AsSpan().SequenceEqual(front)
                    && current.ReadDecoded(count).AsSpan().SequenceEqual(back), "替换前图或保留后图失败");
                var changedHash = HashService.Sha256(path);
                var deletion = new ImageMutationService(ProjectImageHistory.Create(profile)).PlanDelete(profile, [Last()]);
                var removed = ProjectImageHistory.Commit(profile, deletion with { RequiresRiskConfirmation = false });
                TestSupport.Assert(removed.Success && E5Archive.OpenFresh(path).Entries.Count == count - 2, "删除失败");
                var history = new ResourceHistoryAdapter();
                TestSupport.Assert(history.Undo(root, removed.HistoryId!).Success && HashService.Sha256(path) == changedHash, "撤销删除失败");
                TestSupport.Assert(history.Undo(root, changed.HistoryId!).Success && HashService.Sha256(path) == appendedHash, "撤销替换失败");
                Console.WriteLine("R_CRUD_OK");
            }
            TestSupport.Assert(new ResourceHistoryAdapter().Undo(root, result.HistoryId!).Success && HashService.Sha256(path) == hash,
                "撤回后未恢复原档案");
            Console.WriteLine($"R_ORPHAN_OK {n} -> {count} -> {n}");
        }
        finally { Directory.Delete(root, true); }
    }

    public static void Run(string repository)
    {
        var source = Path.Combine(repository, "基底", "加强版6.5未加密版");
        var originalHashes = new[] { "Data.e5", "Star.e5", "Imsg.e5", "Ekd5.exe" }
            .ToDictionary(name => name, name => HashService.Sha256(Path.Combine(source, name)));
        var root = TestSupport.CreateCoreCopy(source);
        try
        {
            var colors = Enumerable.Range(0, 256).Select(i => Color.FromArgb(i, i, i)).ToArray();
            colors[0] = Color.Magenta; colors[1] = Color.Black; colors[2] = Color.White;
            var palette = colors.SelectMany(color => new[] { color.B, color.R, color.G }).ToArray();
            File.WriteAllBytes(Path.Combine(root, "Spalet.e5"), Archive([palette]));
            File.WriteAllBytes(Path.Combine(root, "Pmapobj.e5"), Archive([
                Enumerable.Repeat((byte)1, 48 * 64 * 20).ToArray(),
                Enumerable.Repeat((byte)2, 48 * 64 * 20).ToArray()]));
            foreach (var spec in new[] { ("mov", 48, 11), ("atk", 64, 12), ("spc", 48, 5) })
                File.WriteAllBytes(Path.Combine(root, "Unit_" + spec.Item1 + ".e5"), Archive(
                    Enumerable.Range(1, 242).Select(_ => Enumerable.Repeat((byte)1,
                        spec.Item2 * spec.Item2 * spec.Item3).ToArray()).ToArray()));

            using var form = new MainForm(openDefaultProject: false)
            {
                StartPosition = FormStartPosition.Manual, Location = new(-30000, -30000),
                ShowInTaskbar = false, Size = new(1250, 900)
            };
            form.Show();
            form.LoadProjectForSmokeTest(root);
            form.SelectModuleForSmokeTest("__resources");
            var panel = Descendants(form).OfType<IntegratedResourcePanel>().Single();
            panel.ShowCategory("R"); Wait(panel);
            var page = CurrentPage(panel);
            TestSupport.Assert(panel.ExecuteShortcut(Keys.Control | Keys.F) && panel.SearchFocused, "搜索未聚焦");
            var search = Descendants(panel).OfType<TextBox>().Single(t => t.Focused);
            search.Text = "0";
            TestSupport.Assert(!panel.ExecuteShortcut(Keys.Delete) && !panel.ExecuteShortcut(Keys.Space)
                && !panel.ExecuteShortcut(Keys.Control | Keys.A), "搜索输入被图库截获");
            TestSupport.Assert(panel.ExecuteShortcut(Keys.Escape) && search.TextLength == 0, "搜索未清空");
            panel.ExecuteShortcut(Keys.Enter);
            Wait(panel);
            TestSupport.Assert(!panel.SearchFocused && panel.ExecuteShortcut(Keys.Control | Keys.Shift | Keys.A), "图库未恢复焦点");
            var gallery = Descendants(page).OfType<VirtualImageGallery>().Single();
            var card = gallery.RealizedControls.First();
            var thumbnail = Descendants(card).OfType<PictureBox>().First();
            typeof(Control).GetMethod("OnMouseDoubleClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(thumbnail, [new MouseEventArgs(MouseButtons.Left, 2, 2, 2, 0)]);
            TestSupport.Assert(gallery.SelectedItems.Count == 1 && gallery.SelectedItems[0] == card.Tag as LogicalImageAsset, "双击未单选目标图");
            panel.ExecuteShortcut(Keys.Control | Keys.Shift | Keys.A);
            TestSupport.Assert(gallery.SelectedItems.Count == 0, "取消全选失败");
            Select(page, 0);
            var rPath = Path.Combine(root, "Pmapobj.e5");
            var rBefore = File.ReadAllBytes(rPath);
            var events = 0;
            page.ResourcesChanged += _ => events++;
            Edit(page, editor => Erase(editor, "Pmapobj", new(5, 5)));
            Wait(panel);
            TestSupport.Assert(events == 1, "R像素真实提交没有通知资源缓存刷新。");
            var expectedR = E5Archive.Parse(rPath, rBefore).ReadDecoded(1);
            expectedR[5 * 48 + 5] = 0;
            AssertEntry(rPath, 1, expectedR, "R黑色橡皮擦没有写为透明索引。");
            TestSupport.Assert(E5Archive.OpenFresh(rPath).ReadStored(2).SequenceEqual(
                E5Archive.Parse(rPath, rBefore).ReadStored(2)), "R正面编辑覆盖了背面。");
            TestSupport.Assert(Status(page).Contains("保存", StringComparison.Ordinal), "R真实保存没有显示成功。");

            var rAfter = File.ReadAllBytes(rPath);
            var history = new ResourceHistoryAdapter();
            var entries = history.List(root);
            var operation = entries.Single(entry => entry.CanUndo).OperationId;
            Edit(page, _ => { });
            Wait(panel);
            TestSupport.Assert(File.ReadAllBytes(rPath).SequenceEqual(rAfter) && events == 1 &&
                history.List(root).Count == entries.Count, "无变化像素确认改写了文件、刷新缓存或产生成功历史。");
            TestSupport.Assert(Status(page).Contains("未产生", StringComparison.Ordinal), "无变化确认没有给出明确提示。");

            panel.ShowCategory("S"); Wait(panel);
            page = CurrentPage(panel); Select(page, 242);
            var atkPath = Path.Combine(root, "Unit_atk.e5");
            var atkBefore = File.ReadAllBytes(atkPath);
            var movBefore = File.ReadAllBytes(Path.Combine(root, "Unit_mov.e5"));
            var spcBefore = File.ReadAllBytes(Path.Combine(root, "Unit_spc.e5"));
            Edit(page, editor => Erase(editor, "Unit_atk", new(7, 64 * 6 + 9)));
            Wait(panel);
            var expectedAtk = E5Archive.Parse(atkPath, atkBefore).ReadDecoded(242);
            expectedAtk[(64 * 6 + 9) * 64 + 7] = 0;
            AssertEntry(atkPath, 242, expectedAtk, "S物理242攻击中间帧擦除没有真实写回。");
            var beforeArchive = E5Archive.Parse(atkPath, atkBefore);
            var afterArchive = E5Archive.OpenFresh(atkPath);
            TestSupport.Assert(Enumerable.Range(1, 241).All(id => beforeArchive.ReadStored(id)
                .SequenceEqual(afterArchive.ReadStored(id))), "S修改写到了其他人物或兵种物理槽。");
            // Decoded bytes are the invariant for a no-op companion strip; compression may differ.
            foreach (var (name, before) in new[] { ("Unit_mov.e5", movBefore), ("Unit_spc.e5", spcBefore) })
            {
                var path = Path.Combine(root, name);
                TestSupport.Assert(E5Archive.OpenFresh(path).ReadDecoded(242).SequenceEqual(
                    E5Archive.Parse(path, before).ReadDecoded(242)), "S攻击编辑改变了其他动作帧。");
            }

            panel.ShowCategory("R"); Wait(panel);
            AssertEntry(rPath, 1, expectedR, "切换图库后R修改丢失。");
            panel.ClearProject(); panel.LoadProject(root, "R"); Wait(panel);
            AssertEntry(rPath, 1, expectedR, "重开项目后R修改丢失。");
            AssertEntry(atkPath, 242, expectedAtk, "重开项目后S修改丢失。");

            // Restore the latest S operation before the original R operation.
            var sOperation = history.List(root).Last(entry => entry.CanUndo && entry.Targets.Any(path =>
                Path.GetFileName(path).Equals("Unit_atk.e5", StringComparison.OrdinalIgnoreCase))).OperationId;
            TestSupport.Assert(history.Undo(root, sOperation).Success && File.ReadAllBytes(atkPath).SequenceEqual(atkBefore),
                "S真实界面编辑撤回未恢复物理文件。");
            TestSupport.Assert(history.Redo(root, sOperation).Success, "S真实界面编辑重做失败。");
            AssertEntry(atkPath, 242, expectedAtk, "S真实界面编辑重做未恢复像素。");
            TestSupport.Assert(history.Undo(root, operation).Success && File.ReadAllBytes(rPath).SequenceEqual(rBefore),
                "R真实界面编辑撤回未恢复物理文件。");
            TestSupport.Assert(history.Redo(root, operation).Success, "R真实界面编辑重做失败。");
            AssertEntry(rPath, 1, expectedR, "R真实界面编辑重做未恢复像素。");
            form.Close();
            Console.WriteLine("IMAGE_WRITEBACK_INTEGRATION_OK: integrated R/S modal eraser → immediate save → fresh disk decode; no-change/history; switch/reopen; undo/redo.");
        }
        finally
        {
            foreach (var pair in originalHashes)
                TestSupport.Assert(HashService.Sha256(Path.Combine(source, pair.Key)) == pair.Value, "集成测试修改了原始基底：" + pair.Key);
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(root, true);
        }
    }

    private static void Select(ImageGridPage page, int id)
    {
        var assets = (IEnumerable<LogicalImageAsset>)page.GetType().GetField("_assets", Members)!.GetValue(page)!;
        var selected = assets.Single(asset => asset.LogicalId == id);
        Descendants(page).OfType<VirtualImageGallery>().Single().SelectItem(selected.StablePhysicalId);
        Invoke(page, "ActivatePreview", selected);
    }

    private static void Erase(PixelEditorDialog editor, string sourceName, Point local)
    {
        var canvas = Descendants(editor).Single(control => control.Name == "PixelCanvas");
        var sections = (IReadOnlyList<PixelEditorSection>)canvas.GetType().GetField("_sections", Members)!.GetValue(canvas)!;
        var section = sections.First(item => Path.GetFileName(item.SourceFile).Contains(sourceName, StringComparison.OrdinalIgnoreCase));
        canvas.GetType().GetProperty("Zoom", Members)!.SetValue(canvas, 1d);
        var toolType = canvas.GetType().Assembly.GetType("ImageManager.App.PixelTool")!;
        canvas.GetType().GetProperty("Tool", Members)!.SetValue(canvas, Enum.Parse(toolType, "Eraser"));
        var point = new Point(section.Bounds.X + local.X, section.Bounds.Y + local.Y);
        Invoke(canvas, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0));
        Invoke(canvas, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0));
    }

    private static void Edit(ImageGridPage page, Action<PixelEditorDialog> action)
    {
        Exception? callbackError = null;
        var elapsed = Stopwatch.StartNew();
        using var timer = new System.Windows.Forms.Timer { Interval = 30 };
        timer.Tick += (_, _) =>
        {
            var editor = Application.OpenForms.OfType<PixelEditorDialog>().FirstOrDefault();
            if (editor == null)
            {
                if (elapsed.Elapsed < TimeSpan.FromSeconds(20)) return;
                timer.Stop();
                callbackError = new TimeoutException("集成入口没有打开像素编辑窗口。");
                foreach (var dialog in Application.OpenForms.Cast<Form>().Where(form => form.Modal).ToArray()) dialog.Close();
                return;
            }
            timer.Stop();
            try
            {
                action(editor);
                Descendants(editor).OfType<Button>().Single(button => button.Text.StartsWith("写回当前", StringComparison.Ordinal)).PerformClick();
            }
            catch (Exception error) { callbackError = error; editor.DialogResult = DialogResult.Cancel; }
        };
        timer.Start();
        Invoke(page, "PixelEdit");
        if (callbackError != null) ExceptionDispatchInfo.Capture(callbackError).Throw();
    }

    private static string Status(ImageGridPage page) => ((Label)page.GetType().GetField("_status", Members)!.GetValue(page)!).Text;
    private static ImageGridPage CurrentPage(IntegratedResourcePanel panel) => Descendants(panel).OfType<ImageGridPage>().Single(page => page.Visible);
    private static void AssertEntry(string path, int id, byte[] expected, string message)
        => TestSupport.Assert(E5Archive.OpenFresh(path).ReadDecoded(id).SequenceEqual(expected), message);
    private static void Wait(IntegratedResourcePanel panel)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(30)) throw new TimeoutException("集成资源加载超时。");
            Application.DoEvents(); Thread.Sleep(5);
        } while (!panel.LoadingTask.IsCompleted);
        panel.LoadingTask.GetAwaiter().GetResult(); Application.DoEvents();
    }
    private static object? Invoke(object target, string method, params object[] args)
    {
        try { return target.GetType().GetMethod(method, Members)!.Invoke(target, args); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
    }
    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        { yield return child; foreach (var descendant in Descendants(child)) yield return descendant; }
    }
    private static byte[] Archive(IReadOnlyList<byte[]> payloads)
    {
        var offset = E5Archive.IndexOffset + payloads.Count * 12;
        var bytes = new byte[offset + payloads.Sum(payload => payload.Length)];
        for (var index = 0; index < payloads.Count; index++)
        {
            var entry = bytes.AsSpan(E5Archive.IndexOffset + index * 12, 12);
            BinaryPrimitives.WriteInt32BigEndian(entry, payloads[index].Length);
            BinaryPrimitives.WriteInt32BigEndian(entry[4..], payloads[index].Length);
            BinaryPrimitives.WriteInt32BigEndian(entry[8..], offset);
            payloads[index].CopyTo(bytes, offset); offset += payloads[index].Length;
        }
        return bytes;
    }
}

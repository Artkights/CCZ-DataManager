namespace UiManager.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) =>
            MessageBox.Show($"未处理异常：{e.Exception.Message}\n\n{e.Exception.StackTrace}", "界面管理器",
                MessageBoxButtons.OK, MessageBoxIcon.Error);

        // 自检模式：加载基底、截取窗口、退出（用于自动化验收）
        int shotIndex = Array.FindIndex(args, a => a.StartsWith("--screenshot", StringComparison.Ordinal));
        if (shotIndex >= 0)
        {
            string? source = args.Length > shotIndex + 1 ? args[shotIndex + 1] : null;
            string output = args.Length > shotIndex + 2
                ? args[shotIndex + 2]
                : Path.Combine(Path.GetTempPath(), "uimanager-shot.png");
            using var form = new MainForm(source);
            MainForm.SuppressDialogs = true;
            Pages.DialogPage.AutoRender = true;
            form.Show();
            for (int i = 0; i < 40; i++) { Application.DoEvents(); Thread.Sleep(50); }

            int tab = ReadOption(args, "--tab") is string tabText && int.TryParse(tabText, out int t) ? t : -1;
            if (tab >= 0) form.SelectTab(tab);
            if (ReadOption(args, "--scene") is string sceneId && form.FindPage("场景") is Pages.ScenePage scenePage)
            {
                int sceneIndex = form.FindPageIndex("场景");
                if (sceneIndex >= 0) form.SelectTab(sceneIndex);
                scenePage.SelectScene(sceneId);
                if (ReadOption(args, "--zoom") is string zoomText && double.TryParse(zoomText, out double zoom))
                {
                    scenePage.Canvas.ZoomTo(zoom);
                    scenePage.Canvas.Focus();
                }
                for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(50); }
            }

            form.CaptureTo(output);
            if (form.LastError != null)
                File.WriteAllText(output + ".log", form.LastError);
            form.Close();
            return;
        }

        // 文字渲染自检：--text-test <输出png>
        if (args.Contains("--text-test"))
        {
            using var bmp = new System.Drawing.Bitmap(240, 90);
            using var g = System.Drawing.Graphics.FromImage(bmp);
            g.Clear(System.Drawing.Color.FromArgb(212, 208, 200));
            var unit = new UiManager.Core.Dialogs.DialogBaseUnit(1, 1);
            var item = new UiManager.Core.Dialogs.DialogItem
            {
                Id = 1, X = 8, Y = 8, Cx = 36, Cy = 13,
                ClassName = new UiManager.Core.Dialogs.DialogString(new byte[] { 0xFF, 0xFF, 0x82, 0x00 }),
                Title = UiManager.Core.Dialogs.DialogString.FromText("攻击")
            };
            Canvas.ControlStubPainter.Paint(g, new System.Drawing.Rectangle(8, 8, 36, 13), item, unit);
            item.Title = UiManager.Core.Dialogs.DialogString.FromText("武力 0");
            Canvas.ControlStubPainter.Paint(g, new System.Drawing.Rectangle(8, 30, 60, 13), item, unit);
            item.Title = UiManager.Core.Dialogs.DialogString.FromText("商品列表");
            Canvas.ControlStubPainter.Paint(g, new System.Drawing.Rectangle(8, 52, 90, 16), item, unit);
            bmp.Save(args[Array.FindIndex(args, a => a == "--text-test") + 1], System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine("text-test ok");
            return;
        }

        // 实机截图：--scene-capture <输出png> [--close]
        int captureIndex = Array.FindIndex(args, a => a == "--scene-capture");
        if (captureIndex >= 0 && args.Length >= captureIndex + 2)
        {
            var result = Controls.GameCapture.Capture(args[captureIndex + 1], args.Contains("--close"));
            if (result == null) return;
            Console.WriteLine($"capture OK {result.ClassName} client={result.ClientWidth}x{result.ClientHeight} dpi={result.Dpi}");
            Console.WriteLine($"  png={result.PngPath}");
            Console.WriteLine($"  meta={result.MetaPath}");
            return;
        }

        // 像素审计：--pixel-audit <png>
        int pixelIndex = Array.FindIndex(args, a => a == "--pixel-audit");
        if (pixelIndex >= 0)
        {
            try
            {
                using var bitmap = new System.Drawing.Bitmap(args[pixelIndex + 1]);
                long key = 0, magenta = 0, alpha0 = 0;
                var data = bitmap.LockBits(new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly, bitmap.PixelFormat);
                int bytes = Math.Abs(data.Stride) * bitmap.Height;
                var buffer = new byte[bytes];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, buffer, 0, bytes);
                bitmap.UnlockBits(data);
                for (int i = 0; i + 3 < buffer.Length; i += 4)
                {
                    int b = buffer[i], g = buffer[i + 1], r = buffer[i + 2], a = buffer[i + 3];
                    if (r == 247 && g == 0 && b == 255 && a > 0) key++;
                    if (r == 255 && g == 0 && b == 255 && a > 0) magenta++;
                    if (a == 0) alpha0++;
                }
                Console.WriteLine($"pixel-audit {bitmap.Width}×{bitmap.Height}: key(247,0,255)={key}, magenta(255,0,255)={magenta}, alpha0={alpha0}");
                Environment.ExitCode = key == 0 ? 0 : 3;
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("pixel-audit failed: " + ex.Message);
                Environment.ExitCode = 2;
                return;
            }
        }

        // 场景合成：--scene-shot <基底> <场景ID> <输出png>
        int sceneShot = Array.FindIndex(args, a => a == "--scene-shot");
        if (sceneShot >= 0 && args.Length >= sceneShot + 4)
        {
            var workspace = UiManager.Core.UiWorkspace.Open(args[sceneShot + 1]);
            var scene = workspace.Scenes.Find(args[sceneShot + 2]);
            if (scene == null) { Console.Error.WriteLine($"未找到场景 {args[sceneShot + 2]}"); return; }

            var metrics = UiManager.Core.Scenes.CanvasMetrics.ForScene(workspace.Scenes, scene, workspace.Dialogs);
            UiManager.Core.Scenes.SceneBuilder.Build(scene, workspace.Dialogs);
            using var cache = new Canvas.SceneImageCache(workspace.Project, workspace.EmbeddedAssets);
            var state = UiManager.Core.Scenes.SceneNodeState.Default;
            string? stateArg = args.Skip(sceneShot + 4).FirstOrDefault(a => a.StartsWith("--state=", StringComparison.OrdinalIgnoreCase));
            if (stateArg != null && Enum.TryParse<UiManager.Core.Scenes.SceneNodeState>(stateArg[8..], true, out var parsedState))
                state = parsedState;

            using var dialogCache = new Canvas.DialogBitmapCache(workspace.EmbeddedAssets);
            var result = Canvas.SceneComposer.Render(scene, workspace.Dialogs, metrics, cache, dialogCache,
                new Canvas.SceneRenderOptions { State = state });
            result.Bitmap.Save(args[sceneShot + 3], System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine($"OK {scene.Id} {scene.Name} → {args[sceneShot + 3]} ({result.Bitmap.Width}×{result.Bitmap.Height})");
            result.Bitmap.Dispose();
            return;
        }

        // 实机对齐对比：--scene-parity <基底> <场景ID> <截图png> <输出png>
        int parityIndex = Array.FindIndex(args, a => a == "--scene-parity");
        if (parityIndex >= 0 && args.Length >= parityIndex + 5)
        {
            var workspace = UiManager.Core.UiWorkspace.Open(args[parityIndex + 1]);
            var scene = workspace.Scenes.Find(args[parityIndex + 2]);
            if (scene == null)
            {
                Console.Error.WriteLine($"未找到场景 {args[parityIndex + 2]}");
                Environment.ExitCode = 3;
                return;
            }

            var metrics = UiManager.Core.Scenes.CanvasMetrics.ForScene(workspace.Scenes, scene, workspace.Dialogs);
            UiManager.Core.Scenes.SceneBuilder.Build(scene, workspace.Dialogs);
            using var cache = new Canvas.SceneImageCache(workspace.Project, workspace.EmbeddedAssets);
            using var dialogCache = new Canvas.DialogBitmapCache(workspace.EmbeddedAssets);
            var render = Canvas.SceneComposer.Render(scene, workspace.Dialogs, metrics, cache, dialogCache,
                new Canvas.SceneRenderOptions { ShowHints = false, ShowScreenFrame = false });

            using var stream = new MemoryStream(File.ReadAllBytes(args[parityIndex + 3]));
            using var source = new System.Drawing.Bitmap(stream);
            using var reference = new System.Drawing.Bitmap(source);
            var calibration = UiManager.Core.Editing.SceneReferenceStore.Get(scene.Id)
                              ?? new UiManager.Core.Editing.SceneReference();
            var background = string.IsNullOrEmpty(metrics.FrameNodeKey)
                ? System.Drawing.Color.FromArgb(28, 28, 30)
                : System.Drawing.Color.FromArgb(212, 208, 200);
            var (report, diff) = Canvas.SceneParity.BuildReport(render.Bitmap, reference, calibration,
                render.Bitmap.Size, background);
            try
            {
                report.Save(args[parityIndex + 4], System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine($"parity {scene.Id}：画布 {metrics.Width}×{metrics.Height}，差异像素 {diff:0.00}% → {args[parityIndex + 4]}");
                if (render.Bitmap.Width != metrics.Width || render.Bitmap.Height != metrics.Height)
                    Environment.ExitCode = 3;
            }
            finally
            {
                report.Dispose();
                render.Bitmap.Dispose();
            }
            return;
        }

        // 渲染自检：--render <基底> <对话框Key> <输出png>
        int renderIndex = Array.FindIndex(args, a => a == "--render");
        if (renderIndex >= 0 && args.Length >= renderIndex + 4)
        {
            var workspace = UiManager.Core.UiWorkspace.Open(args[renderIndex + 1]);
            var dialog = workspace.Dialogs.Find(args[renderIndex + 2]);
            if (dialog?.Template == null || dialog.Variant == null)
            {
                Console.Error.WriteLine($"未找到或未校准：{args[renderIndex + 2]}");
                return;
            }

            var bytes = UiManager.Core.Dialogs.DialogTemplateWriter.Write(dialog.Template, dialog.Variant);
            var image = Controls.DialogRenderer.Render(bytes);
            if (image == null)
            {
                Console.Error.WriteLine("渲染返回空");
                return;
            }
            image.Save(args[renderIndex + 3], System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine($"OK {bytes.Length} B → {args[renderIndex + 3]} ({image.Width}×{image.Height})");
            return;
        }

        // 单对话框模板预览：--dialog-shot <基底> <Key> <输出png>
        int dialogShot = Array.FindIndex(args, a => a == "--dialog-shot");
        if (dialogShot >= 0 && args.Length >= dialogShot + 4)
        {
            try
            {
                var workspace = UiManager.Core.UiWorkspace.Open(args[dialogShot + 1]);
                var dialog = workspace.Dialogs.Find(args[dialogShot + 2]);
                if (dialog?.Template == null)
                {
                    Console.Error.WriteLine($"未找到或未校准：{args[dialogShot + 2]}");
                    Environment.ExitCode = 3;
                    return;
                }
                using var assets = new Canvas.DialogPaintAssets
                {
                    Unit = UiManager.Core.Dialogs.DialogBaseUnit.System96,
                    Catalog = workspace.EmbeddedAssets
                };
                using var image = Canvas.DialogTemplateRenderer.Render(dialog.Template, assets);
                image.Save(args[dialogShot + 3], System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine($"dialog-shot OK {dialog.Key} {image.Width}×{image.Height} " +
                                  $"{dialog.Template.Items.Count} 控件 → {args[dialogShot + 3]}");
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("dialog-shot failed: " + ex.Message);
                Environment.ExitCode = 2;
                return;
            }
        }

        // 全量对话框模板预览：--dialog-shots <基底> <输出目录>
        int dialogShots = Array.FindIndex(args, a => a == "--dialog-shots");
        if (dialogShots >= 0 && args.Length >= dialogShots + 3)
        {
            try
            {
                var workspace = UiManager.Core.UiWorkspace.Open(args[dialogShots + 1]);
                string directory = args[dialogShots + 2];
                Directory.CreateDirectory(directory);
                int ok = 0, failed = 0;
                foreach (var dialog in workspace.Dialogs.Dialogs.OrderBy(d => d.Id ?? int.MaxValue))
                {
                    if (dialog.Template == null) { failed++; continue; }
                    using var assets = new Canvas.DialogPaintAssets
                    {
                        Unit = UiManager.Core.Dialogs.DialogBaseUnit.System96,
                        Catalog = workspace.EmbeddedAssets
                    };
                    using var image = Canvas.DialogTemplateRenderer.Render(dialog.Template, assets);
                    image.Save(Path.Combine(directory, $"{dialog.Key}.png"),
                        System.Drawing.Imaging.ImageFormat.Png);
                    ok++;
                }
                Console.WriteLine($"dialog-shots OK {ok}/{ok + failed} → {directory}");
                Environment.ExitCode = failed == 0 ? 0 : 3;
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("dialog-shots failed: " + ex.Message);
                Environment.ExitCode = 2;
                return;
            }
        }

        // E5 图片导出：--e5-decode <基底> <文件> <索引> <输出png>
        int e5Index = Array.FindIndex(args, a => a == "--e5-decode");
        if (e5Index >= 0 && args.Length >= e5Index + 5)
        {
            try
            {
                var workspace = UiManager.Core.UiWorkspace.Open(args[e5Index + 1]);
                int index = int.Parse(args[e5Index + 3]);
                using var cache = new Canvas.SceneImageCache(workspace.Project, workspace.EmbeddedAssets);
                using var image = cache.Get(args[e5Index + 2], index);
                if (image == null)
                {
                    Console.Error.WriteLine("E5 图片解码失败");
                    Environment.ExitCode = 3;
                    return;
                }
                image.Save(args[e5Index + 4], System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine($"e5-decode OK {args[e5Index + 2]}#{index} → {image.Width}×{image.Height}");
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("e5-decode failed: " + ex.Message);
                Environment.ExitCode = 2;
                return;
            }
        }

        // 内嵌资源解码：--asset-decode <基底> <文件> <类型> <ID> <输出png>
        int decodeIndex = Array.FindIndex(args, a => a == "--asset-decode");
        if (decodeIndex >= 0 && args.Length >= decodeIndex + 6)
        {
            try
            {
                var workspace = UiManager.Core.UiWorkspace.Open(args[decodeIndex + 1]);
                int typeId = int.Parse(args[decodeIndex + 3]);
                int nameId = int.Parse(args[decodeIndex + 4]);
                var slot = workspace.EmbeddedAssets.Find(args[decodeIndex + 2], typeId, nameId);
                if (slot == null)
                {
                    Console.Error.WriteLine($"未找到资源 {args[decodeIndex + 2]} {typeId}/{nameId}");
                    Environment.ExitCode = 3;
                    return;
                }
                var raw = workspace.EmbeddedAssets.ReadRaw(slot);
                using var bitmap = Canvas.PeBitmapDecoder.Decode(raw, slot.TypeId);
                if (bitmap == null)
                {
                    Console.Error.WriteLine("解码失败");
                    Environment.ExitCode = 3;
                    return;
                }
                bitmap.Save(args[decodeIndex + 5], System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine($"asset-decode OK {slot.TypeName} {slot.NameId} → " +
                                  $"{bitmap.Width}×{bitmap.Height}（{raw.Length:N0} B）");
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("asset-decode failed: " + ex.Message);
                Environment.ExitCode = 2;
                return;
            }
        }

        // 光标编码自检：--cursor-encode <源png> <输出bin> <w> <h> <hotX> <hotY>
        int cursorIndex = Array.FindIndex(args, a => a == "--cursor-encode");
        if (cursorIndex >= 0 && args.Length >= cursorIndex + 7)
        {
            try
            {
                int width = int.Parse(args[cursorIndex + 3]);
                int height = int.Parse(args[cursorIndex + 4]);
                int hotX = int.Parse(args[cursorIndex + 5]);
                int hotY = int.Parse(args[cursorIndex + 6]);
                using var source = LoadBitmap(args[cursorIndex + 1]);
                var dib = Canvas.PeBitmapDecoder.EncodeCursor(source, width, height, hotX, hotY);
                File.WriteAllBytes(args[cursorIndex + 2], dib);
                using var decoded = Canvas.PeBitmapDecoder.Decode(dib, 1);
                bool hotOk = BitConverter.ToUInt16(dib, 0) == hotX && BitConverter.ToUInt16(dib, 2) == hotY;
                bool ok = decoded != null && decoded.Width == width && decoded.Height == height && hotOk;
                Console.WriteLine($"cursor-encode {(ok ? "OK" : "FAIL")}：{dib.Length:N0} B，" +
                                  $"热点 ({BitConverter.ToUInt16(dib, 0)},{BitConverter.ToUInt16(dib, 2)})，" +
                                  $"解码 {decoded?.Width}×{decoded?.Height}");
                Environment.ExitCode = ok ? 0 : 3;
                return;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("cursor-encode failed: " + ex.Message);
                Environment.ExitCode = 2;
                return;
            }
        }

        Application.Run(new MainForm(args.FirstOrDefault()));
    }

    private static System.Drawing.Bitmap LoadBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        using var image = System.Drawing.Image.FromStream(stream, useEmbeddedColorManagement: false,
            validateImageData: false);
        return new System.Drawing.Bitmap(image);
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith(name + "=", StringComparison.Ordinal))
                return args[i][(name.Length + 1)..];
            if (args[i] == name && i + 1 < args.Length)
                return args[i + 1];
        }
        return null;
    }
}
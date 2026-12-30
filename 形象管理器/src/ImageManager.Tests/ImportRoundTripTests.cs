using System.Drawing;
using System.Drawing.Imaging;
using ImageManager.Core;

namespace ImageManager.Tests;

internal static class ImportRoundTripTests
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    public static void Run(string source, string output)
    {
        var original = new ProjectProfileService().Detect(source);
        var catalog = new ImageCatalogService();
        var root = Directory.CreateDirectory(Path.Combine(output, Guid.NewGuid().ToString("N"))).FullName;
        var resources = catalog.BuildCatalog(original).Where(r => r.Category is ImageCategory.CharacterR or
            ImageCategory.CharacterS or ImageCategory.ItemIcon or ImageCategory.StrategyIcon).ToArray();
        Check(resources.Length == 4, "缺少资源分类 " + string.Join(",", resources.Select(r => r.Key)));
        var paths = resources.SelectMany(r => r.Paths).Distinct().ToDictionary(p => p, p => Path.Combine(root, Path.GetFileName(p)), StringComparer.OrdinalIgnoreCase);
        foreach (var pair in paths)
        {
            File.Copy(pair.Key, pair.Value);
            File.SetAttributes(pair.Value, FileAttributes.Normal);
        }
        var files = original.ResourcePaths.ToDictionary(p => p.Key, p => paths.GetValueOrDefault(p.Value, p.Value), StringComparer.OrdinalIgnoreCase);
        var project = original with { RootPath = root, ResourcePaths = files };
        foreach (var item in resources)
        {
            var resource = item with { Paths = item.Paths.Select(p => paths[p]).ToArray() };
            IEnumerable<LogicalImageAsset> ReadAll() => resource.Kind == ResourceKind.SComposite
                ? catalog.ReadAssets(project, resource).Concat(new SResourceCodec().ReadJobAssets(project, resource))
                : catalog.ReadAssets(project, resource);
            var assets = ReadAll().ToArray();
            var r = resource.Kind == ResourceKind.RComposite;
            var s = resource.Kind == ResourceKind.SComposite;
            var dll = resource.Kind == ResourceKind.DllBitmap;
            var ids = r ? new[] { 1, 201 } : s ? new[] { 1, 241, 242 } : new[] { 1, resource.Category == ImageCategory.ItemIcon ? 127 : 25 };
            var assignments = new List<ImageImportAssignment>();
            var changed = new HashSet<(string, int)>();
            var top = new Dictionary<(int, string), bool>();
            foreach (var id in ids)
            {
                var target = assets.Single(a => a.LogicalId == id);
                foreach (var group in target.Frames.GroupBy(f => r ? f.Direction : f.Action))
                {
                    var frame = group.First();
                    if (frame.Width == 0)
                    {
                        var size = group.Key == "small" ? 16 : 32;
                        frame = frame with { Width = size, Height = size };
                    }
                    var number = s ? id : 2 * id + (dll ? 100 : 1) + (group.Key is "back" or "large" ? 1 : 0);
                    Check(frame.ImageNumber == number, $"编号错误 {id} {group.Key} #{frame.ImageNumber}");
                    changed.Add((frame.SourcePath, number));
                    var path = Path.Combine(root, $"{id}_{group.Key}.png");
                    using var image = new Bitmap(frame.Width, frame.Height * group.Count());
                    using (var g = Graphics.FromImage(image))
                    {
                        var red = assignments.Count % 2 == 0;
                        top[(id, group.Key)] = red;
                        for (var y = 0; y < image.Height; y += frame.Height)
                        {
                            g.FillRectangle(red ? Brushes.Red : Brushes.Lime, 0, y, frame.Width, frame.Height / 2);
                            g.FillRectangle(red ? Brushes.Lime : Brushes.Red, 0, y + frame.Height / 2, frame.Width, frame.Height / 2);
                        }
                    }
                    image.Save(path, ImageFormat.Png);
                    assignments.Add(new(target, group.Key, path, id));
                }
            }
            var service = new ImageImportPreparationService();
            var req = new ImageImportRequest(project, resource, ImageImportOperation.Replace, assignments, ImageImportOutputFormat.Preserve);
            var first = r || s ? assignments[0] : assignments.First(a => a.Role == "large");
            var bad = first.Target! with { Frames = first.Target.Frames.Select(f => f with { ImageNumber = f.ImageNumber + 1 }).ToArray() };
            using (var rejected = service.PrepareAsync(req with { Assignments = [first with { Target = bad }] }).Result)
                Check(!rejected.CanCommit, "错号未拒绝");
            using var prepared = service.PrepareAsync(req).Result;
            Check(prepared.CanCommit, resource.Key + string.Join(" / ", prepared.Rows.Select(row => row.Error)));
            Check(prepared.Plan!.Files.All(f => paths.Values.Contains(f.TargetPath, StringComparer.OrdinalIgnoreCase)), "越界");
            var result = new ImageMutationService(new HistoryService(Path.Combine(root, "history"))).Commit(project, prepared.Plan);
            Check(result.Success, string.Join(" / ", result.Diagnostics));
            E5Archive.ClearCache();
            var untouched = 0;
            foreach (var oldPath in item.Paths)
            {
                var path = paths[oldPath];
                if (dll)
                {
                    var after = DllBitmapArchive.Read(path, true).ToDictionary(b => (b.Id, b.Language));
                    var before = DllBitmapArchive.Read(oldPath, true);
                    Check(before.Count == after.Count, "DLL数量改变");
                    foreach (var b in before.Where(b => !changed.Contains((path, b.Id))))
                    {
                        Check(after[(b.Id,b.Language)].Dib.AsSpan().SequenceEqual(b.Dib), "DLL误写 " + b.Id);
                        untouched++;
                    }
                }
                else
                {
                    var after = E5Archive.OpenFresh(path);
                    var before = E5Archive.OpenFresh(oldPath);
                    Check(before.Entries.Count == after.Entries.Count, "E5数量改变");
                    foreach (var e in before.Entries.Where(e => !changed.Contains((path, e.ImageNumber))))
                    {
                        Check(before.ReadStored(e.ImageNumber).AsSpan().SequenceEqual(after.ReadStored(e.ImageNumber)), "E5误写 " + e.ImageNumber);
                        untouched++;
                    }
                }
            }
            var reopened = ReadAll().Where(a => ids.Contains(a.LogicalId)).ToArray();
            Check(reopened.Length == ids.Length, "重开后丢失编号");
            foreach (var target in reopened)
            {
                var frames = catalog.DecodeFrames(project, target);
                try
                {
                    Check(frames.Count == target.Frames.Count, "帧数变化");
                    foreach (var decoded in frames)
                    {
                        var f = decoded.Descriptor;
                        var red = top[(target.LogicalId, r ? f.Direction : f.Action)];
                        var a = decoded.Bitmap.GetPixel(decoded.Bitmap.Width / 2, decoded.Bitmap.Height / 4);
                        var b = decoded.Bitmap.GetPixel(decoded.Bitmap.Width / 2, decoded.Bitmap.Height * 3 / 4);
                        Check((red ? 1 : -1) * (a.R - a.G - b.R + b.G) > 80, $"{resource.Key} #{f.ImageNumber} {f.FrameIndex} 方向或颜色不符 {a} {b}");
                    }
                }
                finally { foreach (var f in frames) f.Bitmap.Dispose(); }
            }
            Console.WriteLine($"{project.Version} {item.Key} {string.Join(",", ids)} {string.Join(",", prepared.Rows.Select(row => row.OutputFormat))} unchanged={untouched}");
        }
    }
}

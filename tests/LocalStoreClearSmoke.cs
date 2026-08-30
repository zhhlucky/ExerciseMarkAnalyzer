using ExerciseMarkAnalyzer.Core;
using System;
using System.IO;
using System.Linq;

internal static class LocalStoreClearSmoke
{
    private static int Main()
    {
        var testRoot = Path.Combine(
            Path.GetTempPath(),
            "ExerciseMarkAnalyzer-ClearSmoke-" +
            Guid.NewGuid().ToString("N"));
        var storeRoot = Path.Combine(testRoot, "LocalData");
        var originalPath = Path.Combine(testRoot, "teacher-original.jpg");

        try
        {
            Directory.CreateDirectory(testRoot);
            File.WriteAllBytes(originalPath, new byte[] { 1, 2, 3, 4, 5 });

            var store = new LocalStore(storeRoot);
            var template = new TemplateDefinition
            {
                Name = "一次性练习",
                ReferenceImagePath = originalPath
            };
            var batch = new BatchProject
            {
                Name = "一次性批次",
                TemplateId = template.Id,
                Template = template
            };
            batch.StudentPages.Add(new StudentPage
            {
                StudentName = "测试学生",
                SourcePath = originalPath,
                ImagePath = originalPath
            });

            store.SaveTemplate(template);
            store.SaveBatch(batch);
            var cacheDirectory = store.GetBatchImportCacheDirectory(batch.Id);
            var nestedCache = Path.Combine(cacheDirectory, "Aligned");
            Directory.CreateDirectory(nestedCache);
            File.WriteAllBytes(
                Path.Combine(nestedCache, "page.jpg"),
                new byte[4096]);
            File.WriteAllText(
                Path.Combine(storeRoot, "runtime.tmp"),
                "owned by the application");

            var before = store.GetDataUsageAsync().GetAwaiter().GetResult();
            Require(before.Bytes >= 4096, "清理前容量统计不正确。");
            Require(before.FileCount >= 4, "清理前文件计数不正确。");

            var cleared = store.ClearAllDataAsync().GetAwaiter().GetResult();
            Require(cleared.Bytes == before.Bytes, "返回的释放容量不一致。");
            Require(cleared.FileCount == before.FileCount, "返回的文件数不一致。");
            Require(File.Exists(originalPath), "错误删除了老师的原始文件。");
            Require(
                File.ReadAllBytes(originalPath).SequenceEqual(
                    new byte[] { 1, 2, 3, 4, 5 }),
                "老师的原始文件被修改。");
            Require(
                Directory.GetFiles(
                    storeRoot,
                    "*",
                    SearchOption.AllDirectories).Length == 0,
                "软件数据目录仍有残留文件。");
            Require(
                store.GetTemplatesAsync().GetAwaiter().GetResult().Count == 0,
                "模板记录没有清空。");
            Require(
                store.GetBatchesAsync().GetAwaiter().GetResult().Count == 0,
                "批次成绩没有清空。");
            Require(
                Directory.Exists(store.TemplatesDirectory) &&
                Directory.Exists(store.BatchesDirectory) &&
                Directory.Exists(store.AlignmentCacheDirectory) &&
                Directory.Exists(store.ImportCacheDirectory),
                "清空后没有恢复空的数据目录结构。");

            Console.WriteLine(
                "local-clear=PASS; files={0}; bytes={1}; original-preserved=yes",
                cleared.FileCount,
                cleared.Bytes);
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
        finally
        {
            if (Directory.Exists(testRoot))
            {
                Directory.Delete(testRoot, true);
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Streams;

namespace ExerciseMarkAnalyzer.Core
{
    [DataContract]
    public enum ImportStage
    {
        [EnumMember]
        Enumerating,
        [EnumMember]
        Inspecting,
        [EnumMember]
        Importing,
        [EnumMember]
        Completed
    }

    [DataContract]
    public sealed class ImportProgress
    {
        [DataMember(Order = 1)]
        public ImportStage Stage { get; set; }

        [DataMember(Order = 2)]
        public int Current { get; set; }

        [DataMember(Order = 3)]
        public int Total { get; set; }

        [IgnoreDataMember]
        public int Percent
        {
            get
            {
                if (Total <= 0)
                {
                    return Stage == ImportStage.Completed ? 100 : 0;
                }
                return Math.Max(0, Math.Min(100, (int)Math.Round(Current * 100.0 / Total)));
            }
        }

        [DataMember(Order = 4)]
        public string CurrentFile { get; set; }

        [DataMember(Order = 5)]
        public string Message { get; set; }
    }

    public sealed class ImportLimitExceededException : InvalidOperationException
    {
        public ImportLimitExceededException(int maximumPages, int discoveredPages)
            : base(string.Format(
                "一次最多导入 {0} 页，当前选择包含 {1} 页。",
                maximumPages,
                discoveredPages))
        {
            MaximumPages = maximumPages;
            DiscoveredPages = discoveredPages;
        }

        public int MaximumPages { get; private set; }

        public int DiscoveredPages { get; private set; }
    }

    public sealed class DocumentImportException : IOException
    {
        public DocumentImportException(string sourcePath, string message)
            : base(message)
        {
            SourcePath = sourcePath;
        }

        public DocumentImportException(string sourcePath, string message, Exception innerException)
            : base(message, innerException)
        {
            SourcePath = sourcePath;
        }

        public string SourcePath { get; private set; }
    }

    public static class DocumentImporter
    {
        public const int MaximumPages = 150;

        public const string FileDialogFilter =
            "支持的练习文件|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.pdf|" +
            "JPEG/JPG 图片|*.jpg;*.jpeg|" +
            "PNG 图片|*.png|" +
            "其他图片|*.bmp;*.tif;*.tiff|" +
            "PDF 文件|*.pdf|所有文件|*.*";

        private static readonly HashSet<string> ImageExtensions =
            new HashSet<string>(
                new[] { ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff" },
                StringComparer.OrdinalIgnoreCase);

        public static async Task<List<ImportedPage>> ImportAsync(
            IEnumerable<string> paths,
            string cacheDir,
            IProgress<ImportProgress> progress,
            CancellationToken cancellationToken)
        {
            if (paths == null)
            {
                throw new ArgumentNullException("paths");
            }
            if (string.IsNullOrWhiteSpace(cacheDir))
            {
                throw new ArgumentException("导入缓存目录不能为空。", "cacheDir");
            }

            var cacheDirectory = Path.GetFullPath(cacheDir);
            Directory.CreateDirectory(cacheDirectory);
            Report(
                progress,
                ImportStage.Enumerating,
                0,
                0,
                null,
                "正在整理待导入文件……");

            var sourceFiles = ResolveSourceFiles(paths, cancellationToken);
            if (sourceFiles.Count == 0)
            {
                Report(progress, ImportStage.Completed, 0, 0, null, "没有找到支持的文件。");
                return new List<ImportedPage>();
            }

            var sources = new List<ImportSource>();
            var totalPages = 0;
            for (var index = 0; index < sourceFiles.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = sourceFiles[index];
                Report(
                    progress,
                    ImportStage.Inspecting,
                    index,
                    sourceFiles.Count,
                    path,
                    "正在检查文件……");

                var isPdf = IsPdf(path);
                var pageCount = isPdf
                    ? await GetPdfPageCountAsync(path, cancellationToken).ConfigureAwait(false)
                    : 1;
                if (pageCount <= 0)
                {
                    throw new DocumentImportException(path, "PDF 不包含可导入页面。");
                }

                checked
                {
                    totalPages += pageCount;
                }
                if (totalPages > MaximumPages)
                {
                    throw new ImportLimitExceededException(MaximumPages, totalPages);
                }
                sources.Add(new ImportSource(path, isPdf, pageCount));
            }

            var imported = new List<ImportedPage>(totalPages);
            foreach (var source in sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (source.IsPdf)
                    {
                        var pdfPages = await ImportPdfAsync(
                                source.Path,
                                source.PageCount,
                                cacheDirectory,
                                imported.Count,
                                totalPages,
                                progress,
                                cancellationToken)
                            .ConfigureAwait(false);
                        imported.AddRange(pdfPages);
                    }
                    else
                    {
                        Report(
                            progress,
                            ImportStage.Importing,
                            imported.Count,
                            totalPages,
                            source.Path,
                            "正在导入图片……");
                        var page = await ImportImageAsync(
                                source.Path,
                                cacheDirectory,
                                cancellationToken)
                            .ConfigureAwait(false);
                        imported.Add(page);
                        Report(
                            progress,
                            ImportStage.Importing,
                            imported.Count,
                            totalPages,
                            source.Path,
                            "图片导入完成。");
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (DocumentImportException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    throw new DocumentImportException(
                        source.Path,
                        "无法导入文件“" + Path.GetFileName(source.Path) + "”。",
                        exception);
                }
            }

            Report(
                progress,
                ImportStage.Completed,
                imported.Count,
                totalPages,
                null,
                "导入完成。");
            return imported;
        }

        private static List<string> ResolveSourceFiles(
            IEnumerable<string> paths,
            CancellationToken cancellationToken)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawPath in paths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                var fullPath = Path.GetFullPath(rawPath.Trim().Trim('"'));
                if (Directory.Exists(fullPath))
                {
                    foreach (var file in Directory.GetFiles(
                        fullPath,
                        "*",
                        SearchOption.TopDirectoryOnly))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (IsSupported(file))
                        {
                            result.Add(Path.GetFullPath(file));
                        }
                    }
                    continue;
                }

                if (!File.Exists(fullPath))
                {
                    throw new FileNotFoundException("未找到待导入文件。", fullPath);
                }
                if (!IsSupported(fullPath))
                {
                    throw new DocumentImportException(
                        fullPath,
                        "不支持该文件格式：" + Path.GetExtension(fullPath));
                }
                result.Add(fullPath);
            }

            return result
                .OrderBy(path => Path.GetFileName(path), NaturalStringComparer.Instance)
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool IsSupported(string path)
        {
            var extension = Path.GetExtension(path);
            return ImageExtensions.Contains(extension) ||
                   string.Equals(extension, ".pdf", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsPdf(string path)
        {
            return string.Equals(
                Path.GetExtension(path),
                ".pdf",
                StringComparison.OrdinalIgnoreCase);
        }

        private static async Task<int> GetPdfPageCountAsync(
            string sourcePath,
            CancellationToken cancellationToken)
        {
            try
            {
                var file = await AwaitOperationAsync(
                        StorageFile.GetFileFromPathAsync(sourcePath),
                        cancellationToken)
                    .ConfigureAwait(false);
                var document = await AwaitOperationAsync(
                        PdfDocument.LoadFromFileAsync(file),
                        cancellationToken)
                    .ConfigureAwait(false);
                return checked((int)document.PageCount);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new DocumentImportException(
                    sourcePath,
                    "PDF 无法打开，文件可能已损坏或受到密码保护。",
                    exception);
            }
        }

        private static async Task<List<ImportedPage>> ImportPdfAsync(
            string sourcePath,
            int pageCount,
            string cacheDirectory,
            int completedBefore,
            int totalPages,
            IProgress<ImportProgress> progress,
            CancellationToken cancellationToken)
        {
            var file = await AwaitOperationAsync(
                    StorageFile.GetFileFromPathAsync(sourcePath),
                    cancellationToken)
                .ConfigureAwait(false);
            var document = await AwaitOperationAsync(
                    PdfDocument.LoadFromFileAsync(file),
                    cancellationToken)
                .ConfigureAwait(false);
            if (document.PageCount != (uint)pageCount)
            {
                throw new DocumentImportException(
                    sourcePath,
                    "PDF 在导入过程中发生变化，请重新导入。");
            }

            var result = new List<ImportedPage>(pageCount);
            var fingerprint = GetSourceFingerprint(sourcePath);
            var baseName = Path.GetFileNameWithoutExtension(sourcePath);
            for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var pageNumber = pageIndex + 1;
                Report(
                    progress,
                    ImportStage.Importing,
                    completedBefore + pageIndex,
                    totalPages,
                    sourcePath,
                    string.Format("正在拆分 PDF 第 {0}/{1} 页……", pageNumber, pageCount));

                var outputName = string.Format(
                    "{0}-{1}-p{2:D4}.png",
                    MakeSafeName(baseName),
                    fingerprint,
                    pageNumber);
                var outputPath = SafeCachePath(cacheDirectory, outputName);
                int pixelWidth;
                int pixelHeight;

                using (var page = document.GetPage((uint)pageIndex))
                {
                    pixelWidth = Math.Max(
                        1,
                        (int)Math.Round(page.Dimensions.MediaBox.Width));
                    pixelHeight = Math.Max(
                        1,
                        (int)Math.Round(page.Dimensions.MediaBox.Height));
                    if (!IsUsableCacheFile(outputPath))
                    {
                        await RenderPdfPageAsync(page, outputPath, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                result.Add(new ImportedPage
                {
                    SourcePath = sourcePath,
                    ImagePath = outputPath,
                    StudentName = baseName + "-第" + pageNumber + "页",
                    SourcePageNumber = pageNumber,
                    IsPdfPage = true,
                    WasOrientationCorrected = false,
                    PixelWidth = pixelWidth,
                    PixelHeight = pixelHeight
                });
                Report(
                    progress,
                    ImportStage.Importing,
                    completedBefore + pageNumber,
                    totalPages,
                    sourcePath,
                    string.Format("PDF 第 {0}/{1} 页导入完成。", pageNumber, pageCount));
            }
            return result;
        }

        private static async Task RenderPdfPageAsync(
            PdfPage page,
            string outputPath,
            CancellationToken cancellationToken)
        {
            var temporaryPath = GetTemporarySiblingPath(outputPath);
            try
            {
                using (var placeholder = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read))
                {
                    placeholder.Flush(true);
                }
                var temporaryFile = await AwaitOperationAsync(
                        StorageFile.GetFileFromPathAsync(temporaryPath),
                        cancellationToken)
                    .ConfigureAwait(false);
                using (var randomAccessStream = await AwaitOperationAsync(
                        temporaryFile.OpenAsync(FileAccessMode.ReadWrite),
                        cancellationToken)
                    .ConfigureAwait(false))
                {
                    await AwaitActionAsync(
                            page.RenderToStreamAsync(randomAccessStream),
                            cancellationToken)
                        .ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    await AwaitOperationAsync(
                            randomAccessStream.FlushAsync(),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                CommitCacheFile(temporaryPath, outputPath);
            }
            finally
            {
                TryDelete(temporaryPath);
            }
        }

        private static async Task<ImportedPage> ImportImageAsync(
            string sourcePath,
            string cacheDirectory,
            CancellationToken cancellationToken)
        {
            return await Task.Run(
                    delegate
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            return NormalizeImageOrientation(
                                sourcePath,
                                cacheDirectory,
                                cancellationToken);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (DocumentImportException)
                        {
                            throw;
                        }
                        catch (Exception exception)
                        {
                            throw new DocumentImportException(
                                sourcePath,
                                "图片无法解码，文件可能已损坏。",
                                exception);
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }

        private static ImportedPage NormalizeImageOrientation(
            string sourcePath,
            string cacheDirectory,
            CancellationToken cancellationToken)
        {
            var outputPath = sourcePath;
            var corrected = false;
            int width;
            int height;

            using (var image = Image.FromFile(sourcePath, false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var orientation = ReadExifOrientation(image);
                var rotateFlip = GetRotateFlipType(orientation);
                if (rotateFlip.HasValue)
                {
                    image.RotateFlip(rotateFlip.Value);
                    corrected = true;
                    var baseName = Path.GetFileNameWithoutExtension(sourcePath);
                    var outputName = string.Format(
                        "{0}-{1}-oriented.png",
                        MakeSafeName(baseName),
                        GetSourceFingerprint(sourcePath));
                    outputPath = SafeCachePath(cacheDirectory, outputName);
                    if (!IsUsableCacheFile(outputPath))
                    {
                        var temporaryPath = GetTemporarySiblingPath(outputPath);
                        try
                        {
                            image.Save(temporaryPath, ImageFormat.Png);
                            cancellationToken.ThrowIfCancellationRequested();
                            CommitCacheFile(temporaryPath, outputPath);
                        }
                        finally
                        {
                            TryDelete(temporaryPath);
                        }
                    }
                }

                width = image.Width;
                height = image.Height;
            }

            return new ImportedPage
            {
                SourcePath = sourcePath,
                ImagePath = outputPath,
                StudentName = Path.GetFileNameWithoutExtension(sourcePath),
                SourcePageNumber = 1,
                IsPdfPage = false,
                WasOrientationCorrected = corrected,
                PixelWidth = width,
                PixelHeight = height
            };
        }

        private static ushort ReadExifOrientation(Image image)
        {
            const int orientationPropertyId = 0x0112;
            if (image == null ||
                Array.IndexOf(image.PropertyIdList, orientationPropertyId) < 0)
            {
                return 1;
            }

            try
            {
                var property = image.GetPropertyItem(orientationPropertyId);
                if (property == null || property.Value == null || property.Value.Length < 2)
                {
                    return 1;
                }
                return BitConverter.ToUInt16(property.Value, 0);
            }
            catch (ArgumentException)
            {
                return 1;
            }
        }

        private static RotateFlipType? GetRotateFlipType(ushort orientation)
        {
            switch (orientation)
            {
                case 2:
                    return RotateFlipType.RotateNoneFlipX;
                case 3:
                    return RotateFlipType.Rotate180FlipNone;
                case 4:
                    return RotateFlipType.Rotate180FlipX;
                case 5:
                    return RotateFlipType.Rotate90FlipX;
                case 6:
                    return RotateFlipType.Rotate90FlipNone;
                case 7:
                    return RotateFlipType.Rotate270FlipX;
                case 8:
                    return RotateFlipType.Rotate270FlipNone;
                default:
                    return null;
            }
        }

        private static string GetSourceFingerprint(string sourcePath)
        {
            var info = new FileInfo(sourcePath);
            var sourceIdentity = string.Concat(
                info.FullName.ToUpperInvariant(),
                "|",
                info.Length,
                "|",
                info.LastWriteTimeUtc.Ticks);
            using (var sha256 = SHA256.Create())
            {
                return BitConverter.ToString(
                        sha256.ComputeHash(Encoding.UTF8.GetBytes(sourceIdentity)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant()
                    .Substring(0, 20);
            }
        }

        private static string MakeSafeName(string value)
        {
            var result = new StringBuilder();
            foreach (var character in value ?? string.Empty)
            {
                if (result.Length >= 48)
                {
                    break;
                }
                if (char.IsLetterOrDigit(character) ||
                    character == '-' ||
                    character == '_')
                {
                    result.Append(character);
                }
                else
                {
                    result.Append('_');
                }
            }
            return result.Length == 0 ? "document" : result.ToString();
        }

        private static string SafeCachePath(string cacheDirectory, string fileName)
        {
            if (Path.IsPathRooted(fileName))
            {
                throw new InvalidOperationException("缓存文件名不能是绝对路径。");
            }
            var root = Path.GetFullPath(cacheDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var candidate = Path.GetFullPath(Path.Combine(root, fileName));
            if (!candidate.StartsWith(
                root + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("缓存文件路径超出指定目录。");
            }
            return candidate;
        }

        private static string GetTemporarySiblingPath(string outputPath)
        {
            var directory = Path.GetDirectoryName(outputPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("缓存输出缺少目录。");
            }
            return SafeCachePath(
                directory,
                "." + Path.GetFileName(outputPath) + "." +
                Guid.NewGuid().ToString("N") + ".tmp");
        }

        private static void CommitCacheFile(string temporaryPath, string outputPath)
        {
            if (File.Exists(outputPath))
            {
                TryDelete(temporaryPath);
                return;
            }
            try
            {
                File.Move(temporaryPath, outputPath);
            }
            catch (IOException)
            {
                if (!File.Exists(outputPath))
                {
                    throw;
                }
                TryDelete(temporaryPath);
            }
        }

        private static bool IsUsableCacheFile(string path)
        {
            try
            {
                return File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // A stale temporary cache file is harmless.
            }
        }

        private static void Report(
            IProgress<ImportProgress> progress,
            ImportStage stage,
            int current,
            int total,
            string currentFile,
            string message)
        {
            if (progress == null)
            {
                return;
            }
            progress.Report(new ImportProgress
            {
                Stage = stage,
                Current = current,
                Total = total,
                CurrentFile = currentFile,
                Message = message
            });
        }

        private static Task<T> AwaitOperationAsync<T>(
            IAsyncOperation<T> operation,
            CancellationToken cancellationToken)
        {
            if (operation == null)
            {
                throw new ArgumentNullException("operation");
            }

            var completion = new TaskCompletionSource<T>();
            var registration = cancellationToken.Register(
                delegate
                {
                    try
                    {
                        operation.Cancel();
                    }
                    catch
                    {
                        // Cancellation is best effort; completion still settles the task.
                    }
                });
            operation.Completed = delegate(IAsyncOperation<T> asyncOperation, AsyncStatus status)
            {
                registration.Dispose();
                try
                {
                    switch (status)
                    {
                        case AsyncStatus.Completed:
                            completion.TrySetResult(asyncOperation.GetResults());
                            break;
                        case AsyncStatus.Canceled:
                            completion.TrySetCanceled();
                            break;
                        case AsyncStatus.Error:
                            completion.TrySetException(
                                asyncOperation.ErrorCode ??
                                new InvalidOperationException("Windows 异步操作失败。"));
                            break;
                        default:
                            completion.TrySetException(
                                new InvalidOperationException("Windows 异步操作状态无效。"));
                            break;
                    }
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            };
            return completion.Task;
        }

        private static Task AwaitActionAsync(
            IAsyncAction action,
            CancellationToken cancellationToken)
        {
            if (action == null)
            {
                throw new ArgumentNullException("action");
            }

            var completion = new TaskCompletionSource<object>();
            var registration = cancellationToken.Register(
                delegate
                {
                    try
                    {
                        action.Cancel();
                    }
                    catch
                    {
                        // Cancellation is best effort; completion still settles the task.
                    }
                });
            action.Completed = delegate(IAsyncAction asyncAction, AsyncStatus status)
            {
                registration.Dispose();
                try
                {
                    switch (status)
                    {
                        case AsyncStatus.Completed:
                            asyncAction.GetResults();
                            completion.TrySetResult(null);
                            break;
                        case AsyncStatus.Canceled:
                            completion.TrySetCanceled();
                            break;
                        case AsyncStatus.Error:
                            completion.TrySetException(
                                asyncAction.ErrorCode ??
                                new InvalidOperationException("Windows 异步操作失败。"));
                            break;
                        default:
                            completion.TrySetException(
                                new InvalidOperationException("Windows 异步操作状态无效。"));
                            break;
                    }
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
            };
            return completion.Task;
        }

        private sealed class ImportSource
        {
            public ImportSource(string path, bool isPdf, int pageCount)
            {
                Path = path;
                IsPdf = isPdf;
                PageCount = pageCount;
            }

            public string Path { get; private set; }

            public bool IsPdf { get; private set; }

            public int PageCount { get; private set; }
        }
    }
}

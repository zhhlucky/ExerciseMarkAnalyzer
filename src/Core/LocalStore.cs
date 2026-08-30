using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ExerciseMarkAnalyzer.Core
{
    public sealed class LocalDataUsage
    {
        public long Bytes { get; set; }

        public int FileCount { get; set; }
    }

    /// <summary>
    /// Stores all business data below %LOCALAPPDATA%\ExerciseMarkAnalyzer.
    /// A custom root is accepted for tests and portable diagnostics.
    /// </summary>
    public sealed class LocalStore
    {
        private const string ApplicationDirectoryName = "ExerciseMarkAnalyzer";
        private readonly SemaphoreSlim ioGate;

        public LocalStore()
            : this(null)
        {
        }

        public LocalStore(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                rootDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    ApplicationDirectoryName);
            }

            RootDirectory = Path.GetFullPath(rootDirectory);
            TemplatesDirectory = SafeCombine(RootDirectory, "Templates");
            BatchesDirectory = SafeCombine(RootDirectory, "Batches");
            AlignmentCacheDirectory = SafeCombine(RootDirectory, "AlignmentCache");
            ImportCacheDirectory = SafeCombine(RootDirectory, "ImportCache");
            ioGate = new SemaphoreSlim(1, 1);

            Directory.CreateDirectory(TemplatesDirectory);
            Directory.CreateDirectory(BatchesDirectory);
            Directory.CreateDirectory(AlignmentCacheDirectory);
            Directory.CreateDirectory(ImportCacheDirectory);
        }

        public string RootDirectory { get; private set; }

        public string TemplatesDirectory { get; private set; }

        public string BatchesDirectory { get; private set; }

        public string AlignmentCacheDirectory { get; private set; }

        public string ImportCacheDirectory { get; private set; }

        public Task SaveTemplateAsync(
            TemplateDefinition template,
            CancellationToken cancellationToken)
        {
            if (template == null)
            {
                throw new ArgumentNullException("template");
            }
            ValidateIdentifier(template.Id, "template.Id");
            template.UpdatedUtc = DateTime.UtcNow;
            var path = GetEntityPath(TemplatesDirectory, template.Id);
            return WriteWithGateAsync(path, template, cancellationToken);
        }

        public Task SaveTemplateAsync(TemplateDefinition template)
        {
            return SaveTemplateAsync(template, CancellationToken.None);
        }

        public Task<TemplateDefinition> LoadTemplateAsync(
            string templateId,
            CancellationToken cancellationToken)
        {
            ValidateIdentifier(templateId, "templateId");
            return ReadWithGateAsync<TemplateDefinition>(
                GetEntityPath(TemplatesDirectory, templateId),
                cancellationToken);
        }

        public Task<TemplateDefinition> LoadTemplateAsync(string templateId)
        {
            return LoadTemplateAsync(templateId, CancellationToken.None);
        }

        public Task<List<TemplateDefinition>> GetTemplatesAsync(
            CancellationToken cancellationToken)
        {
            return ReadAllWithGateAsync<TemplateDefinition>(
                TemplatesDirectory,
                cancellationToken);
        }

        public Task<List<TemplateDefinition>> GetTemplatesAsync()
        {
            return GetTemplatesAsync(CancellationToken.None);
        }

        public Task DeleteTemplateAsync(
            string templateId,
            CancellationToken cancellationToken)
        {
            ValidateIdentifier(templateId, "templateId");
            return DeleteWithGateAsync(
                GetEntityPath(TemplatesDirectory, templateId),
                cancellationToken);
        }

        public Task SaveBatchAsync(
            BatchProject batch,
            CancellationToken cancellationToken)
        {
            if (batch == null)
            {
                throw new ArgumentNullException("batch");
            }
            ValidateIdentifier(batch.Id, "batch.Id");
            batch.UpdatedUtc = DateTime.UtcNow;
            var path = GetEntityPath(BatchesDirectory, batch.Id);
            return WriteWithGateAsync(path, batch, cancellationToken);
        }

        public Task SaveBatchAsync(BatchProject batch)
        {
            return SaveBatchAsync(batch, CancellationToken.None);
        }

        public Task<BatchProject> LoadBatchAsync(
            string batchId,
            CancellationToken cancellationToken)
        {
            ValidateIdentifier(batchId, "batchId");
            return ReadWithGateAsync<BatchProject>(
                GetEntityPath(BatchesDirectory, batchId),
                cancellationToken);
        }

        public Task<BatchProject> LoadBatchAsync(string batchId)
        {
            return LoadBatchAsync(batchId, CancellationToken.None);
        }

        public Task<List<BatchProject>> GetBatchesAsync(
            CancellationToken cancellationToken)
        {
            return ReadAllWithGateAsync<BatchProject>(
                BatchesDirectory,
                cancellationToken);
        }

        public Task<List<BatchProject>> GetBatchesAsync()
        {
            return GetBatchesAsync(CancellationToken.None);
        }

        public Task DeleteBatchAsync(
            string batchId,
            CancellationToken cancellationToken)
        {
            ValidateIdentifier(batchId, "batchId");
            return DeleteWithGateAsync(
                GetEntityPath(BatchesDirectory, batchId),
                cancellationToken);
        }

        public Task SaveAlignmentCacheAsync(
            AlignmentCacheEntry entry,
            CancellationToken cancellationToken)
        {
            if (entry == null)
            {
                throw new ArgumentNullException("entry");
            }
            ValidateIdentifier(entry.CacheKey, "entry.CacheKey");
            entry.UpdatedUtc = DateTime.UtcNow;
            return WriteWithGateAsync(
                GetEntityPath(AlignmentCacheDirectory, entry.CacheKey),
                entry,
                cancellationToken);
        }

        public Task SaveAlignmentCacheAsync(AlignmentCacheEntry entry)
        {
            return SaveAlignmentCacheAsync(entry, CancellationToken.None);
        }

        public Task<AlignmentCacheEntry> LoadAlignmentCacheAsync(
            string cacheKey,
            CancellationToken cancellationToken)
        {
            ValidateIdentifier(cacheKey, "cacheKey");
            return ReadWithGateAsync<AlignmentCacheEntry>(
                GetEntityPath(AlignmentCacheDirectory, cacheKey),
                cancellationToken);
        }

        public Task<AlignmentCacheEntry> LoadAlignmentCacheAsync(string cacheKey)
        {
            return LoadAlignmentCacheAsync(cacheKey, CancellationToken.None);
        }

        public Task DeleteAlignmentCacheAsync(
            string cacheKey,
            CancellationToken cancellationToken)
        {
            ValidateIdentifier(cacheKey, "cacheKey");
            return DeleteWithGateAsync(
                GetEntityPath(AlignmentCacheDirectory, cacheKey),
                cancellationToken);
        }

        public string GetBatchImportCacheDirectory(string batchId)
        {
            ValidateIdentifier(batchId, "batchId");
            var directory = SafeCombine(ImportCacheDirectory, GetSafeFileKey(batchId));
            Directory.CreateDirectory(directory);
            return directory;
        }

        public async Task<LocalDataUsage> GetDataUsageAsync(
            CancellationToken cancellationToken)
        {
            await ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await Task.Run(
                        () => MeasureOwnedData(cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                ioGate.Release();
            }
        }

        public Task<LocalDataUsage> GetDataUsageAsync()
        {
            return GetDataUsageAsync(CancellationToken.None);
        }

        /// <summary>
        /// Permanently clears every file owned by this application and then
        /// recreates the empty storage layout. Files imported from locations
        /// outside RootDirectory are never touched.
        /// </summary>
        public async Task<LocalDataUsage> ClearAllDataAsync(
            CancellationToken cancellationToken)
        {
            await ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var usage = await Task.Run(
                        () => MeasureOwnedData(cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
                await Task.Run(
                        () => ClearOwnedData(cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
                return usage;
            }
            finally
            {
                ioGate.Release();
            }
        }

        public Task<LocalDataUsage> ClearAllDataAsync()
        {
            return ClearAllDataAsync(CancellationToken.None);
        }

        public void SaveTemplate(TemplateDefinition template)
        {
            SaveTemplateAsync(template, CancellationToken.None).GetAwaiter().GetResult();
        }

        public TemplateDefinition LoadTemplate(string templateId)
        {
            return LoadTemplateAsync(templateId, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }

        public void SaveBatch(BatchProject batch)
        {
            SaveBatchAsync(batch, CancellationToken.None).GetAwaiter().GetResult();
        }

        public BatchProject LoadBatch(string batchId)
        {
            return LoadBatchAsync(batchId, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }

        public void SaveAlignmentCache(AlignmentCacheEntry entry)
        {
            SaveAlignmentCacheAsync(entry, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }

        public AlignmentCacheEntry LoadAlignmentCache(string cacheKey)
        {
            return LoadAlignmentCacheAsync(cacheKey, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }

        private async Task WriteWithGateAsync<T>(
            string path,
            T value,
            CancellationToken cancellationToken)
        {
            await ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await WriteJsonAtomicAsync(path, value, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                ioGate.Release();
            }
        }

        private async Task<T> ReadWithGateAsync<T>(
            string path,
            CancellationToken cancellationToken)
            where T : class
        {
            await ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await ReadJsonAsync<T>(path, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                ioGate.Release();
            }
        }

        private async Task<List<T>> ReadAllWithGateAsync<T>(
            string directory,
            CancellationToken cancellationToken)
            where T : class
        {
            await ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var items = new List<T>();
                var files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
                    .OrderBy(path => Path.GetFileName(path), NaturalStringComparer.Instance)
                    .ToArray();
                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var item = await ReadJsonAsync<T>(file, cancellationToken)
                        .ConfigureAwait(false);
                    if (item != null)
                    {
                        items.Add(item);
                    }
                }
                return items;
            }
            finally
            {
                ioGate.Release();
            }
        }

        private async Task DeleteWithGateAsync(
            string path,
            CancellationToken cancellationToken)
        {
            await ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            finally
            {
                ioGate.Release();
            }
        }

        private static async Task WriteJsonAtomicAsync<T>(
            string targetPath,
            T value,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var serializer = CreateSerializer(typeof(T));
            byte[] bytes;
            using (var buffer = new MemoryStream())
            {
                serializer.WriteObject(buffer, value);
                bytes = buffer.ToArray();
            }

            var targetDirectory = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new InvalidOperationException("持久化目标缺少目录。");
            }
            Directory.CreateDirectory(targetDirectory);

            var temporaryPath = SafeCombine(
                targetDirectory,
                "." + Path.GetFileName(targetPath) + "." +
                Guid.NewGuid().ToString("N") + ".tmp");
            var backupPath = SafeCombine(
                targetDirectory,
                "." + Path.GetFileName(targetPath) + "." +
                Guid.NewGuid().ToString("N") + ".bak");
            try
            {
                using (var output = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    65536,
                    FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await output.WriteAsync(bytes, 0, bytes.Length, cancellationToken)
                        .ConfigureAwait(false);
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                    output.Flush(true);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (File.Exists(targetPath))
                {
                    File.Replace(temporaryPath, targetPath, backupPath, true);
                    TryDelete(backupPath);
                }
                else
                {
                    try
                    {
                        File.Move(temporaryPath, targetPath);
                    }
                    catch (IOException)
                    {
                        if (!File.Exists(targetPath))
                        {
                            throw;
                        }
                        File.Replace(temporaryPath, targetPath, backupPath, true);
                        TryDelete(backupPath);
                    }
                }
            }
            finally
            {
                TryDelete(temporaryPath);
                TryDelete(backupPath);
            }
        }

        private static async Task<T> ReadJsonAsync<T>(
            string path,
            CancellationToken cancellationToken)
            where T : class
        {
            if (!File.Exists(path))
            {
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            using (var input = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var buffer = new MemoryStream())
            {
                await input.CopyToAsync(buffer, 65536, cancellationToken)
                    .ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                buffer.Position = 0;
                try
                {
                    return (T)CreateSerializer(typeof(T)).ReadObject(buffer);
                }
                catch (SerializationException exception)
                {
                    throw new InvalidDataException(
                        "本地数据文件损坏或版本不兼容：" + path,
                        exception);
                }
            }
        }

        private static DataContractJsonSerializer CreateSerializer(Type type)
        {
            return new DataContractJsonSerializer(
                type,
                new DataContractJsonSerializerSettings
                {
                    UseSimpleDictionaryFormat = true,
                    SerializeReadOnlyTypes = false
                });
        }

        private static string GetEntityPath(string directory, string identifier)
        {
            return SafeCombine(directory, GetSafeFileKey(identifier) + ".json");
        }

        private LocalDataUsage MeasureOwnedData(
            CancellationToken cancellationToken)
        {
            var usage = new LocalDataUsage();
            if (!Directory.Exists(RootDirectory))
            {
                return usage;
            }

            foreach (var file in Directory.GetFiles(
                RootDirectory,
                "*",
                SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureOwnedPath(file);
                usage.Bytes += new FileInfo(file).Length;
                usage.FileCount++;
            }

            foreach (var directory in Directory.GetDirectories(
                RootDirectory,
                "*",
                SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                MeasureOwnedDirectory(
                    directory,
                    usage,
                    cancellationToken);
            }
            return usage;
        }

        private void MeasureOwnedDirectory(
            string directory,
            LocalDataUsage usage,
            CancellationToken cancellationToken)
        {
            EnsureOwnedPath(directory);
            var attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return;
            }

            foreach (var file in Directory.GetFiles(
                directory,
                "*",
                SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureOwnedPath(file);
                usage.Bytes += new FileInfo(file).Length;
                usage.FileCount++;
            }
            foreach (var child in Directory.GetDirectories(
                directory,
                "*",
                SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                MeasureOwnedDirectory(
                    child,
                    usage,
                    cancellationToken);
            }
        }

        private void ClearOwnedData(CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(RootDirectory);
            foreach (var file in Directory.GetFiles(
                RootDirectory,
                "*",
                SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureOwnedPath(file);
                File.Delete(file);
            }

            foreach (var directory in Directory.GetDirectories(
                RootDirectory,
                "*",
                SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                DeleteOwnedDirectory(
                    directory,
                    cancellationToken);
            }

            Directory.CreateDirectory(TemplatesDirectory);
            Directory.CreateDirectory(BatchesDirectory);
            Directory.CreateDirectory(AlignmentCacheDirectory);
            Directory.CreateDirectory(ImportCacheDirectory);
        }

        private void DeleteOwnedDirectory(
            string directory,
            CancellationToken cancellationToken)
        {
            EnsureOwnedPath(directory);
            var attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                Directory.Delete(directory, false);
                return;
            }

            foreach (var file in Directory.GetFiles(
                directory,
                "*",
                SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureOwnedPath(file);
                File.Delete(file);
            }
            foreach (var child in Directory.GetDirectories(
                directory,
                "*",
                SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                DeleteOwnedDirectory(
                    child,
                    cancellationToken);
            }
            Directory.Delete(directory, false);
        }

        private void EnsureOwnedPath(string path)
        {
            var root = Path.GetFullPath(RootDirectory)
                .TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);
            var candidate = Path.GetFullPath(path);
            var prefix = root + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "拒绝清理本软件数据目录以外的文件。");
            }
        }

        private static string GetSafeFileKey(string value)
        {
            ValidateIdentifier(value, "value");
            var display = new StringBuilder();
            foreach (var character in value.Trim())
            {
                if (display.Length >= 36)
                {
                    break;
                }
                if (char.IsLetterOrDigit(character) || character == '-' || character == '_')
                {
                    display.Append(character);
                }
                else
                {
                    display.Append('_');
                }
            }
            if (display.Length == 0)
            {
                display.Append("item");
            }

            string hash;
            using (var sha256 = SHA256.Create())
            {
                hash = BitConverter.ToString(
                        sha256.ComputeHash(Encoding.UTF8.GetBytes(value)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant()
                    .Substring(0, 20);
            }
            return display + "-" + hash;
        }

        private static void ValidateIdentifier(string identifier, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(identifier))
            {
                throw new ArgumentException("标识不能为空。", parameterName);
            }
            if (identifier.Length > 512)
            {
                throw new ArgumentException("标识过长。", parameterName);
            }
            if (identifier.IndexOf('\0') >= 0)
            {
                throw new ArgumentException("标识包含无效字符。", parameterName);
            }
        }

        private static string SafeCombine(string parentDirectory, string childName)
        {
            if (string.IsNullOrWhiteSpace(parentDirectory))
            {
                throw new ArgumentException("父目录不能为空。", "parentDirectory");
            }
            if (string.IsNullOrWhiteSpace(childName))
            {
                throw new ArgumentException("子路径不能为空。", "childName");
            }
            if (Path.IsPathRooted(childName))
            {
                throw new InvalidOperationException("不允许使用绝对子路径。");
            }

            var parent = Path.GetFullPath(parentDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var candidate = Path.GetFullPath(Path.Combine(parent, childName));
            var prefix = parent + Path.DirectorySeparatorChar;
            if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("目标路径超出本地数据目录。");
            }
            return candidate;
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
                // Temporary/backup cleanup must not mask a successful data write.
            }
        }
    }
}

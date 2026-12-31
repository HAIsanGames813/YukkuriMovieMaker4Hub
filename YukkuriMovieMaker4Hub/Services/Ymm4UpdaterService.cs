using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace YukkuriMovieMaker4Hub
{
    public sealed class Ymm4UpdateProgress
    {
        public string Message { get; init; } = string.Empty;
        public double Percent { get; init; }
        public bool IsIndeterminate { get; init; }
    }

    public sealed class Ymm4Manifest
    {
        [JsonPropertyName("Files")]
        public List<Ymm4FileEntry> Files { get; set; } = new();

        [JsonPropertyName("HashAlgorithm")]
        public string HashAlgorithm { get; set; } = "SHA256";
    }

    public sealed class Ymm4FileEntry
    {
        [JsonPropertyName("File")]
        public string File { get; set; } = string.Empty;

        [JsonPropertyName("Hash")]
        public string Hash { get; set; } = string.Empty;

        [JsonPropertyName("Size")]
        public long Size { get; set; }
    }

    /// <summary>
    /// YMM4本体DLLに依存せず、公式アップデートサーバー（manjubox.net）から
    /// バージョン一覧・マニフェスト取得、SHA-256差分ダウンロード、適用を行うサービス。
    /// </summary>
    public static class Ymm4UpdaterService
    {
        private const string StandardBaseUrl = "https://manjubox.net/Install/YukkuriMovieMaker_v4";
        private const string LiteBaseUrl = "https://manjubox.net/Install/YukkuriMovieMaker_v4_Lite";

        private static readonly HttpClient _http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("YukkuriMovieMaker4Hub");
            return client;
        }

        public static string GetBaseUrl(bool isLite) => isLite ? LiteBaseUrl : StandardBaseUrl;

        public static string GetEditionName(bool isLite) =>
            isLite ? Translate.Ymm4EditionLite : Translate.Ymm4EditionStandard;

        /// <summary>
        /// インストール済みフォルダ内のライセンスファイルおよびAquesTalkフォルダから
        /// Lite版か通常版かを判定する。
        /// </summary>
        public static bool DetectIsLite(string rootDirectory)
        {
            if (string.IsNullOrEmpty(rootDirectory)) return false;

            string liteLicense = Path.Combine(rootDirectory, "Resources", "License", "ゆっくりMovieMaker4 Lite.txt");
            if (File.Exists(liteLicense)) return true;

            string stdLicense = Path.Combine(rootDirectory, "Resources", "License", "ゆっくりMovieMaker4.txt");
            string aqDir = Path.Combine(rootDirectory, "Resources", "AquesTalk");
            if (File.Exists(stdLicense) || Directory.Exists(aqDir)) return false;

            return rootDirectory.Contains("Lite", StringComparison.OrdinalIgnoreCase);
        }

        public static async Task<List<Version>> GetVersionListAsync(bool isLite, CancellationToken ct)
        {
            string url = $"{GetBaseUrl(isLite)}/versionlist2.php";
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            string text = (await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).TrimStart('\uFEFF');
            return text
                .Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => Version.TryParse(line.Trim(), out var v) ? v : null)
                .Where(v => v != null)
                .Cast<Version>()
                .Distinct()
                .OrderByDescending(v => v)
                .ToList();
        }

        public static string GetVersionBaseUrl(bool isLite, Version version) =>
            $"{GetBaseUrl(isLite)}/Application%20Files/YukkuriMovieMaker_{version.Major}_{version.Minor}_{version.Build}_{version.Revision}";

        public static async Task<Ymm4Manifest> GetManifestAsync(bool isLite, Version version, CancellationToken ct)
        {
            string url = $"{GetVersionBaseUrl(isLite, version)}/YukkuriMovieMaker.json";
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            string json = (await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).TrimStart('\uFEFF');
            var manifest = JsonSerializer.Deserialize<Ymm4Manifest>(json);
            if (manifest == null || manifest.Files == null || manifest.Files.Count == 0)
            {
                throw new InvalidDataException("Invalid YMM4 update manifest.");
            }

            ValidateManifest(manifest);
            return manifest;
        }

        private static void ValidateManifest(Ymm4Manifest manifest)
        {
            // Hash names are passed to IncrementalHash. Accept only the algorithm the
            // official manifest is expected to use, so malformed input fails clearly.
            if (!string.Equals(manifest.HashAlgorithm, "SHA256", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsupported hash algorithm in YMM4 update manifest.");

            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in manifest.Files)
            {
                if (entry == null || string.IsNullOrWhiteSpace(entry.File) || entry.Size < 0 || string.IsNullOrWhiteSpace(entry.Hash))
                    throw new InvalidDataException("Invalid file entry in YMM4 update manifest.");

                string relative = entry.File.Replace('\\', '/');
                if (relative.StartsWith("/", StringComparison.Ordinal) ||
                    relative.Contains(':') ||
                    relative.Split('/').Any(segment => segment.Length == 0 || segment == "." || segment == ".."))
                    throw new InvalidDataException("Unsafe file path in YMM4 update manifest.");

                if (!paths.Add(relative))
                    throw new InvalidDataException("Duplicate file path in YMM4 update manifest.");

                try
                {
                    if (Convert.FromBase64String(entry.Hash).Length != 32)
                        throw new InvalidDataException("Invalid SHA-256 hash in YMM4 update manifest.");
                }
                catch (FormatException ex)
                {
                    throw new InvalidDataException("Invalid SHA-256 hash in YMM4 update manifest.", ex);
                }
            }
        }

        private static string GetContainedPath(string rootDirectory, string relativePath)
        {
            string root = Path.GetFullPath(rootDirectory);
            string fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
            string rootPrefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update path escapes its destination directory.");
            return fullPath;
        }

        public static bool IsInstanceProcessRunning(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return false;
            string fullTarget = Path.GetFullPath(exePath);

            try
            {
                foreach (var proc in Process.GetProcessesByName("YukkuriMovieMaker"))
                {
                    try
                    {
                        string? procPath = proc.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(procPath) &&
                            string.Equals(Path.GetFullPath(procPath), fullTarget, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        // アクセス権限の都合で取得できない別プロセスは無視
                    }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            catch { }

            return false;
        }

        /// <summary>
        /// 差分ファイルを一時ディレクトリにダウンロード・検証し、返却する。
        /// 適用は ApplyDownloadedFilesAsync で行う。
        /// </summary>
        public static async Task<(string TempAppDir, int ChangedCount)> DownloadDiffAsync(
            string appDir,
            bool isLite,
            Version targetVersion,
            IProgress<Ymm4UpdateProgress> progress,
            CancellationToken ct)
        {
            progress.Report(new Ymm4UpdateProgress
            {
                Message = Translate.Ymm4GettingManifest,
                Percent = 0,
                IsIndeterminate = true
            });

            var manifest = await GetManifestAsync(isLite, targetVersion, ct).ConfigureAwait(false);
            string baseUrl = GetVersionBaseUrl(isLite, targetVersion);
            string hashAlgName = string.IsNullOrWhiteSpace(manifest.HashAlgorithm) ? "SHA256" : manifest.HashAlgorithm;

            string tempRoot = Path.Combine(Path.GetTempPath(), $"YMM4Hub_Update_{Guid.NewGuid():N}");
            string tempAppDir = Path.Combine(tempRoot, "app");
            Directory.CreateDirectory(tempAppDir);

            try
            {
                int total = manifest.Files.Count;
                int compared = 0;
                var diffFiles = new List<Ymm4FileEntry>();
                var compareLock = new object();

                using (var hashSem = new SemaphoreSlim(4, 4))
                {
                    var compareTasks = manifest.Files.Select(async entry =>
                    {
                        await hashSem.WaitAsync(ct).ConfigureAwait(false);
                        try
                        {
                            string localPath = GetContainedPath(appDir, entry.File);
                            bool isMatch = false;
                            if (File.Exists(localPath))
                            {
                                var info = new FileInfo(localPath);
                                if (info.Length == entry.Size)
                                {
                                    string localHash = await ComputeHashBase64Async(localPath, hashAlgName, ct).ConfigureAwait(false);
                                    isMatch = string.Equals(localHash, entry.Hash, StringComparison.Ordinal);
                                }
                            }

                            int done;
                            lock (compareLock)
                            {
                                if (!isMatch) diffFiles.Add(entry);
                                compared++;
                                done = compared;
                            }

                            if (done == total || done % 10 == 0)
                            {
                                progress.Report(new Ymm4UpdateProgress
                                {
                                    Message = string.Format(Translate.Ymm4ComparingFiles, done, total),
                                    Percent = done * 25.0 / Math.Max(1, total),
                                    IsIndeterminate = false
                                });
                            }
                        }
                        finally
                        {
                            hashSem.Release();
                        }
                    });

                    await Task.WhenAll(compareTasks).ConfigureAwait(false);
                }

                // YukkuriMovieMaker.json 自体も更新対象として保存
                string manifestJson = JsonSerializer.Serialize(manifest);
                await File.WriteAllTextAsync(Path.Combine(tempAppDir, "YukkuriMovieMaker.json"), manifestJson, ct).ConfigureAwait(false);

                int diffTotal = diffFiles.Count;
                int downloaded = 0;

                using (var dlSem = new SemaphoreSlim(4, 4))
                {
                    var dlTasks = diffFiles.Select(async entry =>
                    {
                        await dlSem.WaitAsync(ct).ConfigureAwait(false);
                        try
                        {
                            string relUrl = entry.File.Replace('\\', '/');
                            string fileUrl = $"{baseUrl}/{Uri.EscapeDataString(relUrl).Replace("%2F", "/")}";
                            string destPath = GetContainedPath(tempAppDir, entry.File);
                            string? destDir = Path.GetDirectoryName(destPath);
                            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                            {
                                Directory.CreateDirectory(destDir);
                            }

                            Exception? lastEx = null;
                            for (int retry = 0; retry < 5; retry++)
                            {
                                ct.ThrowIfCancellationRequested();
                                try
                                {
                                    using (var res = await _http.GetAsync(fileUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                                    {
                                        res.EnsureSuccessStatusCode();
                                        await using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                                        await res.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
                                    }

                                    var downloadedInfo = new FileInfo(destPath);
                                    if (downloadedInfo.Length != entry.Size)
                                    {
                                        throw new InvalidDataException($"Size mismatch for {entry.File}: expected {entry.Size}, got {downloadedInfo.Length}");
                                    }
                                    string actualHash = await ComputeHashBase64Async(destPath, hashAlgName, ct).ConfigureAwait(false);
                                    if (!string.Equals(actualHash, entry.Hash, StringComparison.Ordinal))
                                    {
                                        throw new InvalidDataException($"Hash mismatch for {entry.File}");
                                    }

                                    lastEx = null;
                                    break;
                                }
                                catch (OperationCanceledException)
                                {
                                    throw;
                                }
                                catch (Exception ex)
                                {
                                    lastEx = ex;
                                    if (retry < 4) await Task.Delay(800, ct).ConfigureAwait(false);
                                }
                            }

                            if (lastEx != null) throw lastEx;

                            int done = Interlocked.Increment(ref downloaded);
                            progress.Report(new Ymm4UpdateProgress
                            {
                                Message = string.Format(Translate.Ymm4DownloadingFile, done, diffTotal, entry.File),
                                Percent = 25.0 + (done * 60.0 / Math.Max(1, diffTotal)),
                                IsIndeterminate = false
                            });
                        }
                        finally
                        {
                            dlSem.Release();
                        }
                    });

                    await Task.WhenAll(dlTasks).ConfigureAwait(false);
                }

                // 32bit OS の場合は Resources\AnyCPU 内の設定ファイルを適用
                if (!Environment.Is64BitOperatingSystem)
                {
                    string anyCpuDir = Path.Combine(tempAppDir, "Resources", "AnyCPU");
                    foreach (string name in new[] { "YukkuriMovieMaker.runtimeconfig.json", "YukkuriMovieMaker.deps.json" })
                    {
                        string src = Path.Combine(anyCpuDir, name);
                        if (File.Exists(src))
                        {
                            File.Copy(src, Path.Combine(tempAppDir, name), overwrite: true);
                        }
                    }
                }

                return (tempAppDir, diffTotal);
            }
            catch
            {
                CleanupTempDir(tempAppDir);
                throw;
            }
        }

        public static async Task ApplyDownloadedFilesAsync(
            string tempAppDir,
            string appDir,
            IProgress<Ymm4UpdateProgress> progress,
            CancellationToken ct)
        {
            var files = Directory.GetFiles(tempAppDir, "*", SearchOption.AllDirectories);
            int total = files.Length;

            try
            {
                for (int i = 0; i < total; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string src = files[i];
                    string rel = Path.GetRelativePath(tempAppDir, src);
                    string dst = GetContainedPath(appDir, rel);
                    string? dstDir = Path.GetDirectoryName(dst);
                    if (!string.IsNullOrEmpty(dstDir) && !Directory.Exists(dstDir))
                    {
                        Directory.CreateDirectory(dstDir);
                    }

                    int retry = 0;
                    while (true)
                    {
                        try
                        {
                            await Task.Run(() => File.Copy(src, dst, overwrite: true), ct).ConfigureAwait(false);
                            break;
                        }
                        catch (IOException) when (retry < 15)
                        {
                            retry++;
                            await Task.Delay(500, ct).ConfigureAwait(false);
                        }
                    }

                    progress.Report(new Ymm4UpdateProgress
                    {
                        Message = string.Format(Translate.Ymm4ApplyingFiles, i + 1, total, rel),
                        Percent = 85.0 + ((i + 1) * 15.0 / Math.Max(1, total)),
                        IsIndeterminate = false
                    });
                }
            }
            finally
            {
                CleanupTempDir(tempAppDir);
            }
        }

        public static void CleanupTempDir(string? tempAppDir)
        {
            if (string.IsNullOrEmpty(tempAppDir)) return;
            try
            {
                string? parent = Directory.GetParent(tempAppDir)?.FullName;
                string target = !string.IsNullOrEmpty(parent) &&
                                Path.GetFileName(parent).StartsWith("YMM4Hub_Update_", StringComparison.OrdinalIgnoreCase)
                    ? parent
                    : tempAppDir;

                if (Directory.Exists(target))
                {
                    Directory.Delete(target, recursive: true);
                }
            }
            catch { }
        }

        private static async Task<string> ComputeHashBase64Async(string filePath, string hashAlgorithmName, CancellationToken ct)
        {
            await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576, FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var hasher = IncrementalHash.CreateHash(new HashAlgorithmName(hashAlgorithmName));
            byte[] buffer = ArrayPool<byte>.Shared.Rent(1048576);
            try
            {
                int read;
                while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    hasher.AppendData(buffer, 0, read);
                }
                return Convert.ToBase64String(hasher.GetHashAndReset());
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }
}

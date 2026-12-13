using System.IO;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace NakClean.Services;

public sealed record DuplicateFileItem(string Path, string Name, string Folder, long Size, DateTime ModifiedUtc, bool IsOriginal);

public sealed record DuplicateGroup(string HashHex, long FileSize, List<DuplicateFileItem> Files)
{
    public long WastedBytes => FileSize * Math.Max(0, Files.Count - 1);
}

public sealed record DuplicateScanResult(
    List<DuplicateGroup> Groups,
    int TotalFilesScanned,
    int TotalGroups,
    int TotalExtraCopies,
    long TotalWastedBytes,
    TimeSpan Elapsed);

public readonly record struct DupScanProgress(string StageKey, int Done, int Total, string Detail);

/// <summary>
/// Быстрый и честный поиск дубликатов файлов:
/// 1) мгновенный сбор размеров через MFT для NTFS-дисков (или быстрый FileSystemEnumerable для папок);
/// 2) параллельный отсев по 3 точкам (начало/середина/конец по 16 КБ) + полное чтение за 1 проход для файлов ≤ 256 КБ;
/// 3) параллельный полный SHA-256 с буфером 1 МБ и SequentialScan (адаптивно под SSD/HDD).
/// Пропускает системные папки Windows, символические ссылки, облачные заглушки OneDrive и жёсткие ссылки NTFS.
/// </summary>
public static class DuplicateFinderService
{
    private const int DirectFullThreshold = 256 * 1024;  // файлы ≤ 256 КБ хэшируем полностью за один проход
    private const int SampleChunk = 16 * 1024;           // 3 точки по 16 КБ (48 КБ суммарно) для отсева крупных файлов
    private const int FullBufferBytes = 1024 * 1024;     // буфер 1 МБ для быстрого последовательного чтения
    private const int MaxGroupsReturned = 1500;
    private const FileAttributes CloudRecallAttr = (FileAttributes)0x00400000; // FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS
    private const FileAttributes SkipFileAttrs = FileAttributes.ReparsePoint | FileAttributes.Offline | CloudRecallAttr;

    private static readonly HashSet<string> SkipRootDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData",
        "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs",
        "MSOCache", "Config.Msi", "WindowsApps", "WinSxS"
    };

    private enum DriveSpeedKind { Ssd, Hdd, Unknown }

    private readonly record struct SizeGroup(long Size, List<string> Paths);
    private readonly record struct Stage2WorkItem(int GroupIdx, int SlotIdx, string Path, long Size);
    private readonly record struct Stage2Outcome(bool Valid, string? HashHex, (uint Vol, uint Hi, uint Lo)? Inode, DateTime ModUtc);
    private readonly record struct Stage3Bucket(long Size, List<(string Path, DateTime ModUtc)> Files);
    private readonly record struct Stage3WorkItem(int BucketIdx, int SlotIdx, string Path, long Size);

    public static DuplicateScanResult Scan(
        string rootPath,
        long minSizeBytes,
        IProgress<DupScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long minSize = Math.Max(1, minSizeBytes);

        // Определяем тип носителя автоматически (< 1 мс через Win32) для безопасного подбора потоков
        DriveSpeedKind driveKind = DetectDriveKind(rootPath);

        // Этап 1: сбор файлов и группировка по точному размеру
        progress?.Report(new DupScanProgress("dup_st_walk", 0, 0, rootPath));
        var (sizeCandidates, scanned) = CollectSizeCandidates(rootPath, minSize, progress, ct);

        if (sizeCandidates.Count == 0)
        {
            sw.Stop();
            return new DuplicateScanResult(new List<DuplicateGroup>(), scanned, 0, 0, 0, sw.Elapsed);
        }

        // Этап 2: параллельный частичный хэш (3 точки по 16 КБ) или сразу полный SHA-256 для файлов ≤ 256 КБ
        var stage2Items = new List<Stage2WorkItem>();
        for (int g = 0; g < sizeCandidates.Count; g++)
        {
            var grp = sizeCandidates[g];
            for (int i = 0; i < grp.Paths.Count; i++)
                stage2Items.Add(new Stage2WorkItem(g, i, grp.Paths[i], grp.Size));
        }

        int partialTotal = stage2Items.Count;
        var stage2Results = new Stage2Outcome[partialTotal];
        int partialDone = 0;
        long lastProgressTick = 0;

        progress?.Report(new DupScanProgress("dup_st_fast", 0, partialTotal, ""));

        int stage2Workers = driveKind switch
        {
            DriveSpeedKind.Ssd => Math.Clamp(Environment.ProcessorCount, 4, 8),
            DriveSpeedKind.Hdd => 1,
            _ => 2
        };

        Parallel.For(0, partialTotal,
            new ParallelOptions { MaxDegreeOfParallelism = stage2Workers, CancellationToken = ct },
            () => (Buf: new byte[DirectFullThreshold], Sha: IncrementalHash.CreateHash(HashAlgorithmName.SHA256)),
            (idx, _, tls) =>
            {
                var item = stage2Items[idx];
                stage2Results[idx] = ComputeStage2(item.Path, item.Size, tls.Buf, tls.Sha);

                int done = Interlocked.Increment(ref partialDone);
                if (done == partialTotal || ShouldReport(ref lastProgressTick))
                    progress?.Report(new DupScanProgress("dup_st_fast", done, partialTotal, Path.GetFileName(item.Path)));
                return tls;
            },
            tls => tls.Sha.Dispose());

        // Разбираем итоги этапа 2: мелкие ≤ 256 КБ уже имеют полный SHA-256, крупные идут в этап 3
        var groups = new List<DuplicateGroup>();
        var stage3Buckets = new List<Stage3Bucket>();

        int cursor = 0;
        for (int g = 0; g < sizeCandidates.Count; g++)
        {
            ct.ThrowIfCancellationRequested();
            var grp = sizeCandidates[g];
            int count = grp.Paths.Count;
            bool alreadyFull = grp.Size <= DirectFullThreshold;

            var seenInodes = new HashSet<(uint Vol, uint Hi, uint Lo)>();
            var byPartial = new Dictionary<string, List<(string Path, DateTime ModUtc)>>(StringComparer.Ordinal);

            for (int i = 0; i < count; i++)
            {
                var res = stage2Results[cursor + i];
                if (!res.Valid || res.HashHex is null) continue;
                if (res.Inode.HasValue && !seenInodes.Add(res.Inode.Value)) continue; // жёсткая ссылка NTFS

                if (!byPartial.TryGetValue(res.HashHex, out var bucket))
                    byPartial[res.HashHex] = bucket = new List<(string, DateTime)>(2);
                bucket.Add((grp.Paths[i], res.ModUtc));
            }
            cursor += count;

            foreach (var (hashHex, bucket) in byPartial)
            {
                if (bucket.Count < 2) continue;
                if (alreadyFull)
                    groups.Add(BuildGroup(hashHex, grp.Size, bucket));
                else
                    stage3Buckets.Add(new Stage3Bucket(grp.Size, bucket));
            }
        }

        // Этап 3: параллельный полный SHA-256 только для выживших кандидатов > 256 КБ
        if (stage3Buckets.Count > 0)
        {
            var stage3Items = new List<Stage3WorkItem>();
            for (int b = 0; b < stage3Buckets.Count; b++)
            {
                var bucket = stage3Buckets[b];
                for (int i = 0; i < bucket.Files.Count; i++)
                    stage3Items.Add(new Stage3WorkItem(b, i, bucket.Files[i].Path, bucket.Size));
            }

            // Самые крупные файлы запускаем первыми, чтобы потоки не простаивали в хвосте
            var order = Enumerable.Range(0, stage3Items.Count)
                .OrderByDescending(i => stage3Items[i].Size)
                .ToArray();

            int fullTotal = stage3Items.Count;
            var stage3Hashes = new string?[fullTotal];
            int fullDone = 0;
            lastProgressTick = 0;

            progress?.Report(new DupScanProgress("dup_st_hash", 0, fullTotal, ""));

            // На SSD читаем в 2–4 потока (насыщаем диск и CPU), на HDD и съёмных/неизвестных — строго в 1 поток
            int stage3Workers = driveKind == DriveSpeedKind.Ssd
                ? Math.Clamp(Environment.ProcessorCount / 2, 2, 4)
                : 1;

            Parallel.For(0, order.Length,
                new ParallelOptions { MaxDegreeOfParallelism = stage3Workers, CancellationToken = ct },
                () => (Buf: new byte[FullBufferBytes], Sha: IncrementalHash.CreateHash(HashAlgorithmName.SHA256)),
                (ordIdx, _, tls) =>
                {
                    int itemIdx = order[ordIdx];
                    var item = stage3Items[itemIdx];
                    stage3Hashes[itemIdx] = TryFullSha256(item.Path, tls.Buf, tls.Sha, ct);

                    int done = Interlocked.Increment(ref fullDone);
                    if (done == fullTotal || ShouldReport(ref lastProgressTick))
                        progress?.Report(new DupScanProgress("dup_st_hash", done, fullTotal, Path.GetFileName(item.Path)));
                    return tls;
                },
                tls => tls.Sha.Dispose());

            int s3Cursor = 0;
            for (int b = 0; b < stage3Buckets.Count; b++)
            {
                var bucket = stage3Buckets[b];
                var byFull = new Dictionary<string, List<(string Path, DateTime ModUtc)>>(StringComparer.Ordinal);
                for (int i = 0; i < bucket.Files.Count; i++)
                {
                    string? hex = stage3Hashes[s3Cursor + i];
                    if (hex is null) continue;
                    if (!byFull.TryGetValue(hex, out var exact))
                        byFull[hex] = exact = new List<(string, DateTime)>(2);
                    exact.Add(bucket.Files[i]);
                }
                s3Cursor += bucket.Files.Count;

                foreach (var (fullHex, exact) in byFull)
                    if (exact.Count >= 2)
                        groups.Add(BuildGroup(fullHex, bucket.Size, exact));
            }
        }

        groups.Sort((a, b) => b.WastedBytes.CompareTo(a.WastedBytes));

        int totalGroups = groups.Count;
        int totalExtras = groups.Sum(g => g.Files.Count - 1);
        long totalWasted = groups.Sum(g => g.WastedBytes);
        if (groups.Count > MaxGroupsReturned)
            groups = groups.GetRange(0, MaxGroupsReturned);

        sw.Stop();
        return new DuplicateScanResult(groups, scanned, totalGroups, totalExtras, totalWasted, sw.Elapsed);
    }

    private static (List<SizeGroup> Candidates, int Scanned) CollectSizeCandidates(
        string rootPath,
        long minSize,
        IProgress<DupScanProgress>? progress,
        CancellationToken ct)
    {
        string fullRoot;
        try { fullRoot = Path.GetFullPath(rootPath).TrimEnd('\\'); }
        catch { return (new List<SizeGroup>(), 0); }

        // Для целого NTFS-диска читаем оглавление MFT напрямую (секунда вместо десятков секунд обхода папок)
        if (fullRoot.Length == 2 && fullRoot[1] == ':')
        {
            char drive = char.ToUpperInvariant(fullRoot[0]);
            if (NtfsMftReader.IsNtfs(drive))
            {
                Dictionary<long, NtfsMftReader.Rec>? table = null;
                try { table = NtfsMftReader.ReadTable(drive, ct); }
                catch (OperationCanceledException) { throw; }
                catch { }

                if (table is { Count: > 0 })
                    return CollectFromMft(drive, table, minSize, progress, ct);
            }
        }

        return CollectFromWalk(fullRoot, minSize, progress, ct);
    }

    private static (List<SizeGroup> Candidates, int Scanned) CollectFromMft(
        char drive,
        Dictionary<long, NtfsMftReader.Rec> table,
        long minSize,
        IProgress<DupScanProgress>? progress,
        CancellationToken ct)
    {
        var skipDirCache = new Dictionary<long, bool> { [5] = false };

        bool IsSkippedDir(long dirIdx, int depth)
        {
            if (dirIdx == 5) return false;
            if (depth > 512) return true;
            if (skipDirCache.TryGetValue(dirIdx, out bool cached)) return cached;

            skipDirCache[dirIdx] = true; // защита от циклов
            if (!table.TryGetValue(dirIdx, out var r) || !r.InUse || r.Name is null)
                return true;

            bool skip = false;
            if (r.Name.StartsWith('$'))
            {
                skip = true;
            }
            else if (r.Parent == 5 && SkipRootDirNames.Contains(r.Name))
            {
                skip = true;
            }
            else if (r.Name.Equals("Packages", StringComparison.OrdinalIgnoreCase) && HasParentChain(table, r.Parent, "Local", "AppData"))
            {
                skip = true;
            }
            else if (r.Name.Equals("Windows", StringComparison.OrdinalIgnoreCase) && HasParentChain(table, r.Parent, "Microsoft", "Local", "AppData"))
            {
                skip = true;
            }
            else
            {
                skip = IsSkippedDir(r.Parent, depth + 1);
            }

            skipDirCache[dirIdx] = skip;
            return skip;
        }

        // Первый проход по MFT: группируем только индексы записей (без выделения строк-путей для уникальных размеров)
        var bySizeIdx = new Dictionary<long, List<long>>();
        int scanned = 0;

        foreach (var kv in table)
        {
            var r = kv.Value;
            if (!r.InUse || r.IsDir || r.Size < minSize || r.Name is null) continue;
            if (r.Name.StartsWith('$')) continue;
            if (IsSkippedDir(r.Parent, 0)) continue;

            scanned++;
            if ((scanned & 0x3FFF) == 0)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(new DupScanProgress("dup_st_walk", scanned, 0, ""));
            }

            if (!bySizeIdx.TryGetValue(r.Size, out var list))
                bySizeIdx[r.Size] = list = new List<long>(2);
            list.Add(kv.Key);
        }

        progress?.Report(new DupScanProgress("dup_st_walk", scanned, 0, ""));

        // Второй проход: строим полные пути ТОЛЬКО для размеров, где ≥ 2 файлов
        var pathCache = new Dictionary<long, string?>();
        string root = drive + ":";

        string? PathOf(long idx, int depth)
        {
            if (idx == 5) return root;
            if (depth > 512) return null;
            if (pathCache.TryGetValue(idx, out var c)) return c;
            pathCache[idx] = null;
            if (!table.TryGetValue(idx, out var r) || r.Name is null) return null;
            var parent = PathOf(r.Parent, depth + 1);
            if (parent is null) return null;
            var p = parent + "\\" + r.Name;
            pathCache[idx] = p;
            return p;
        }

        var result = new List<SizeGroup>();
        foreach (var (size, indices) in bySizeIdx)
        {
            if (indices.Count < 2) continue;
            var paths = new List<string>(indices.Count);
            foreach (long idx in indices)
            {
                var r = table[idx];
                var folder = PathOf(r.Parent, 0);
                if (folder is null || r.Name is null) continue;
                paths.Add(folder + "\\" + r.Name);
            }
            if (paths.Count >= 2)
                result.Add(new SizeGroup(size, paths));
        }

        result.Sort((a, b) => (b.Size * (b.Paths.Count - 1)).CompareTo(a.Size * (a.Paths.Count - 1)));
        return (result, scanned);
    }

    private static bool HasParentChain(Dictionary<long, NtfsMftReader.Rec> table, long parentIdx, params string[] names)
    {
        long cur = parentIdx;
        for (int i = 0; i < names.Length; i++)
        {
            if (!table.TryGetValue(cur, out var r) || r.Name is null) return false;
            if (!r.Name.Equals(names[i], StringComparison.OrdinalIgnoreCase)) return false;
            cur = r.Parent;
        }
        return true;
    }

    private static (List<SizeGroup> Candidates, int Scanned) CollectFromWalk(
        string fullRoot,
        long minSize,
        IProgress<DupScanProgress>? progress,
        CancellationToken ct)
    {
        if (!Directory.Exists(fullRoot + "\\"))
            return (new List<SizeGroup>(), 0);

        bool scanningDriveRoot = Path.GetPathRoot(fullRoot)?.TrimEnd('\\')
            .Equals(fullRoot, StringComparison.OrdinalIgnoreCase) == true;

        var bySize = new Dictionary<long, List<string>>();
        int scanned = 0;
        var stack = new Stack<string>();
        stack.Push(fullRoot + "\\");

        var enumOpts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = SkipFileAttrs,
            RecurseSubdirectories = false
        };

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string dir = stack.Pop();

            try
            {
                var enumerable = new FileSystemEnumerable<(string FullPath, string Name, long Length, bool IsDir)>(
                    dir,
                    (ref FileSystemEntry e) => (e.ToFullPath(), e.FileName.ToString(), e.Length, e.IsDirectory),
                    enumOpts)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) =>
                        e.IsDirectory || e.Length >= minSize
                };

                foreach (var entry in enumerable)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.IsDir)
                    {
                        if (ShouldSkipDirectory(entry.FullPath, entry.Name, scanningDriveRoot)) continue;
                        stack.Push(entry.FullPath);
                    }
                    else
                    {
                        scanned++;
                        if ((scanned & 0x7FF) == 0)
                            progress?.Report(new DupScanProgress("dup_st_walk", scanned, 0, entry.FullPath));

                        if (!bySize.TryGetValue(entry.Length, out var list))
                            bySize[entry.Length] = list = new List<string>(2);
                        list.Add(entry.FullPath);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        var candidates = new List<SizeGroup>();
        foreach (var (size, paths) in bySize)
            if (paths.Count >= 2)
                candidates.Add(new SizeGroup(size, paths));

        candidates.Sort((a, b) => (b.Size * (b.Paths.Count - 1)).CompareTo(a.Size * (a.Paths.Count - 1)));
        return (candidates, scanned);
    }

    private static bool ShouldSkipDirectory(string fullPath, string name, bool scanningDriveRoot)
    {
        if (name.StartsWith('$')) return true;

        if (fullPath.Contains(@"\AppData\Local\Packages", StringComparison.OrdinalIgnoreCase)) return true;
        if (fullPath.Contains(@"\AppData\Local\Microsoft\Windows", StringComparison.OrdinalIgnoreCase)) return true;

        if (scanningDriveRoot)
        {
            if (SkipRootDirNames.Contains(name)) return true;
        }
        else if (RecycleBin.IsProtected(fullPath))
        {
            return true;
        }
        return false;
    }

    private static Stage2Outcome ComputeStage2(string path, long expectedSize, byte[] buf, IncrementalHash sha)
    {
        Span<byte> digest = stackalloc byte[32];
        try
        {
            // Проверяем атрибуты ДО открытия файла, чтобы не вызывать скачивание заглушек OneDrive и не идти по ссылкам
            FileAttributes attr = File.GetAttributes(path);
            if ((attr & (SkipFileAttrs | FileAttributes.Directory)) != 0)
                return default;

            bool fullDirect = expectedSize <= DirectFullThreshold;
            int streamBuf = fullDirect ? Math.Max(4096, (int)expectedSize) : SampleChunk;
            var opts = fullDirect ? FileOptions.SequentialScan : FileOptions.None;

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, streamBuf, opts);

            (uint Vol, uint Hi, uint Lo)? inode = null;
            DateTime modUtc;
            if (GetFileInformationByHandle(fs.SafeFileHandle, out var info))
            {
                long actualSize = ((long)info.FileSizeHigh << 32) | info.FileSizeLow;
                if (actualSize != expectedSize) return default; // файл изменился во время сканирования
                inode = (info.VolumeSerialNumber, info.FileIndexHigh, info.FileIndexLow);
                long ft = ((long)info.LastWriteTimeHigh << 32) | info.LastWriteTimeLow;
                modUtc = DateTime.FromFileTimeUtc(ft);
            }
            else
            {
                if (fs.Length != expectedSize) return default;
                modUtc = File.GetLastWriteTimeUtc(path);
            }

            if (fullDirect)
            {
                int r = ReadExact(fs, buf, (int)expectedSize);
                if (r != expectedSize) return default;
                sha.AppendData(buf, 0, r);
            }
            else
            {
                // 3 точки по 16 КБ: начало, середина, конец
                int r1 = ReadExact(fs, buf, SampleChunk);
                if (r1 <= 0) return default;
                sha.AppendData(buf, 0, r1);

                long midPos = (expectedSize / 2) - (SampleChunk / 2);
                fs.Seek(midPos, SeekOrigin.Begin);
                int r2 = ReadExact(fs, buf, SampleChunk);
                if (r2 > 0) sha.AppendData(buf, 0, r2);

                long tailPos = expectedSize - SampleChunk;
                fs.Seek(tailPos, SeekOrigin.Begin);
                int r3 = ReadExact(fs, buf, SampleChunk);
                if (r3 > 0) sha.AppendData(buf, 0, r3);
            }

            sha.GetHashAndReset(digest);
            return new Stage2Outcome(true, Convert.ToHexString(digest), inode, modUtc);
        }
        catch
        {
            try { sha.TryGetHashAndReset(digest, out _); } catch { }
            return default;
        }
    }

    private static string? TryFullSha256(string path, byte[] buf, IncrementalHash sha, CancellationToken ct)
    {
        Span<byte> digest = stackalloc byte[32];
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                FullBufferBytes, FileOptions.SequentialScan);

            int n;
            while ((n = fs.Read(buf, 0, buf.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha.AppendData(buf, 0, n);
            }

            sha.GetHashAndReset(digest);
            return Convert.ToHexString(digest);
        }
        catch (OperationCanceledException)
        {
            try { sha.TryGetHashAndReset(digest, out _); } catch { }
            throw;
        }
        catch
        {
            try { sha.TryGetHashAndReset(digest, out _); } catch { }
            return null;
        }
    }

    private static DuplicateGroup BuildGroup(string hashHex, long size, List<(string Path, DateTime ModUtc)> raw)
    {
        // Оригинал = самый ранний по дате; при равной дате - с более коротким путём/именем
        var ordered = raw
            .OrderBy(x => x.ModUtc)
            .ThenBy(x => x.Path.Length)
            .ThenBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var items = new List<DuplicateFileItem>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            string p = ordered[i].Path;
            items.Add(new DuplicateFileItem(
                p,
                Path.GetFileName(p),
                Path.GetDirectoryName(p) ?? "",
                size,
                ordered[i].ModUtc,
                IsOriginal: i == 0));
        }
        return new DuplicateGroup(hashHex, size, items);
    }

    private static bool ShouldReport(ref long lastTick)
    {
        long now = Environment.TickCount64;
        long prev = Volatile.Read(ref lastTick);
        if (now - prev < 60) return false;
        return Interlocked.CompareExchange(ref lastTick, now, prev) == prev;
    }

    private static int ReadExact(FileStream fs, byte[] buf, int count)
    {
        int total = 0;
        while (total < count)
        {
            int n = fs.Read(buf, total, count - total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    /// <summary>Автоматическое определение SSD/HDD через Win32 IOCTL_STORAGE_QUERY_PROPERTY (&lt; 1 мс, без WMI).</summary>
    private static DriveSpeedKind DetectDriveKind(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal)) return DriveSpeedKind.Hdd; // сетевой диск
            if (full.Length < 2 || full[1] != ':') return DriveSpeedKind.Unknown;

            char drive = char.ToUpperInvariant(full[0]);
            var dt = new DriveInfo(drive + ":\\").DriveType;
            if (dt is DriveType.Network or DriveType.CDRom) return DriveSpeedKind.Hdd;

            using var h = CreateFile($@"\\.\{drive}:", 0, 3 /* FILE_SHARE_READ | FILE_SHARE_WRITE */,
                IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
            if (h.IsInvalid) return DriveSpeedKind.Unknown;

            var query = new byte[12];
            BitConverter.GetBytes(7u).CopyTo(query, 0); // StorageDeviceSeekPenaltyProperty = 7
            var desc = new byte[12];

            if (DeviceIoControl(h, 0x002D1400 /* IOCTL_STORAGE_QUERY_PROPERTY */,
                query, (uint)query.Length, desc, (uint)desc.Length, out uint ret, IntPtr.Zero) && ret >= 9)
            {
                return desc[8] == 0 ? DriveSpeedKind.Ssd : DriveSpeedKind.Hdd;
            }
        }
        catch { }
        return DriveSpeedKind.Unknown;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint FileAttributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle hFile, out BY_HANDLE_FILE_INFORMATION lpFileInformation);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share,
        IntPtr sec, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code,
        byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint returned, IntPtr ov);
}

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NakClean.Services;

public sealed record DiskBenchProgress(string StageKey, double Percent);

public sealed record DiskBenchResult(
    string DriveLetter,
    int FileSizeMb,
    double SeqReadMbS,
    double SeqWriteMbS,
    double Rnd4kReadMbS,
    double Rnd4kWriteMbS,
    string VerdictKey,
    string VerdictKind); // "green" | "gold" | "red"

/// <summary>
/// Честный тест скорости диска в обход кэша ОЗУ Windows (FILE_FLAG_NO_BUFFERING | FILE_FLAG_WRITE_THROUGH).
/// Пишет случайные (несжимаемые) данные во временный файл 256 МБ и гарантированно удаляет его после теста.
/// </summary>
public static class DiskBenchmarkService
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_NONE = 0;
    private const uint CREATE_ALWAYS = 2;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_HIDDEN = 0x00000002;
    private const uint FILE_ATTRIBUTE_TEMPORARY = 0x00000100;
    private const uint FILE_FLAG_WRITE_THROUGH = 0x80000000;
    private const uint FILE_FLAG_NO_BUFFERING = 0x20000000;
    private const uint FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;
    private const uint FILE_FLAG_RANDOM_ACCESS = 0x10000000;

    private const int SeqBlock = 1024 * 1024;  // 1 МБ
    private const int RndBlock = 4096;         // 4 КБ (выравнено по сектору 4K)
    private const int SectorAlign = 4096;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share,
        IntPtr sec, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(SafeFileHandle h, IntPtr buf, uint toWrite, out uint written, IntPtr ov);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle h, IntPtr buf, uint toRead, out uint read, IntPtr ov);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFilePointerEx(SafeFileHandle h, long distance, out long newPtr, uint method);

    public static string? PickWritableDrive(string lettersText)
    {
        if (string.IsNullOrWhiteSpace(lettersText)) return null;
        foreach (string token in lettersText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length >= 2 && token[1] == ':' && char.IsLetter(token[0]))
            {
                string root = char.ToUpperInvariant(token[0]) + ":\\";
                try
                {
                    var di = new DriveInfo(root);
                    if (di.IsReady) return char.ToUpperInvariant(token[0]) + ":";
                }
                catch { }
            }
        }
        return null;
    }

    public static DiskBenchResult Run(
        string driveLetter,
        string mediaType,
        string busType,
        IProgress<DiskBenchProgress>? progress = null,
        CancellationToken ct = default)
    {
        string root = driveLetter.TrimEnd('\\') + "\\";
        var di = new DriveInfo(root);
        if (!di.IsReady)
            throw new IOException(Loc.I["db_err_notready"]);

        long free = di.AvailableFreeSpace;
        if (free < 512L * 1024 * 1024)
            throw new IOException(Loc.I["db_err_nospace"]);

        int totalMb = free >= 2L * 1024 * 1024 * 1024 ? 256 : 128;
        long totalBytes = (long)totalMb * 1024L * 1024L;
        string targetDir = root;
        try
        {
            string sysTemp = Path.GetTempPath();
            if (sysTemp.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(sysTemp))
                targetDir = sysTemp;
        }
        catch { }
        string tempPath = Path.Combine(targetDir, $"NakClean_bench_{Environment.ProcessId}.tmp");

        IntPtr rawMem = Marshal.AllocHGlobal(SeqBlock + SectorAlign);
        IntPtr alignedBuf = new IntPtr((rawMem.ToInt64() + (SectorAlign - 1)) & ~(long)(SectorAlign - 1));
        try
        {
            // Заполняем буфер несжимаемыми случайными данными (чтобы контроллер SSD не «сжульничал» сжатием нулей)
            var seed = new byte[SeqBlock];
            new Random(42).NextBytes(seed);
            Marshal.Copy(seed, 0, alignedBuf, SeqBlock);

            // ===== 1. Последовательная запись (NO_BUFFERING | WRITE_THROUGH) =====
            progress?.Report(new DiskBenchProgress("db_st_seqw", 2));
            double seqWriteMbS;
            using (var h = CreateFile(tempPath, GENERIC_WRITE, FILE_SHARE_NONE, IntPtr.Zero, CREATE_ALWAYS,
                FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_NO_BUFFERING | FILE_FLAG_WRITE_THROUGH, IntPtr.Zero))
            {
                if (h.IsInvalid)
                    throw new IOException(Loc.I["db_err_access"]);

                var sw = Stopwatch.StartNew();
                long done = 0;
                while (done < totalBytes)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!WriteFile(h, alignedBuf, SeqBlock, out uint written, IntPtr.Zero) || written != SeqBlock)
                        throw new IOException(Loc.I["db_err_io"]);
                    done += written;
                    if ((done & ((8L * 1024 * 1024) - 1)) == 0)
                        progress?.Report(new DiskBenchProgress("db_st_seqw", 30.0 * done / totalBytes));
                }
                sw.Stop();
                seqWriteMbS = (totalBytes / (1024.0 * 1024.0)) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            }

            // ===== 2. Последовательное чтение (NO_BUFFERING) =====
            progress?.Report(new DiskBenchProgress("db_st_seqr", 32));
            double seqReadMbS;
            using (var h = CreateFile(tempPath, GENERIC_READ, FILE_SHARE_NONE, IntPtr.Zero, OPEN_EXISTING,
                FILE_FLAG_NO_BUFFERING | FILE_FLAG_SEQUENTIAL_SCAN, IntPtr.Zero))
            {
                if (h.IsInvalid)
                    throw new IOException(Loc.I["db_err_access"]);

                var sw = Stopwatch.StartNew();
                long done = 0;
                while (done < totalBytes)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!ReadFile(h, alignedBuf, SeqBlock, out uint read, IntPtr.Zero) || read == 0)
                        break;
                    done += read;
                    if ((done & ((8L * 1024 * 1024) - 1)) == 0)
                        progress?.Report(new DiskBenchProgress("db_st_seqr", 30.0 + 30.0 * done / totalBytes));
                }
                sw.Stop();
                seqReadMbS = (done / (1024.0 * 1024.0)) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            }

            long total4kBlocks = totalBytes / RndBlock;

            // ===== 3. Случайное чтение 4K (1.5 секунды) =====
            progress?.Report(new DiskBenchProgress("db_st_4kr", 62));
            double rnd4kReadMbS;
            using (var h = CreateFile(tempPath, GENERIC_READ, FILE_SHARE_NONE, IntPtr.Zero, OPEN_EXISTING,
                FILE_FLAG_NO_BUFFERING | FILE_FLAG_RANDOM_ACCESS, IntPtr.Zero))
            {
                if (h.IsInvalid)
                    throw new IOException(Loc.I["db_err_access"]);

                var rng = new Random(1337);
                var sw = Stopwatch.StartNew();
                long done = 0;
                int ops = 0;
                const double targetSec = 1.5;
                while (sw.Elapsed.TotalSeconds < targetSec)
                {
                    if ((++ops & 0x3F) == 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        progress?.Report(new DiskBenchProgress("db_st_4kr", 60.0 + 20.0 * Math.Min(1.0, sw.Elapsed.TotalSeconds / targetSec)));
                    }
                    long off = rng.NextInt64(0, total4kBlocks) * RndBlock;
                    if (!SetFilePointerEx(h, off, out _, 0)) break;
                    if (!ReadFile(h, alignedBuf, RndBlock, out uint read, IntPtr.Zero) || read != RndBlock) break;
                    done += read;
                }
                sw.Stop();
                rnd4kReadMbS = (done / (1024.0 * 1024.0)) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            }

            // ===== 4. Случайная запись 4K (1.5 секунды) =====
            progress?.Report(new DiskBenchProgress("db_st_4kw", 82));
            double rnd4kWriteMbS;
            using (var h = CreateFile(tempPath, GENERIC_WRITE, FILE_SHARE_NONE, IntPtr.Zero, OPEN_EXISTING,
                FILE_FLAG_NO_BUFFERING | FILE_FLAG_WRITE_THROUGH | FILE_FLAG_RANDOM_ACCESS, IntPtr.Zero))
            {
                if (h.IsInvalid)
                    throw new IOException(Loc.I["db_err_access"]);

                var rng = new Random(2026);
                var sw = Stopwatch.StartNew();
                long done = 0;
                int ops = 0;
                const double targetSec = 1.5;
                while (sw.Elapsed.TotalSeconds < targetSec)
                {
                    if ((++ops & 0x3F) == 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        progress?.Report(new DiskBenchProgress("db_st_4kw", 80.0 + 20.0 * Math.Min(1.0, sw.Elapsed.TotalSeconds / targetSec)));
                    }
                    long off = rng.NextInt64(0, total4kBlocks) * RndBlock;
                    if (!SetFilePointerEx(h, off, out _, 0)) break;
                    if (!WriteFile(h, alignedBuf, RndBlock, out uint written, IntPtr.Zero) || written != RndBlock) break;
                    done += written;
                }
                sw.Stop();
                rnd4kWriteMbS = (done / (1024.0 * 1024.0)) / Math.Max(0.001, sw.Elapsed.TotalSeconds);
            }

            progress?.Report(new DiskBenchProgress("db_st_done", 100));
            var (vKey, vKind) = EvaluateVerdict(seqReadMbS, mediaType, busType);
            return new DiskBenchResult(driveLetter, totalMb, seqReadMbS, seqWriteMbS, rnd4kReadMbS, rnd4kWriteMbS, vKey, vKind);
        }
        finally
        {
            Marshal.FreeHGlobal(rawMem);
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    private static (string Key, string Kind) EvaluateVerdict(double seqRead, string mediaType, string busType)
    {
        bool isNvme = busType.Contains("NVMe", StringComparison.OrdinalIgnoreCase);
        bool isHdd = mediaType.Equals("HDD", StringComparison.OrdinalIgnoreCase);
        bool isUsb = busType.Equals("USB", StringComparison.OrdinalIgnoreCase);

        if (isNvme)
        {
            if (seqRead >= 2600) return ("db_v_nvme_fast", "green");
            if (seqRead >= 1100) return ("db_v_nvme_ok", "green");
            if (seqRead >= 500) return ("db_v_nvme_mid", "gold");
            return ("db_v_nvme_low", "red");
        }
        if (isHdd)
        {
            if (seqRead >= 120) return ("db_v_hdd_fast", "green");
            if (seqRead >= 70) return ("db_v_hdd_ok", "green");
            return ("db_v_hdd_low", "gold");
        }
        if (isUsb)
        {
            if (seqRead >= 250) return ("db_v_usb_fast", "green");
            if (seqRead >= 60) return ("db_v_usb_ok", "green");
            return ("db_v_usb_low", "gold");
        }
        // SATA SSD и остальные SSD
        if (seqRead >= 420) return ("db_v_sata_fast", "green");
        if (seqRead >= 250) return ("db_v_sata_ok", "green");
        return ("db_v_sata_low", "gold");
    }
}

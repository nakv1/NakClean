using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace NakClean.Services;

public enum ShredResult
{
    Success,
    Protected,
    NotRegularFile,
    InUseOrDenied,
    Failed
}

/// <summary>
/// Безопасное безвозвратное уничтожение отдельного файла:
/// 2 прохода перезаписи (криптографически случайные байты + нули с WriteThrough),
/// обрезка до 0 байт, переименование в случайное имя для затирания записи MFT и удаление.
/// Защищено от системных путей, папок, символических ссылок и облачных заглушек OneDrive.
/// </summary>
public static class FileShredderService
{
    private const int ChunkBytes = 1024 * 1024;
    private const FileAttributes CloudRecallAttr = (FileAttributes)0x00400000;
    private const FileAttributes UnsafeAttrs = FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline | CloudRecallAttr;

    public static ShredResult ShredFile(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path)) return ShredResult.NotRegularFile;
        if (RecycleBin.IsProtected(path)) return ShredResult.Protected;
        if (Directory.Exists(path) || !File.Exists(path)) return ShredResult.NotRegularFile;

        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & UnsafeAttrs) != 0) return ShredResult.NotRegularFile;

            // Снимаем ReadOnly/Hidden/System, чтобы открыть на запись
            if ((attrs & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0)
                File.SetAttributes(path, FileAttributes.Normal);

            long length;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None, ChunkBytes, FileOptions.WriteThrough))
            {
                length = fs.Length;
                if (length > 0)
                {
                    var buf = new byte[(int)Math.Min(ChunkBytes, length)];

                    // Проход 1: криптографически случайные данные
                    fs.Seek(0, SeekOrigin.Begin);
                    long rem = length;
                    while (rem > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        int chunk = (int)Math.Min(buf.Length, rem);
                        RandomNumberGenerator.Fill(buf.AsSpan(0, chunk));
                        fs.Write(buf, 0, chunk);
                        rem -= chunk;
                    }
                    fs.Flush(flushToDisk: true);

                    // Проход 2: нули
                    Array.Clear(buf, 0, buf.Length);
                    fs.Seek(0, SeekOrigin.Begin);
                    rem = length;
                    while (rem > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        int chunk = (int)Math.Min(buf.Length, rem);
                        fs.Write(buf, 0, chunk);
                        rem -= chunk;
                    }
                    fs.Flush(flushToDisk: true);
                }

                fs.SetLength(0);
                fs.Flush(flushToDisk: true);
            }

            // Переименовываем перед удалением, чтобы затереть исходное имя в таблице MFT
            string toDelete = path;
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    string scrubbed = Path.Combine(dir, Guid.NewGuid().ToString("N")[..16] + ".tmp");
                    if (!File.Exists(scrubbed))
                    {
                        File.Move(path, scrubbed);
                        toDelete = scrubbed;
                    }
                }
            }
            catch { }

            File.Delete(toDelete);
            return ShredResult.Success;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            return ShredResult.InUseOrDenied;
        }
        catch (IOException)
        {
            return ShredResult.InUseOrDenied;
        }
        catch
        {
            return ShredResult.Failed;
        }
    }

    /// <summary>Определяет, находится ли файл на SSD (для честного предупреждения про контроллер/TRIM).</summary>
    public static bool IsOnSsd(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            if (full.Length < 2 || full[1] != ':') return false;
            char drive = char.ToUpperInvariant(full[0]);
            using var h = CreateFile($@"\\.\{drive}:", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) return false;

            var query = new byte[12];
            BitConverter.GetBytes(7u).CopyTo(query, 0); // StorageDeviceSeekPenaltyProperty
            var desc = new byte[12];
            if (DeviceIoControl(h, 0x002D1400, query, 12, desc, 12, out uint ret, IntPtr.Zero) && ret >= 9)
                return desc[8] == 0;
        }
        catch { }
        return false;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share,
        IntPtr sec, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code,
        byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint returned, IntPtr ov);
}

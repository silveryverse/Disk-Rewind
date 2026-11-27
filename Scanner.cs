using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DiskRewind;

internal readonly record struct FileKey(long Id, long Created);
internal readonly record struct FileEntry(int Directory, string Name, long Bytes);
internal sealed record Snapshot(DateTimeOffset Time, long FreeBytes, int Unreadable,
    List<string> Directories, Dictionary<FileKey, FileEntry> Files)
{
    public string PathOf(FileEntry entry) => Path.Combine(Directories[entry.Directory], entry.Name);
}

internal static class Scanner
{
    private const int BufferSize = 64 * 1024;
    private const int FileIdBothDirectoryInfo = 10;
    private const int NoMoreFiles = 18;

    // Layout of FILE_ID_BOTH_DIR_INFO up to its variable-length UTF-16 name.
    [StructLayout(LayoutKind.Explicit)]
    private struct DirectoryEntry
    {
        [FieldOffset(0)] public int Next;
        [FieldOffset(8)] public long Created;
        [FieldOffset(48)] public long AllocationSize;
        [FieldOffset(56)] public FileAttributes Attributes;
        [FieldOffset(60)] public int NameBytes;
        [FieldOffset(96)] public long Id;
    }

    public static unsafe Snapshot Scan(string root, string excludedDirectory)
    {
        var drive = new DriveInfo(Path.GetPathRoot(root)!);
        if (!string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Disk Rewind currently scans NTFS drives.");

        var directories = new List<string> { root };
        var files = new Dictionary<FileKey, FileEntry>();
        int unreadable = 0;
        byte* buffer = (byte*)NativeMemory.Alloc(BufferSize);
        try
        {
            for (int directory = 0; directory < directories.Count; directory++)
            {
                string path = directories[directory];
                // FILE_LIST_DIRECTORY, all share modes, OPEN_EXISTING,
                // BACKUP_SEMANTICS | OPEN_REPARSE_POINT.
                using var handle = CreateFile(@"\\?\" + path, 1, 7, IntPtr.Zero, 3,
                    0x02200000, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    if (directory == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                    unreadable++;
                    continue;
                }

                while (GetFileInformationByHandleEx(handle, FileIdBothDirectoryInfo, buffer, BufferSize))
                {
                    for (byte* address = buffer; ; )
                    {
                        var entry = (DirectoryEntry*)address;
                        var name = new ReadOnlySpan<char>(address + 104, entry->NameBytes / 2);
                        if ((entry->Attributes & FileAttributes.ReparsePoint) == 0 &&
                            !name.SequenceEqual(".") && !name.SequenceEqual(".."))
                        {
                            if ((entry->Attributes & FileAttributes.Directory) != 0)
                            {
                                string child = Path.Combine(path, name.ToString());
                                if (!string.Equals(child, excludedDirectory, StringComparison.OrdinalIgnoreCase))
                                    directories.Add(child);
                            }
                            else if (entry->AllocationSize > 0)
                            {
                                var key = new FileKey(entry->Id, entry->Created);
                                // Keep one path per hard-linked file, with a stable representative.
                                if (!files.TryGetValue(key, out var existing) ||
                                    CompareLocation(path, name, directories[existing.Directory], existing.Name) < 0)
                                    files[key] = new FileEntry(directory, name.ToString(), entry->AllocationSize);
                            }
                        }
                        if (entry->Next == 0) break;
                        address += entry->Next;
                    }
                }

                int error = Marshal.GetLastWin32Error();
                if (error == NoMoreFiles) continue;
                if (directory == 0) throw new Win32Exception(error);
                unreadable++;
            }
        }
        finally
        {
            NativeMemory.Free(buffer);
        }

        return new Snapshot(DateTimeOffset.UtcNow, drive.TotalFreeSpace, unreadable, directories, files);
    }

    private static int CompareLocation(string leftDirectory, ReadOnlySpan<char> leftName,
        string rightDirectory, string rightName)
    {
        int comparison = string.CompareOrdinal(leftDirectory, rightDirectory);
        return comparison != 0 ? comparison : leftName.SequenceCompareTo(rightName);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool GetFileInformationByHandleEx(SafeFileHandle handle,
        int informationClass, byte* buffer, uint size);
}

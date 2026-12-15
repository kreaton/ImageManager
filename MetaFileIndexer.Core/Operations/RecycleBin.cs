using System.Runtime.InteropServices;

namespace MetaFileIndexer.Core;

/// <summary>Deletes files the way Explorer does, so they can be restored from the Recycle Bin.</summary>
public static class RecycleBin
{
    /// <summary>Sends files to the Recycle Bin, in batches. Returns the ones that are gone afterwards, and why the others aren't.</summary>
    public static (List<string> Deleted, List<(string Path, string Error)> Failed) Send(IReadOnlyList<string> paths)
    {
        var deleted = new List<string>();
        var failed = new List<(string, string)>();
        foreach (var batch in paths.Chunk(200))
        {
            var operation = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                // A list of names, ended by an empty one.
                pFrom = string.Join('\0', batch.Select(Path.GetFullPath)) + "\0\0",
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
            };
            var result = SHFileOperation(ref operation);
            foreach (var path in batch)
            {
                if (!File.Exists(path))
                    deleted.Add(path);
                else
                    failed.Add((path, result != 0 ? $"could not move it to the Recycle Bin (error 0x{result:X})"
                        : operation.fAnyOperationsAborted ? "cancelled" : "still there after moving it to the Recycle Bin"));
            }
        }
        return (deleted, failed);
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004, FOF_NOCONFIRMATION = 0x0010, FOF_ALLOWUNDO = 0x0040,
        FOF_NOERRORUI = 0x0400, FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT operation);
}

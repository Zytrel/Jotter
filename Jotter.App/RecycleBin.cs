using System.IO;
using System.Runtime.InteropServices;
using Jotter.Core;

namespace Jotter.App;

/// <summary>Moves files to the Windows Recycle Bin.</summary>
public sealed class RecycleBin : ITrash
{
    const uint Delete_ = 3;   // FO_DELETE
    const int Cancelled = 1223;   // ERROR_CANCELLED
    const ushort Silent = 0x4, NoConfirmation = 0x10, AllowUndo = 0x40, NoErrorUi = 0x400, WantNukeWarning = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileOperation
    {
        public IntPtr Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperationW(ref FileOperation operation);

    /// <summary>
    /// Moves the file to the Recycle Bin. Where Windows has none (some network drives), it asks before deleting for good
    /// instead of doing so silently; a "No" there is a <see cref="RemovalDeclinedException"/>.
    /// </summary>
    public void Remove(string path)
    {
        var op = new FileOperation
        {
            Function = Delete_,
            From = Path.GetFullPath(path) + "\0",   // the list of files ends with a double null
            Flags = Silent | NoConfirmation | AllowUndo | NoErrorUi | WantNukeWarning,
        };
        var result = SHFileOperationW(ref op);
        if (File.Exists(path) && (result == Cancelled || result == 0 && op.Aborted) && !InUse(path))
            throw new RemovalDeclinedException($"{Path.GetFileName(path)} was kept.");
        if (result != 0 || op.Aborted || File.Exists(path))
            throw new IOException($"{Path.GetFileName(path)} could not be moved to the Recycle Bin (error {result}). Is it open in another program?");
    }

    /// <summary>An open file can end the operation the same way as a "No" from the user.</summary>
    static bool InUse(string path)
    {
        try { using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None); return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }
}

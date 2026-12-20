namespace Jotter.Core;

/// <summary>Detects folders that are probably managed by Google Drive for desktop (the stream/mirror folder), which would make two syncs fight over the same files.</summary>
public static class DriveMirror
{
    static readonly string[] Names = ["Google Drive", "GoogleDrive", "My Drive", "Mein Drive", "Meine Ablage"];

    public static bool IsInside(string? folder) =>
        !string.IsNullOrWhiteSpace(folder) &&
        folder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Any(seg => Names.Contains(seg, StringComparer.OrdinalIgnoreCase));
}

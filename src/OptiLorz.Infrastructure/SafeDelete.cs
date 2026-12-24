using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OptiLorz.Infrastructure;

/// <summary>
/// Suppression par descripteur ouvert. Le chemin réel est vérifié sur l'objet même qui sera supprimé : remplacer un dossier
/// par un lien entre le contrôle et la suppression ne peut donc pas détourner l'opération, même avec des droits administrateur.
/// </summary>
public static partial class SafeDelete
{
    private const uint DeleteAccess = 0x10000, ReadAttributes = 0x80, WriteAttributes = 0x100;
    private const uint ShareAll = 7, OpenExisting = 3, BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;
    private const int BasicInfo = 0, DispositionInfo = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo { public long Creation, Access, Write, Change; public uint Attributes; }

    /// <summary>Supprime un fichier, ou un dossier s'il est vide. olderThanUtc est revérifié sur le descripteur.</summary>
    /// <returns>Octets libérés, ou null si l'élément est conservé.</returns>
    public static long? Delete(string path, string root, DateTime? olderThanUtc)
    {
        using var handle = CreateFile(path, DeleteAccess | ReadAttributes | WriteAttributes, ShareAll, 0, OpenExisting, BackupSemantics | OpenReparsePoint, 0);
        if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, BasicInfo, out var info, Marshal.SizeOf<FileBasicInfo>())) return null;
        var attributes = (FileAttributes)info.Attributes;
        if (attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        var isDirectory = attributes.HasFlag(FileAttributes.Directory);
        if (!isDirectory && olderThanUtc is { } limit && (DateTime.FromFileTimeUtc(info.Write) >= limit || DateTime.FromFileTimeUtc(info.Creation) >= limit)) return null;
        if (FinalPath(handle) is not { } real || FinalPathOf(root) is not { } realRoot || !real.StartsWith(realRoot + "\\", StringComparison.OrdinalIgnoreCase)) return null;

        long size = 0;
        if (!isDirectory) GetFileSizeEx(handle, out size);
        if (attributes.HasFlag(FileAttributes.ReadOnly) && !isDirectory)
        {
            var writable = new FileBasicInfo { Attributes = (uint)((attributes & ~FileAttributes.ReadOnly) | FileAttributes.Normal) };
            SetFileInformationByHandle(handle, BasicInfo, in writable, Marshal.SizeOf<FileBasicInfo>());
        }
        // Windows refuse de lui-même de supprimer un dossier qui n'est pas vide.
        return SetDisposition(handle, DispositionInfo, 1, 1) ? size : null;
    }

    private static string? FinalPathOf(string directory)
    {
        using var handle = CreateFile(directory, ReadAttributes, ShareAll, 0, OpenExisting, BackupSemantics, 0);
        return handle.IsInvalid ? null : FinalPath(handle);
    }

    private static string? FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[32768];
        var length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        return length == 0 || length >= buffer.Length ? null : new string(buffer, 0, (int)length).TrimEnd('\\');
    }

    private const string Dll = "kernel32.dll";
    [LibraryImport(Dll, EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)] private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport(Dll, EntryPoint = "GetFinalPathNameByHandleW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint size, uint flags);
    [LibraryImport(Dll)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int type, out FileBasicInfo info, int size);
    [LibraryImport(Dll)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetFileInformationByHandle(SafeFileHandle file, int type, in FileBasicInfo info, int size);
    [LibraryImport(Dll, EntryPoint = "SetFileInformationByHandle")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetDisposition(SafeFileHandle file, int type, in byte delete, int size);
    [LibraryImport(Dll)][return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetFileSizeEx(SafeFileHandle file, out long size);
}

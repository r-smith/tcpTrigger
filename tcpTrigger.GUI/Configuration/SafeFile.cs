using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using tcpTrigger.GUI.Interop;

namespace tcpTrigger.GUI.Configuration
{
    // Writes and deletes files in a folder without following junctions or links to somewhere else. Each method opens
    // the file first, checks that the opened file is really in the expected folder, then writes or deletes through
    // that same handle, so a link swapped in afterward can't redirect it.
    internal static class SafeFile
    {
        // The longest path Windows allows, so GetFinalPathNameByHandle always fits.
        private const int MaxPathLength = 32767;

        // Win32 error codes turned into the same exceptions the File methods throw.
        private const int ErrorFileNotFound = 2;
        private const int ErrorPathNotFound = 3;
        private const int ErrorAccessDenied = 5;

        // Writes `path` by having `write` write a new temporary file next to it, then renaming that over `path`. If
        // anything fails, the temporary file is removed and `path` is left as it was. Throws IOException or
        // UnauthorizedAccessException if the file can't be written, or if the folder isn't where it should be.
        public static void Write(string path, Action<Stream> write)
        {
            string folder = Path.GetDirectoryName(path);
            string expectedFolder = GetExpectedFolder(folder);

            // A random name, so no one can put a link there ahead of time. CREATE_NEW only ever creates a new file, so
            // nothing that's already there is truncated.
            string tempPath = Path.Combine(folder, $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            using (SafeFileHandle handle = Open(
                tempPath,
                NativeMethods.GENERIC_WRITE | NativeMethods.DELETE | NativeMethods.FILE_READ_ATTRIBUTES,
                (uint)FileShare.None,
                NativeMethods.CREATE_NEW,
                NativeMethods.FILE_FLAG_OPEN_REPARSE_POINT))
            using (FileStream stream = new FileStream(handle, FileAccess.Write))
            {
                try
                {
                    CheckFolder(handle, expectedFolder, folder);
                    write(stream);
                    stream.Flush(true);

                    // The folder now holds the open temporary file, so it can't be turned into a junction. Renaming
                    // over a link replaces the link itself, not the file it points to.
                    Rename(handle, path);
                }
                catch
                {
                    // Removes the temporary file, even one created somewhere else through a junction.
                    TryDelete(handle);
                    throw;
                }
            }
        }

        // Deletes `path`, if it's there. A link is deleted itself, never the file it points to. Throws IOException or
        // UnauthorizedAccessException if the file can't be deleted, or if the folder isn't where it should be.
        public static void Delete(string path)
        {
            string folder = Path.GetDirectoryName(path);
            string expectedFolder = GetExpectedFolder(folder);

            SafeFileHandle handle;
            try
            {
                handle = Open(
                    path,
                    NativeMethods.DELETE | NativeMethods.FILE_READ_ATTRIBUTES,
                    (uint)(FileShare.ReadWrite | FileShare.Delete),
                    NativeMethods.OPEN_EXISTING,
                    NativeMethods.FILE_FLAG_OPEN_REPARSE_POINT);
            }
            catch (FileNotFoundException)
            {
                return;
            }

            using (handle)
            {
                CheckFolder(handle, expectedFolder, folder);
                NativeMethods.FILE_DISPOSITION_INFO info = new NativeMethods.FILE_DISPOSITION_INFO { DeleteFile = true };
                if (!NativeMethods.SetFileInformationByHandle(
                    handle, NativeMethods.FileDispositionInfo, ref info, (uint)Marshal.SizeOf(info)))
                {
                    throw GetLastError(path);
                }
            }
        }

        // Returns where `folder` should really be: the real path of its parent folder, which regular users can't
        // change, followed by the folder's name. The parent's real path is used so a ProgramData that an
        // administrator moved elsewhere still matches.
        private static string GetExpectedFolder(string folder)
        {
            string parent = Path.GetDirectoryName(folder);
            using (SafeFileHandle handle = Open(
                parent,
                NativeMethods.FILE_READ_ATTRIBUTES,
                (uint)(FileShare.ReadWrite | FileShare.Delete),
                NativeMethods.OPEN_EXISTING,
                NativeMethods.FILE_FLAG_BACKUP_SEMANTICS))
            {
                return Path.Combine(GetFinalPath(handle, parent), Path.GetFileName(folder));
            }
        }

        // Throws IOException if the opened file isn't in `expectedFolder`, such as when the folder was replaced with a
        // junction to somewhere else.
        private static void CheckFolder(SafeFileHandle handle, string expectedFolder, string folder)
        {
            string actualFolder = Path.GetDirectoryName(GetFinalPath(handle, folder));
            if (!string.Equals(actualFolder, expectedFolder, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException(
                    $"The folder '{folder}' leads somewhere else, so nothing was changed. It may have been replaced "
                    + "with a link.");
            }
        }

        // Returns the real path of the opened file or folder, with every link and junction followed.
        private static string GetFinalPath(SafeFileHandle handle, string path)
        {
            StringBuilder buffer = new StringBuilder(MaxPathLength);
            uint length = NativeMethods.GetFinalPathNameByHandle(
                handle, buffer, (uint)buffer.Capacity, NativeMethods.FILE_NAME_NORMALIZED);
            if (length == 0)
            {
                throw GetLastError(path);
            }

            // The path starts with \\?\, or \\?\UNC\ for a network path.
            string finalPath = buffer.ToString();
            if (finalPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            {
                return @"\\" + finalPath.Substring(8);
            }
            if (finalPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                return finalPath.Substring(4);
            }
            return finalPath;
        }

        // Renames the opened file to `path`, replacing any file there.
        private static void Rename(SafeFileHandle handle, string path)
        {
            // FILE_RENAME_INFO: a 4-byte ReplaceIfExists, the RootDirectory handle (aligned to its size), the file
            // name's length in bytes, then the file name, ending with a null character.
            byte[] name = Encoding.Unicode.GetBytes(Path.GetFullPath(path));
            int rootDirectoryOffset = IntPtr.Size;
            int nameLengthOffset = rootDirectoryOffset + IntPtr.Size;
            int nameOffset = nameLengthOffset + sizeof(int);
            int size = nameOffset + name.Length + sizeof(char);

            IntPtr info = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(new byte[size], 0, info, size);
                Marshal.WriteInt32(info, 0, 1);
                Marshal.WriteInt32(info, nameLengthOffset, name.Length);
                Marshal.Copy(name, 0, IntPtr.Add(info, nameOffset), name.Length);
                if (!NativeMethods.SetFileInformationByHandle(handle, NativeMethods.FileRenameInfo, info, (uint)size))
                {
                    throw GetLastError(path);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(info);
            }
        }

        // Marks the opened file to be deleted when its handle closes. Failures are ignored.
        private static void TryDelete(SafeFileHandle handle)
        {
            NativeMethods.FILE_DISPOSITION_INFO info = new NativeMethods.FILE_DISPOSITION_INFO { DeleteFile = true };
            NativeMethods.SetFileInformationByHandle(
                handle, NativeMethods.FileDispositionInfo, ref info, (uint)Marshal.SizeOf(info));
        }

        private static SafeFileHandle Open(string path, uint access, uint share, uint creationDisposition, uint flags)
        {
            SafeFileHandle handle = NativeMethods.CreateFile(
                path, access, share, IntPtr.Zero, creationDisposition, flags, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                Exception error = GetLastError(path);
                handle.Dispose();
                throw error;
            }
            return handle;
        }

        // Returns the exception for the last Win32 error, the same kind the File methods throw.
        private static Exception GetLastError(string path)
        {
            int error = Marshal.GetLastWin32Error();
            string message = $"{new Win32Exception(error).Message} ({path})";
            switch (error)
            {
                case ErrorFileNotFound:
                    return new FileNotFoundException(message, path);
                case ErrorPathNotFound:
                    return new DirectoryNotFoundException(message);
                case ErrorAccessDenied:
                    return new UnauthorizedAccessException(message);
                default:
                    return new IOException(message);
            }
        }
    }
}

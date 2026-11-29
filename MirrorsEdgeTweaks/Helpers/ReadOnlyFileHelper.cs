using System.IO;

namespace MirrorsEdgeTweaks.Helpers
{
    // Deletes and moves files even when they are read-only, which the plain File and Directory methods refuse to do.
    internal static class ReadOnlyFileHelper
    {
        public static void DeleteFile(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists)
                return;
            if (file.IsReadOnly)
                file.IsReadOnly = false;
            file.Delete();
        }

        public static void DeleteDirectory(string path)
        {
            var directory = new DirectoryInfo(path);
            if (!directory.Exists)
                return;

            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos("*", SearchOption.AllDirectories).Append(directory))
            {
                if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
                    entry.Attributes &= ~FileAttributes.ReadOnly;
            }
            directory.Delete(recursive: true);
        }

        public static void MoveOverwriting(string source, string destination)
        {
            var target = new FileInfo(destination);
            if (target.Exists && target.IsReadOnly)
                target.IsReadOnly = false;
            File.Move(source, destination, overwrite: true);
        }
    }
}

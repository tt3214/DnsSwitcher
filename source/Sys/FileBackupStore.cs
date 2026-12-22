using System;
using System.IO;
using DnsSwitcher.Core;

namespace DnsSwitcher.Sys
{
    /// <summary>Keeps the previous DNS settings in %LOCALAPPDATA%\WindowsUtilityHub\DnsSwitcher\. Nothing else is stored, nothing is sent.</summary>
    public sealed class FileBackupStore : IBackupStore
    {
        private readonly string _folder;

        public FileBackupStore(string folder = null)
        {
            _folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WindowsUtilityHub", "DnsSwitcher");
        }

        private string PathFor(string adapterId)
        {
            if (!ElevatedArgs.IsValidAdapterId(adapterId)) throw new ArgumentException("Invalid adapter.");
            return Path.Combine(_folder, "previous-" + adapterId.Trim('{', '}').ToUpperInvariant() + ".txt");
        }

        public void Save(Backup backup)
        {
            Directory.CreateDirectory(_folder);
            var path = PathFor(backup.AdapterId);
            var temp = path + ".tmp";
            File.WriteAllText(temp, backup.Serialize());
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        public Backup Load(string adapterId)
        {
            try
            {
                var path = PathFor(adapterId);
                var b = File.Exists(path) ? Backup.Parse(File.ReadAllText(path)) : null;
                return b != null && string.Equals(b.AdapterId, adapterId, StringComparison.OrdinalIgnoreCase) ? b : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public bool Exists(string adapterId) => Load(adapterId) != null;

        public void Delete(string adapterId)
        {
            try { var p = PathFor(adapterId); if (File.Exists(p)) File.Delete(p); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

using System;
using System.IO;
using System.IO.Compression;
using LiveHelper.Core;

namespace LiveHelper.Services
{
    /// <summary>配置与插件数据一键导出 / 导入备份（不含日志与头像缓存，体积轻量）</summary>
    public static class ConfigBackupService
    {
        private static readonly string[] ExcludedDirs = { "logs", "cache", "avatar_cache", "tts_cache" };

        public static int ExportToZip(string zipPath)
        {
            if (string.IsNullOrWhiteSpace(zipPath)) throw new ArgumentException("无效的导出路径");
            if (File.Exists(zipPath)) File.Delete(zipPath);

            string root = Path.GetFullPath(AppPaths.Root);
            if (!Directory.Exists(root)) return 0;

            int count = 0;
            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file);
                if (IsExcluded(rel)) continue;
                zip.CreateEntryFromFile(file, rel.Replace('\\', '/'), CompressionLevel.Optimal);
                count++;
            }
            Log.Info("Backup", $"已导出配置备份: {zipPath} ({count} 个文件)");
            return count;
        }

        public static int ImportFromZip(string zipPath)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("找不到备份文件", zipPath);

            string root = Path.GetFullPath(AppPaths.Root);
            Directory.CreateDirectory(root);
            string rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
                ? root : root + Path.DirectorySeparatorChar;

            int count = 0;
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // 目录项跳过
                string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                if (IsExcluded(rel)) continue;

                string dest = Path.GetFullPath(Path.Combine(root, rel));
                // 防止 Zip Slip 路径穿越
                if (!dest.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                string dir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                entry.ExtractToFile(dest, overwrite: true);
                count++;
            }
            Log.Info("Backup", $"已导入配置备份: {zipPath} ({count} 个文件)");
            return count;
        }

        private static bool IsExcluded(string relPath)
        {
            if (string.IsNullOrEmpty(relPath)) return true;
            string norm = relPath.Replace('/', '\\');
            foreach (var dir in ExcludedDirs)
            {
                if (norm.Equals(dir, StringComparison.OrdinalIgnoreCase) ||
                    norm.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return norm.EndsWith(".log", StringComparison.OrdinalIgnoreCase);
        }
    }
}

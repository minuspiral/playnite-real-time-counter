using Playnite.SDK;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// プラグイン自身のデータと、このプラグインが書き換える外部データのバックアップ。
    /// すべて &lt;データフォルダ&gt;\backups\ 以下に置く。
    /// </summary>
    public static class BackupService
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private const string FolderName = "backups";
        private const int KeepZipCount = 20;
        private const int KeepGameActivityDays = 30;
        private static bool _editBackupDone;

        public static string Folder(string pluginDataPath) => Path.Combine(pluginDataPath, FolderName);

        /// <summary>1 日 1 回、データフォルダ直下の JSON を zip にまとめる。</summary>
        public static void DailyBackup(string pluginDataPath)
        {
            CreateZip(pluginDataPath, $"data-{DateTime.Now:yyyyMMdd}.zip", false);
        }

        /// <summary>手動編集の直前に、編集前の状態を残す (Playnite 起動ごとに 1 回)。</summary>
        public static void BackupBeforeEdit(string pluginDataPath)
        {
            if (_editBackupDone) return;
            _editBackupDone = CreateZip(pluginDataPath, $"data-{DateTime.Now:yyyyMMdd-HHmmss}-before-edit.zip", true);
        }

        private static bool CreateZip(string pluginDataPath, string name, bool overwrite)
        {
            try
            {
                if (!Directory.Exists(pluginDataPath)) return false;
                var files = Directory.GetFiles(pluginDataPath, "*.json");
                if (files.Length == 0) return false;

                var folder = Folder(pluginDataPath);
                Directory.CreateDirectory(folder);
                var target = Path.Combine(folder, name);
                if (File.Exists(target))
                {
                    if (!overwrite) return true;
                    File.Delete(target);
                }

                var tmp = target + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    foreach (var file in files)
                    {
                        var entry = zip.CreateEntry(Path.GetFileName(file), CompressionLevel.Optimal);
                        using (var es = entry.Open())
                        using (var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            src.CopyTo(es);
                        }
                    }
                }
                File.Move(tmp, target);
                Logger.Info($"[RTC] Backup created: {name} ({files.Length} files)");

                foreach (var old in Directory.GetFiles(folder, "data-*.zip").OrderByDescending(f => f).Skip(KeepZipCount))
                {
                    File.Delete(old);
                }
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Backup failed ({name}): {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// GameActivity のセッションファイルを書き換える前にコピーを残す。
        /// 同じ日の 2 回目以降は上書きしない (その日の最初の状態を残す)。
        /// </summary>
        public static void BackupGameActivityFile(string pluginDataPath, string gameActivityFile, Guid gameId)
        {
            try
            {
                var folder = Path.Combine(Folder(pluginDataPath), "gameactivity");
                Directory.CreateDirectory(folder);
                var target = Path.Combine(folder, $"{gameId:D}_{DateTime.Now:yyyyMMdd}.json");
                if (!File.Exists(target))
                {
                    File.Copy(gameActivityFile, target);
                    // File.Copy は元ファイルの更新日時を引き継ぐ。そのままだと下の期限切れ判定で
                    // 作った直後に消されることがあるので、バックアップを取った時刻にしておく
                    File.SetLastWriteTime(target, DateTime.Now);
                }

                var limit = DateTime.Now.AddDays(-KeepGameActivityDays);
                foreach (var old in Directory.GetFiles(folder, "*.json"))
                {
                    if (File.GetLastWriteTime(old) < limit) File.Delete(old);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] GameActivity backup failed for {gameId}: {ex.Message}");
            }
        }

        /// <summary>Playnite のプレイ時間を書き換えた履歴を CSV に追記する。</summary>
        public static void LogPlaytimeChange(string pluginDataPath, Guid gameId, string gameName, ulong before, ulong after, string reason)
        {
            try
            {
                var folder = Folder(pluginDataPath);
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, "playtime-log.csv");
                var sb = new StringBuilder();
                if (!File.Exists(file)) sb.AppendLine("time,gameId,game,beforeSeconds,afterSeconds,reason");
                var name = (gameName ?? string.Empty).Replace("\"", "\"\"");
                sb.AppendLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss},{gameId:D},\"{name}\",{before},{after},{reason}");
                File.AppendAllText(file, sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Playtime log failed: {ex.Message}");
            }
        }
    }
}

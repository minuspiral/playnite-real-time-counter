using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;

namespace RealTimeCounter.Services
{
    /// <summary>計測中セッションの途中経過。</summary>
    public class InProgressSession
    {
        public Guid GameId { get; set; }
        public DateTime StartedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public ulong ActiveSeconds { get; set; }
        public ulong TotalElapsedSeconds { get; set; }
    }

    /// <summary>
    /// 計測中のセッションを定期的に inprogress\&lt;GameId&gt;.json へ書き出す。
    /// Playnite が異常終了しても、次回起動時にここから復元できる。
    /// </summary>
    public static class InProgressStore
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private const string FolderName = "inprogress";
        // 保存と削除が別スレッドから同時に走ると、削除したはずのファイルが復活したり
        // 共有の一時ファイルを取り合ったりするので、1 つのロックで直列化する
        private static readonly object Gate = new object();

        private static string Folder(string pluginDataPath) => Path.Combine(pluginDataPath, FolderName);
        private static string FilePath(string pluginDataPath, Guid gameId) =>
            Path.Combine(Folder(pluginDataPath), gameId.ToString("D") + ".json");

        /// <param name="stillTracked">
        /// ロックを取った後に呼ばれる確認。false を返したら保存しない
        /// (ゲーム終了処理が先に進んでいた場合に、終了済みセッションの途中経過を書き戻さないため)。
        /// </param>
        public static void Save(string pluginDataPath, Guid gameId, ActivityTracker tracker, Func<bool> stillTracked = null)
        {
            lock (Gate)
            try
            {
                if (stillTracked != null && !stillTracked()) return;
                Directory.CreateDirectory(Folder(pluginDataPath));
                var snap = new InProgressSession
                {
                    GameId = gameId,
                    StartedAtUtc = tracker.StartedAtUtc,
                    UpdatedAtUtc = DateTime.UtcNow,
                    ActiveSeconds = tracker.ActiveSeconds,
                    TotalElapsedSeconds = tracker.TotalElapsedSeconds
                };
                // 書き込み途中で落ちても壊れたファイルが残らないよう、一時ファイル経由で置き換える
                var file = FilePath(pluginDataPath, gameId);
                var tmp = file + ".tmp";
                File.WriteAllText(tmp, Serialization.ToJson(snap, true));
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Failed to save in-progress session for {gameId}: {ex.Message}");
            }
        }

        public static void Delete(string pluginDataPath, Guid gameId)
        {
            lock (Gate)
            try
            {
                var file = FilePath(pluginDataPath, gameId);
                if (File.Exists(file)) File.Delete(file);
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Failed to delete in-progress session for {gameId}: {ex.Message}");
            }
        }

        public static List<InProgressSession> LoadAll(string pluginDataPath)
        {
            var result = new List<InProgressSession>();
            try
            {
                var folder = Folder(pluginDataPath);
                if (!Directory.Exists(folder)) return result;
                foreach (var file in Directory.GetFiles(folder, "*.json"))
                {
                    try
                    {
                        var snap = Serialization.FromJson<InProgressSession>(File.ReadAllText(file));
                        if (snap != null && snap.GameId != Guid.Empty) result.Add(snap);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn($"[RTC] Unreadable in-progress file {Path.GetFileName(file)}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Failed to enumerate in-progress sessions: {ex.Message}");
            }
            return result;
        }
    }
}

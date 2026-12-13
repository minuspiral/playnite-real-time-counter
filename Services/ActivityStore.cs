using Playnite.SDK;
using Playnite.SDK.Data;
using RealTimeCounter.Models;
using System;
using System.IO;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// プラグインのユーザーデータディレクトリにゲームごとの実プレイ時間履歴を保存する。
    /// 1ファイル/1ゲーム の JSON 形式 (<GameId>.json)。
    /// </summary>
    public static class ActivityStore
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        public static GameRecord Load(string pluginDataPath, Guid gameId)
        {
            try
            {
                var file = GetFilePath(pluginDataPath, gameId);
                if (!File.Exists(file)) return new GameRecord { GameId = gameId };
                var json = File.ReadAllText(file);
                var record = Serialization.FromJson<GameRecord>(json);
                return record ?? new GameRecord { GameId = gameId };
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Failed to load record for {gameId}: {ex.Message}");
                return new GameRecord { GameId = gameId };
            }
        }

        public static void RecordSession(
            string pluginDataPath,
            Guid gameId,
            DateTime startedAtUtc,
            ulong activeSeconds,
            ulong sessionSeconds)
        {
            try
            {
                Directory.CreateDirectory(pluginDataPath);
                var record = Load(pluginDataPath, gameId);
                record.GameId = gameId;
                record.TotalActiveSeconds += activeSeconds;
                record.TotalSessionSeconds += sessionSeconds;
                record.Sessions.Add(new SessionRecord
                {
                    StartedAt = startedAtUtc,
                    EndedAt = DateTime.UtcNow,
                    ActiveSeconds = activeSeconds,
                    SessionSeconds = sessionSeconds
                });

                var file = GetFilePath(pluginDataPath, gameId);
                File.WriteAllText(file, Serialization.ToJson(record, true));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[RTC] Failed to save record for {gameId}");
            }
        }

        private static string GetFilePath(string pluginDataPath, Guid gameId)
        {
            return Path.Combine(pluginDataPath, gameId.ToString("D") + ".json");
        }
    }
}

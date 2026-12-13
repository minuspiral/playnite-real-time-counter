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

        // 記録の追加 (ゲーム終了時、別スレッド) と編集・削除 (UI スレッド) が同じファイルを
        // 「読んで・直して・書く」ので、1 つのロックで直列化する
        private static readonly object Gate = new object();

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
            ulong sessionSeconds,
            DateTime? endedAtUtc = null,
            bool recovered = false)
        {
            lock (Gate)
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
                    EndedAt = endedAtUtc ?? DateTime.UtcNow,
                    ActiveSeconds = activeSeconds,
                    SessionSeconds = sessionSeconds,
                    Recovered = recovered
                });

                var file = GetFilePath(pluginDataPath, gameId);
                WriteAtomic(file, Serialization.ToJson(record, true));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[RTC] Failed to save record for {gameId}");
            }
        }

        /// <summary>
        /// 指定セッションの実プレイ時間を書き換える。実プレイがセッション時間を超える場合はセッション時間も伸ばす。
        /// 見つかれば true。activeDelta は実プレイ秒数の増減。
        /// </summary>
        public static bool UpdateSessionActive(string pluginDataPath, Guid gameId, DateTime startedAt, ulong newActiveSeconds, out long activeDelta)
        {
            activeDelta = 0;
            lock (Gate)
            try
            {
                var record = Load(pluginDataPath, gameId);
                var session = FindSession(record, startedAt);
                if (session == null) return false;

                activeDelta = (long)newActiveSeconds - (long)session.ActiveSeconds;
                long sessionDelta = newActiveSeconds > session.SessionSeconds
                    ? (long)newActiveSeconds - (long)session.SessionSeconds
                    : 0;

                session.ActiveSeconds = newActiveSeconds;
                session.SessionSeconds = (ulong)((long)session.SessionSeconds + sessionDelta);
                session.Edited = true;
                record.TotalActiveSeconds = Add(record.TotalActiveSeconds, activeDelta);
                record.TotalSessionSeconds = Add(record.TotalSessionSeconds, sessionDelta);

                WriteAtomic(GetFilePath(pluginDataPath, gameId), Serialization.ToJson(record, true));
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[RTC] Failed to update session for {gameId}");
                return false;
            }
        }

        /// <summary>指定セッションを削除する。見つかれば true。</summary>
        public static bool DeleteSession(string pluginDataPath, Guid gameId, DateTime startedAt, out ulong removedActiveSeconds)
        {
            removedActiveSeconds = 0;
            lock (Gate)
            try
            {
                var record = Load(pluginDataPath, gameId);
                var session = FindSession(record, startedAt);
                if (session == null) return false;

                removedActiveSeconds = session.ActiveSeconds;
                record.Sessions.Remove(session);
                record.TotalActiveSeconds = Add(record.TotalActiveSeconds, -(long)session.ActiveSeconds);
                record.TotalSessionSeconds = Add(record.TotalSessionSeconds, -(long)session.SessionSeconds);

                WriteAtomic(GetFilePath(pluginDataPath, gameId), Serialization.ToJson(record, true));
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[RTC] Failed to delete session for {gameId}");
                return false;
            }
        }

        /// <summary>一時ファイルに書いてから置き換える (書き込み途中で落ちても元のファイルを壊さない)。</summary>
        private static void WriteAtomic(string file, string content)
        {
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, content);
            if (File.Exists(file))
            {
                File.Replace(tmp, file, null);
            }
            else
            {
                File.Move(tmp, file);
            }
        }

        private static SessionRecord FindSession(GameRecord record, DateTime startedAt)
        {
            if (record?.Sessions == null) return null;
            var ticks = startedAt.ToUniversalTime().Ticks;
            foreach (var s in record.Sessions)
            {
                if (s.StartedAt.ToUniversalTime().Ticks == ticks) return s;
            }
            return null;
        }

        private static ulong Add(ulong value, long delta)
        {
            var result = (long)value + delta;
            return result < 0 ? 0UL : (ulong)result;
        }

        private static string GetFilePath(string pluginDataPath, Guid gameId)
        {
            return Path.Combine(pluginDataPath, gameId.ToString("D") + ".json");
        }
    }
}

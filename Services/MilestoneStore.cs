using Playnite.SDK;
using Playnite.SDK.Data;
using RealTimeCounter.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RealTimeCounter.Services
{
    /// <summary>
    /// マイルストーンをプラグインのデータフォルダの milestones.json に保存する。
    /// </summary>
    public static class MilestoneStore
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private const string FileName = "milestones.json";

        public static List<Milestone> Load(string pluginDataPath)
        {
            try
            {
                var file = Path.Combine(pluginDataPath, FileName);
                if (!File.Exists(file)) return new List<Milestone>();
                var data = Serialization.FromJson<MilestoneFile>(File.ReadAllText(file));
                var list = data?.Milestones ?? new List<Milestone>();
                foreach (var m in list)
                {
                    if (m.Items == null) m.Items = new List<MilestoneItem>();
                }
                return list;
            }
            catch (Exception ex)
            {
                Logger.Warn($"[RTC] Failed to load milestones: {ex.Message}");
                return new List<Milestone>();
            }
        }

        public static void Save(string pluginDataPath, List<Milestone> milestones)
        {
            try
            {
                Directory.CreateDirectory(pluginDataPath);
                var file = Path.Combine(pluginDataPath, FileName);
                var data = new MilestoneFile { Milestones = milestones ?? new List<Milestone>() };
                File.WriteAllText(file, Serialization.ToJson(data, true));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[RTC] Failed to save milestones");
            }
        }

        /// <summary>指定マイルストーンにゲームを追加する。追加できた本数を返す。</summary>
        public static int AddGames(string pluginDataPath, Guid milestoneId, IEnumerable<Guid> gameIds)
        {
            var list = Load(pluginDataPath);
            var target = list.FirstOrDefault(m => m.Id == milestoneId);
            if (target == null || gameIds == null) return 0;

            int added = 0;
            foreach (var id in gameIds)
            {
                if (target.Items.Any(i => i.GameId == id)) continue;
                target.Items.Add(new MilestoneItem { GameId = id });
                added++;
            }
            if (added > 0) Save(pluginDataPath, list);
            return added;
        }
    }
}

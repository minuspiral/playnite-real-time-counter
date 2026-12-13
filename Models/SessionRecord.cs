using System;
using System.Collections.Generic;

namespace RealTimeCounter.Models
{
    public class SessionRecord
    {
        public DateTime StartedAt { get; set; }
        public DateTime EndedAt { get; set; }
        public ulong ActiveSeconds { get; set; }
        public ulong SessionSeconds { get; set; }
        /// <summary>Playnite の異常終了後に、途中経過から復元したセッション。</summary>
        public bool Recovered { get; set; }
        /// <summary>実プレイ時間を手動で編集したセッション。</summary>
        public bool Edited { get; set; }
    }

    public class GameRecord
    {
        public Guid GameId { get; set; }
        public ulong TotalActiveSeconds { get; set; }
        public ulong TotalSessionSeconds { get; set; }
        public List<SessionRecord> Sessions { get; set; } = new List<SessionRecord>();
    }
}

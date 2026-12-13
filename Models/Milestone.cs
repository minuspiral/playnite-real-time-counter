using System;
using System.Collections.Generic;

namespace RealTimeCounter.Models
{
    /// <summary>マイルストーンに紐づくゲーム 1 本 (GitHub でいう issue に相当)。</summary>
    public class MilestoneItem
    {
        public Guid GameId { get; set; }
        public bool Done { get; set; }
        public DateTime? DoneAt { get; set; }
    }

    public class Milestone
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        /// <summary>期限 (ローカル日付)。null は期限なし。</summary>
        public DateTime? DueDate { get; set; }
        public bool Closed { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ClosedAt { get; set; }
        public List<MilestoneItem> Items { get; set; } = new List<MilestoneItem>();
    }

    public class MilestoneFile
    {
        public List<Milestone> Milestones { get; set; } = new List<Milestone>();
    }
}

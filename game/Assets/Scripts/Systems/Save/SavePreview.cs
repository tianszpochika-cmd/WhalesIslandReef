namespace Whalebone.Systems.Save
{
    /// <summary>只有 Ready 允许继续，旧格式仍要经过明确升级确认。</summary>
    public enum SaveStatus { Missing, Empty, Ready, Conflict, LegacyOnly, Corrupt, NewerVersion, LegacyReadOnly }

    /// <summary>旧档无法无损升级时的可本地化原因。</summary>
    public enum SaveMigrationIssue { None, UnknownCargo, Load, Condition, ShipType, NewShoreline, SeparatedFromShip, UnsupportedStores }

    /// <summary>预览保留版本与旧档内容标记，防止确认框打开期间目标发生变化。</summary>
    public sealed class SavePreview
    {
        public SaveStatus Status { get; }
        public string Captain { get; }
        public string Location { get; }
        public int PlaySeconds { get; }
        public string Revision { get; }
        /// <summary>SQLite 结构版本。没有取得有效版本时为 0。</summary>
        public int Version { get; }
        /// <summary>升级不安全时的原因，原有角色和位置仍可预览。</summary>
        public SaveMigrationIssue MigrationIssue { get; }
        /// <summary>只允许玩家明确确认合格的旧版存档。</summary>
        public bool RequiresUpgrade => Status == SaveStatus.Ready && (Version == 1 || Version == 2);
        /// <summary>尚未记录补给的 v3 世界，首次提交航程前会备份原内容。</summary>
        public bool WillAddProvisions => Status == SaveStatus.Ready && Version == 3 &&
            !string.IsNullOrEmpty(Revision) && !Revision.StartsWith(SupplyStore.RevisionPrefix, System.StringComparison.Ordinal);
        /// <summary>新增岸线冲突时提供原始船根，不能用于授权交易或自动挪船。</summary>
        public string ConflictingIslandId { get; }
        public double? ConflictingBoatX { get; }
        public double? ConflictingBoatZ { get; }
        private readonly string legacyStamp;

        internal SavePreview(SaveStatus status, PlayerState player = null, string revision = null, int version = 0,
            SaveMigrationIssue issue = SaveMigrationIssue.None, string stamp = null, VoyageSnapshot conflict = null)
        {
            Status = status;
            Captain = player?.Name;
            Location = player?.Location.Type == "port" ? player.Location.PortId : null;
            PlaySeconds = player?.PlaySeconds ?? 0;
            Revision = revision;
            Version = version;
            MigrationIssue = issue;
            legacyStamp = stamp;
            ConflictingIslandId = conflict?.ConflictingIslandId;
            ConflictingBoatX = conflict?.Boat.X;
            ConflictingBoatZ = conflict?.Boat.Z;
        }

        /// <summary>比较玩家已确认的目标和最新快照，不以文件修改时间判断。</summary>
        public bool SameSource(SavePreview other) => other != null && Version == other.Version &&
            Status == other.Status && Revision == other.Revision && legacyStamp == other.legacyStamp &&
            ConflictingIslandId == other.ConflictingIslandId && ConflictingBoatX == other.ConflictingBoatX &&
            ConflictingBoatZ == other.ConflictingBoatZ;
    }
}

namespace Whalebone.Systems.Navigation
{
    /// <summary>当前获授权的操纵来源。船员身份和岗位由上游先行核验。</summary>
    public enum HelmSource { None, Player, Crew }

    /// <summary>舵量、帆量、手动配平角、自动配平、起锚与抛锚。</summary>
    public enum VesselCommand { Rudder, Sail, Trim, AutoTrim, WeighAnchor, DropAnchor }

    /// <summary>实际命令结果，重复操作不会再施加效果。</summary>
    public enum VesselCommandResult
    {
        Applied, AlreadySet, Unauthorized, InvalidArgument, TooFast, Anchored, LowerSailFirst
    }

    /// <summary>后两种失败不消耗时钟步。</summary>
    public enum VesselStepResult { Advanced, Anchored, Grounded, Blocked, InvalidEnvironment, OutOfSequence }
}

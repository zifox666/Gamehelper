// <copyright file="FollowerAgent.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PartyFollower
{
    using System.Numerics;

    /// <summary>
    ///     Runtime follow state of one follower character.
    /// </summary>
    internal enum FollowState
    {
        Idle,
        Following,
        InRange,
        WaitingForLeader,
        GoingToTransition,
        Paused,

        /// <summary>The keyboard mapping is steering this character.</summary>
        Manual,
    }

    /// <summary>
    ///     Per-follower runtime data (state machine, navigation, stuck recovery).
    /// </summary>
    internal sealed class FollowerAgent
    {
        public FollowerAgent(int index)
        {
            this.Index = index;
        }

        public int Index { get; }

        public FollowNavigator Navigator { get; } = new();

        public FollowState State = FollowState.Idle;
        public string Status = string.Empty;

        // Transition follow.
        public uint TransitionId;
        public Vector2 TransitionGrid;
        public int TransitionAttempts;
        public long LastInteractMs;

        // Stuck recovery.
        public Vector2 StuckRefGrid;
        public long StuckRefMs;
        public long SidestepUntilMs;
        public float SidestepAngle;
        public bool SidestepLeft;

        // Overlay.
        public bool HaveLine;
        public Vector2 LineFrom;
        public Vector2 LineTo;
        public Vector2 FollowerGrid;
        public float FollowerZ;

        public void Reset()
        {
            this.TransitionId = 0;
            this.TransitionAttempts = 0;
            this.SidestepUntilMs = 0;
            this.StuckRefMs = 0;
            this.HaveLine = false;
            this.Navigator.Reset();
        }
    }
}

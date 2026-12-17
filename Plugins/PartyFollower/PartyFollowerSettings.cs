// <copyright file="PartyFollowerSettings.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PartyFollower
{
    using System.Collections.Generic;
    using ClickableTransparentOverlay.Win32;
    using GameHelper.Plugin;

    /// <summary>
    ///     How the followers are driven.
    /// </summary>
    public enum FollowControlMode
    {
        /// <summary>One ViGEm virtual Xbox 360 controller per follower (left stick).</summary>
        VirtualGamepad,

        /// <summary>Real cursor move + left click (single follower; game window must be foreground).</summary>
        MouseClick,
    }

    /// <summary>
    ///     Play setup. PoE2 has solo play and two-player local co-op (same screen).
    /// </summary>
    public enum FollowScenario
    {
        /// <summary>Local co-op: leader (P1) uses a real controller, GH drives P2 with one virtual pad.</summary>
        CoopRealLeader,

        /// <summary>Local co-op: GH drives both local characters (P1 + P2, two virtual pads) following a leader on another PC.</summary>
        CoopRemoteLeader,

        /// <summary>Solo: GH drives the only local character (virtual pad or mouse) following a leader on another PC.</summary>
        Solo,
    }

    /// <summary>
    ///     One follower character.
    /// </summary>
    public sealed class FollowerSlot
    {
        /// <summary>Character name. In solo play, empty = the local player.</summary>
        public string Name = string.Empty;
    }

    /// <summary>
    ///     PartyFollower settings.
    /// </summary>
    public sealed class PartyFollowerSettings : IPSettings
    {
        public const int MaxFollowers = 2;

        public bool Enable = false;
        public VK ToggleKey = VK.F8;

        /// <summary>Leader character name (local P1 or a player on another PC). Empty = GameHelper's global leader name.</summary>
        public string LeaderName = string.Empty;

        public FollowScenario Scenario = FollowScenario.Solo;

        /// <summary>Fixed-size array so JSON replaces it instead of appending.</summary>
        public FollowerSlot[] Followers = { new(), new() };

        /// <summary>Only used in solo play; local co-op always uses virtual pads.</summary>
        public FollowControlMode ControlMode = FollowControlMode.VirtualGamepad;

        // ---- Distances are in grid units (same as Entity.DistanceFrom). ----
        public int StartFollowDistance = 25;
        public int StopFollowDistance = 12;

        /// <summary>Stick deflection 0.2-1.0.</summary>
        public float StickMagnitude = 1.0f;

        public bool EnableStuckRecovery = true;

        // ---- Pathfinding (Radar A*) ----
        public bool EnablePathfinding = true;
        public int RepathIntervalMs = 500;

        /// <summary>Recompute immediately when the target moved more than this (grid).</summary>
        public int RepathTargetMove = 15;

        public int MaxPathDistance = 1500;

        // ---- Teleport / transition follow ----
        public bool EnableTransitionFollow = true;
        public int LeaderLostMs = 600;
        public int TransitionSearchRadius = 60;
        public int TransitionInteractDistance = 14;
        public int TransitionRetryMs = 1500;
        public int TransitionMaxAttempts = 6;
        public string TransitionPathKeywords = "AreaTransition,Portal,Waypoint,Checkpoint,Stairs";

        /// <summary>Interact button name (A, B, X, Y, LeftShoulder, ...). Stored as text so JSON round-trips.</summary>
        public string InteractButton = "A";
        public int ButtonHoldMs = 80;

        // ---- Mouse click mode ----
        public int ClickRadiusPx = 220;
        public int ClickIntervalMs = 120;
        public int ScreenMarginPx = 40;
        public bool PauseOnPanels = true;

        // ---- Keyboard -> virtual pad mapping ----
        public bool EnableKeyMapping = false;

        /// <summary>Cycles the "active" pad that <see cref="PadTarget.Active" /> bindings drive.</summary>
        public VK SwitchPadKey = VK.F6;

        /// <summary>While the keyboard moves a pad's stick, auto-follow on that pad yields.</summary>
        public bool KeyMapPausesFollow = true;

        /// <summary>Auto-follow resumes this long after the last keyboard stick input.</summary>
        public int ManualOverrideMs = 1500;

        public bool ShowActivePadOverlay = true;

        /// <summary>Deserialized with ObjectCreationHandling.Replace so defaults aren't duplicated.</summary>
        public List<KeyBinding> KeyBindings = KeyMapper.DefaultBindings();

        public bool ShowDebugWindow = false;
        public bool DrawFollowLine = true;
    }
}

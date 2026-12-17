// <copyright file="PartyFollowerCore.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PartyFollower
{
    using GameHelper.Ui;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.IO;
    using System.Linq;
    using System.Numerics;
    using ClickableTransparentOverlay.Win32;
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteEnums.Entity;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;
    using GameHelper.Utils;
    using ImGuiNET;
    using Nefarius.ViGEm.Client.Targets.Xbox360;
    using Newtonsoft.Json;

    /// <summary>
    ///     Local co-op leader follower. The leader is played with a real controller; each
    ///     follower (1 or 2) gets its own ViGEm virtual controller and independently walks to
    ///     the leader using Radar's A* terrain pathfinding, and follows the leader through
    ///     portals / area transitions. A mouse-click mode drives a single follower instead.
    /// </summary>
    public sealed class PartyFollowerCore : PCore<PartyFollowerSettings>
    {
        private const int UpdateIntervalMs = 16;
        private const int StuckCheckMs = 700;
        private const int StuckMinGridMove = 2;
        private const int SidestepMs = 500;

        private static readonly uint[] AgentColors = { 0xFF00FF00u, 0xFFFFD000u };

        private static readonly (string Name, Xbox360Button Button)[] PadButtons =
        {
            ("A", Xbox360Button.A), ("B", Xbox360Button.B), ("X", Xbox360Button.X), ("Y", Xbox360Button.Y),
            ("LeftShoulder", Xbox360Button.LeftShoulder), ("RightShoulder", Xbox360Button.RightShoulder),
            ("Up", Xbox360Button.Up), ("Down", Xbox360Button.Down), ("Left", Xbox360Button.Left), ("Right", Xbox360Button.Right),
            ("Start", Xbox360Button.Start), ("Back", Xbox360Button.Back),
            ("LeftThumb", Xbox360Button.LeftThumb), ("RightThumb", Xbox360Button.RightThumb),
        };

        private readonly VirtualPadManager pads = new();
        private readonly FollowerAgent[] agents = { new(0), new(1) };

        private string globalStatus = string.Empty;
        private long lastUpdateMs;
        private long lastClickMs;
        private long lastPadAttemptMs = -10000;

        // Keyboard mapping.
        private readonly ManualPadState[][] manualBuffers = { new ManualPadState[1], new ManualPadState[2] };
        private int activePad;
        private int capturingBinding = -1;

        // Leader tracking (shared by all followers).
        private string lastAreaHash = string.Empty;
        private bool leaderSeen;
        private long leaderLastSeenMs;
        private Vector2 leaderLastGrid;

        private string SettingPathname => this.get_plugin_config();

        private string EffectiveLeaderName =>
            string.IsNullOrWhiteSpace(this.Settings.LeaderName) ? Core.GHSettings.LeaderName : this.Settings.LeaderName.Trim();

        /// <summary>Mouse mode can only drive one follower.</summary>
        private int ActiveFollowerCount =>
            this.Settings.Scenario == FollowScenario.CoopRemoteLeader ? 2 : 1;

        /// <summary>Local co-op is always driven by virtual pads; only solo can use the mouse.</summary>
        private FollowControlMode Mode =>
            this.Settings.Scenario == FollowScenario.Solo ? this.Settings.ControlMode : FollowControlMode.VirtualGamepad;

        private string L(string key, string fallback) => this.PluginText.T(key, fallback);

        private string F(string key, string fallback, params object[] args) => this.PluginText.F(key, fallback, args);

        /// <inheritdoc />
        public override void OnEnable(bool isGameOpened)
        {
            if (File.Exists(this.SettingPathname))
            {
                var content = File.ReadAllText(this.SettingPathname);
                this.Settings = JsonConvert.DeserializeObject<PartyFollowerSettings>(
                    content,
                    new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace }) ?? new PartyFollowerSettings();
            }

            this.Settings.KeyBindings ??= KeyMapper.DefaultBindings();
            if (this.Settings.Followers == null || this.Settings.Followers.Length < PartyFollowerSettings.MaxFollowers)
            {
                var old = this.Settings.Followers ?? Array.Empty<FollowerSlot>();
                this.Settings.Followers = Enumerable.Range(0, PartyFollowerSettings.MaxFollowers)
                    .Select(i => i < old.Length && old[i] != null ? old[i] : new FollowerSlot())
                    .ToArray();
            }

            // Never start moving right after load; the user arms it with the toggle key / checkbox.
            this.Settings.Enable = false;
        }

        /// <inheritdoc />
        public override void OnDisable()
        {
            this.pads.Dispose();
        }

        /// <inheritdoc />
        public override void SaveSettings()
        {
            var dir = Path.GetDirectoryName(this.SettingPathname);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(this.SettingPathname, JsonConvert.SerializeObject(this.Settings, Formatting.Indented));
        }

        /// <inheritdoc />
        public override void DrawUI()
        {
            if (Utils.IsKeyPressedAndNotTimeout(this.Settings.ToggleKey, 300))
            {
                this.SetEnabled(!this.Settings.Enable);
            }

            if (this.Settings.EnableKeyMapping && this.capturingBinding < 0 &&
                Utils.IsKeyPressedAndNotTimeout(this.Settings.SwitchPadKey, 250) && this.pads.Pads.Count > 1)
            {
                this.activePad = (this.activePad + 1) % this.pads.Pads.Count;
            }

            var now = Environment.TickCount64;
            this.MaintainPads(now);
            this.PollKeyMapping(now);

            if (now - this.lastUpdateMs >= UpdateIntervalMs)
            {
                this.lastUpdateMs = now;
                this.Update(now);
            }

            try
            {
                this.pads.Tick(now);
            }
            catch
            {
                // Bus went away; rebuilt on the next attempt.
                this.pads.Dispose();
            }

            if (this.Settings.DrawFollowLine && this.Settings.Enable)
            {
                this.DrawOverlay();
            }

            this.DrawActivePadOverlay();

            if (this.Settings.ShowDebugWindow)
            {
                this.DrawDebugWindow();
            }
        }

        /// <inheritdoc />
        public override void DrawSettings()
        {
            var enabled = this.Settings.Enable;
            if (ImGui.Checkbox(this.PluginText.Label("pf.enable", "Enable following", "PFEnable"), ref enabled))
            {
                this.SetEnabled(enabled);
            }

            if (!string.IsNullOrEmpty(this.globalStatus))
            {
                ImGui.SameLine();
                ImGui.TextDisabled(this.globalStatus);
            }

            for (var i = 0; i < this.ActiveFollowerCount; i++)
            {
                var a = this.agents[i];
                ImGui.TextColored(
                    this.Settings.Enable ? new Vector4(0.3f, 1f, 0.3f, 1f) : new Vector4(0.7f, 0.7f, 0.7f, 1f),
                    this.F("pf.agent_state", "Follower {0}: {1}", i + 1, this.StateLabel(a.State)));
                if (!string.IsNullOrEmpty(a.Status))
                {
                    ImGui.SameLine();
                    ImGui.TextDisabled(a.Status);
                }
            }

            ImGui.AlignTextToFramePadding();
            ImGui.Text(this.L("pf.toggle_key", "Toggle key"));
            ImGui.SameLine();
            ImGuiHelper.NonContinuousEnumComboBox("##PFToggleKey", ref this.Settings.ToggleKey);

            ImGui.SeparatorText(this.L("pf.section.scenario", "Play mode"));
            this.DrawScenarioCombo();
            ImGui.TextDisabled(this.ScenarioHint(this.Settings.Scenario));

            ImGui.SeparatorText(this.L("pf.section.characters", "Characters"));
            ImGui.SetNextItemWidth(220);
            ImGui.InputText(this.PluginText.Label("pf.leader_name", "Leader name", "PFLeader"), ref this.Settings.LeaderName, 64);
            ImGuiHelper.ToolTip(this.F(
                "pf.leader_name.tooltip",
                "Empty = GameHelper global party leader name ({0}).",
                Core.GHSettings.LeaderName));

            for (var i = 0; i < this.ActiveFollowerCount; i++)
            {
                ImGui.SetNextItemWidth(220);
                ImGui.InputText(
                    this.F("pf.follower_name", "Follower {0} name", i + 1) + $"##PFFollower{i}",
                    ref this.Settings.Followers[i].Name,
                    64);
            }

            ImGuiHelper.ToolTip(this.Settings.Scenario == FollowScenario.Solo
                ? this.L("pf.follower_name.tooltip_solo", "Empty = the local player.")
                : this.L("pf.follower_name.tooltip_coop", "Local co-op: enter each follower's character name."));
            if (ImGui.SmallButton(this.PluginText.Label("pf.debug_players", "Show players in area", "PFDbgBtn")))
            {
                this.Settings.ShowDebugWindow = true;
            }

            ImGui.SeparatorText(this.L("pf.section.control", "Control"));
            if (this.Settings.Scenario == FollowScenario.Solo)
            {
                this.DrawControlModeCombo();
            }

            if (this.Mode == FollowControlMode.VirtualGamepad)
            {
                this.DrawPadStatus();
                ImGui.SetNextItemWidth(200);
                ImGui.SliderFloat(this.PluginText.Label("pf.stick", "Stick deflection", "PFStick"), ref this.Settings.StickMagnitude, 0.2f, 1f, "%.2f");
                ImGui.Text(this.L("pf.interact_button", "Interact button"));
                ImGui.SameLine();
                DrawButtonCombo("##PFInteract", ref this.Settings.InteractButton);
            }
            else
            {
                ImGui.TextColored(ImGuiTheme.Warning, this.L(
                    "pf.mouse.warning",
                    "Mouse mode moves the real cursor; the game window must be in the foreground."));
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.click_radius", "Click radius (px)", "PFClickR"), ref this.Settings.ClickRadiusPx, 60, 600);
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.click_interval", "Click interval (ms)", "PFClickI"), ref this.Settings.ClickIntervalMs, 40, 1000);
                ImGui.Checkbox(this.PluginText.Label("pf.pause_panels", "Pause while chat / large panel is open", "PFPause"), ref this.Settings.PauseOnPanels);
            }

            ImGui.SeparatorText(this.L("pf.section.distance", "Distance (grid units)"));
            ImGui.SetNextItemWidth(200);
            ImGui.SliderInt(this.PluginText.Label("pf.start_dist", "Start following beyond", "PFStart"), ref this.Settings.StartFollowDistance, 5, 150);
            ImGui.SetNextItemWidth(200);
            ImGui.SliderInt(this.PluginText.Label("pf.stop_dist", "Stop within", "PFStop"), ref this.Settings.StopFollowDistance, 2, 150);
            this.Settings.StopFollowDistance = Math.Min(this.Settings.StopFollowDistance, this.Settings.StartFollowDistance);
            ImGui.Checkbox(this.PluginText.Label("pf.stuck", "Sidestep when stuck", "PFStuck"), ref this.Settings.EnableStuckRecovery);

            ImGui.SeparatorText(this.L("pf.section.path", "Pathfinding"));
            ImGui.Checkbox(this.PluginText.Label("pf.pathfinding", "Terrain pathfinding (Radar A*)", "PFPath"), ref this.Settings.EnablePathfinding);
            ImGuiHelper.ToolTip(this.L(
                "pf.pathfinding.tooltip",
                "Walks around walls using the area's walkable grid. Straight line is used when there is line of sight."));
            if (this.Settings.EnablePathfinding)
            {
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.repath_ms", "Re-path interval (ms)", "PFRepath"), ref this.Settings.RepathIntervalMs, 100, 3000);
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.repath_move", "Re-path when target moved (grid)", "PFRepathMove"), ref this.Settings.RepathTargetMove, 3, 100);
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.max_path", "Max path distance (grid)", "PFMaxPath"), ref this.Settings.MaxPathDistance, 200, 2500);
            }

            ImGui.SeparatorText(this.L("pf.section.transition", "Follow through transitions"));
            ImGui.Checkbox(this.PluginText.Label("pf.transition", "Follow leader through portals / area transitions", "PFTrans"), ref this.Settings.EnableTransitionFollow);
            if (this.Settings.EnableTransitionFollow)
            {
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.lost_ms", "Leader lost after (ms)", "PFLost"), ref this.Settings.LeaderLostMs, 100, 5000);
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.search_radius", "Transition search radius", "PFRadius"), ref this.Settings.TransitionSearchRadius, 10, 200);
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.interact_dist", "Interact distance", "PFIDist"), ref this.Settings.TransitionInteractDistance, 3, 60);
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.retry_ms", "Retry interval (ms)", "PFRetry"), ref this.Settings.TransitionRetryMs, 300, 5000);
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.max_attempts", "Max attempts", "PFMaxAtt"), ref this.Settings.TransitionMaxAttempts, 1, 20);
                ImGui.SetNextItemWidth(320);
                ImGui.InputText(this.PluginText.Label("pf.keywords", "Transition path keywords", "PFKw"), ref this.Settings.TransitionPathKeywords, 256);
                ImGuiHelper.ToolTip(this.L(
                    "pf.keywords.tooltip",
                    "Comma separated. Entities whose metadata path contains any of these (or that have a Transitionable component) count as transitions."));
            }

            if (this.Mode == FollowControlMode.VirtualGamepad)
            {
                this.DrawKeyMappingSettings();
            }

            ImGui.SeparatorText(this.L("pf.section.debug", "Debug"));
            ImGui.Checkbox(this.PluginText.Label("pf.draw_line", "Draw follow path", "PFLine"), ref this.Settings.DrawFollowLine);
            ImGui.Checkbox(this.PluginText.Label("pf.debug_window", "Show debug window", "PFDbg"), ref this.Settings.ShowDebugWindow);
        }

        private static bool TryGrid(Entity e, out Vector2 grid)
        {
            if (e.IsValid && e.TryGetComponent<Render>(out var r))
            {
                grid = new Vector2(r.GridPosition.X, r.GridPosition.Y);
                return true;
            }

            grid = default;
            return false;
        }

        private static string PlayerName(Entity e) =>
            e.TryGetComponent<Player>(out var p) ? p.Name : string.Empty;

        private static Vector2 Rotate(Vector2 v, float radians)
        {
            var c = MathF.Cos(radians);
            var s = MathF.Sin(radians);
            return new Vector2((v.X * c) - (v.Y * s), (v.X * s) + (v.Y * c));
        }

        private static IEnumerable<Entity> AllPlayers()
        {
            var area = Core.States.InGameStateObject.CurrentAreaInstance;
            if (area.Player.IsValid)
            {
                yield return area.Player;
            }

            foreach (var e in area.AwakeEntities.Values)
            {
                if (e.IsValid && e.EntityType == EntityTypes.Player && e.Address != area.Player.Address)
                {
                    yield return e;
                }
            }
        }

        private static Xbox360Button ResolveButton(string name)
        {
            foreach (var (n, b) in PadButtons)
            {
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                {
                    return b;
                }
            }

            return Xbox360Button.A;
        }

        private static void DrawButtonCombo(string id, ref string current)
        {
            ImGui.SetNextItemWidth(120);
            if (ImGui.BeginCombo(id, current))
            {
                foreach (var (n, _) in PadButtons)
                {
                    var selected = string.Equals(current, n, StringComparison.OrdinalIgnoreCase);
                    if (ImGui.Selectable(n, selected))
                    {
                        current = n;
                    }

                    if (selected)
                    {
                        ImGui.SetItemDefaultFocus();
                    }
                }

                ImGui.EndCombo();
            }
        }

        private static Vector2 GridToScreen(Vector2 grid, float height)
        {
            var area = Core.States.InGameStateObject.CurrentAreaInstance;
            return Core.States.InGameStateObject.CurrentWorldInstance.WorldToScreen(grid * area.WorldToGridConvertor, height);
        }

        private void MaintainPads(long now)
        {
            if (this.Mode == FollowControlMode.VirtualGamepad)
            {
                // Retry plugging pads at most every 3 s so a missing driver doesn't throw every frame.
                if (this.pads.Pads.Count != this.ActiveFollowerCount && now - this.lastPadAttemptMs >= 3000)
                {
                    this.lastPadAttemptMs = now;
                    this.pads.Ensure(this.ActiveFollowerCount);
                }
            }
            else if (this.pads.IsReady)
            {
                // Unplug virtual pads in mouse mode so they don't linger as ghost controllers.
                this.pads.Dispose();
            }

            if (this.activePad >= Math.Max(1, this.pads.Pads.Count))
            {
                this.activePad = 0;
            }
        }

        private bool KeyMappingLive =>
            this.Settings.EnableKeyMapping &&
            this.Mode == FollowControlMode.VirtualGamepad &&
            this.pads.IsReady &&
            this.capturingBinding < 0 &&
            Core.Process.Foreground &&
            !(Core.States.GameCurrentState == GameStateTypes.InGameState &&
              Core.States.InGameStateObject.GameUi.ChatParent.IsChatActive);

        private void PollKeyMapping(long now)
        {
            var count = this.pads.Pads.Count;
            if (count == 0)
            {
                return;
            }

            var buffer = this.manualBuffers[Math.Min(count, this.manualBuffers.Length) - 1];
            if (this.KeyMappingLive)
            {
                KeyMapper.Poll(this.Settings.KeyBindings, this.activePad, buffer);
            }
            else
            {
                Array.Clear(buffer);
            }

            for (var i = 0; i < buffer.Length && i < count; i++)
            {
                this.pads.Pads[i].SetManual(buffer[i], now, this.Settings.ManualOverrideMs);
            }
        }

        private void SetEnabled(bool enabled)
        {
            this.Settings.Enable = enabled;
            this.leaderSeen = false;
            this.globalStatus = string.Empty;
            foreach (var a in this.agents)
            {
                a.Reset();
                a.State = FollowState.Idle;
                a.Status = string.Empty;
                this.StopMoving(a);
            }
        }

        private void Update(long now)
        {
            foreach (var a in this.agents)
            {
                a.HaveLine = false;
            }

            if (!this.Settings.Enable)
            {
                return;
            }

            if (!this.CanRun(out var reason))
            {
                this.globalStatus = reason;
                foreach (var a in this.agents)
                {
                    this.Pause(a, reason);
                }

                return;
            }

            this.globalStatus = string.Empty;
            var area = Core.States.InGameStateObject.CurrentAreaInstance;
            if (area.AreaHash != this.lastAreaHash)
            {
                // New zone: start over.
                this.lastAreaHash = area.AreaHash;
                this.leaderSeen = false;
                foreach (var a in this.agents)
                {
                    a.Reset();
                }
            }

            Vector2 leaderGrid = default;
            var leaderFound = this.TryFindLeader(out var leader) && TryGrid(leader, out leaderGrid);
            if (leaderFound)
            {
                this.leaderSeen = true;
                this.leaderLastSeenMs = now;
                this.leaderLastGrid = leaderGrid;
            }

            var count = this.ActiveFollowerCount;
            for (var i = 0; i < this.agents.Length; i++)
            {
                var a = this.agents[i];
                if (i >= count)
                {
                    a.State = FollowState.Idle;
                    a.Status = string.Empty;
                    continue;
                }

                this.UpdateAgent(now, a, leaderFound ? leader : null, leaderGrid);
            }
        }

        private void UpdateAgent(long now, FollowerAgent a, Entity? leader, Vector2 leaderGrid)
        {
            if (this.Mode == FollowControlMode.VirtualGamepad && this.Settings.KeyMapPausesFollow &&
                this.pads.Get(a.Index) is { } pad && now < pad.ManualUntilMs)
            {
                // The keyboard is steering this character; don't fight it.
                pad.SetLeftStick(Vector2.Zero);
                a.Navigator.Reset();
                a.State = FollowState.Manual;
                a.Status = this.L("pf.status.manual", "Keyboard control.");
                return;
            }

            if (!this.TryFindFollower(a.Index, out var follower) || !TryGrid(follower, out var followerGrid))
            {
                this.Pause(a, this.F("pf.reason.no_follower", "Follower '{0}' not found.", this.FollowerLabel(a.Index)));
                return;
            }

            if (leader != null && follower.Address == leader.Address)
            {
                this.Pause(a, this.L("pf.reason.same", "Follower and leader are the same character."));
                return;
            }

            if (follower.TryGetComponent<Life>(out var life) && (!life.IsAlive || life.Health.Current <= 0))
            {
                this.Pause(a, this.L("pf.reason.follower_dead", "Follower is dead."));
                return;
            }

            a.FollowerGrid = followerGrid;
            a.FollowerZ = follower.TryGetComponent<Render>(out var fr) ? fr.WorldPosition.Z : 0f;

            if (leader != null)
            {
                a.TransitionId = 0;
                a.TransitionAttempts = 0;
                this.FollowLeader(now, a, follower, followerGrid, leaderGrid);
                return;
            }

            // Leader isn't in our entity list: either they took a transition or are out of range.
            if (this.Settings.EnableTransitionFollow && this.leaderSeen &&
                now - this.leaderLastSeenMs >= this.Settings.LeaderLostMs)
            {
                this.FollowThroughTransition(now, a, follower, followerGrid);
                return;
            }

            this.StopMoving(a);
            a.State = FollowState.WaitingForLeader;
            a.Status = this.F("pf.reason.no_leader", "Leader '{0}' not in this area.", this.EffectiveLeaderName);
        }

        private bool CanRun(out string reason)
        {
            if (Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                reason = this.L("pf.reason.not_ingame", "Not in game.");
                return false;
            }

            if (string.IsNullOrWhiteSpace(this.EffectiveLeaderName))
            {
                reason = this.L("pf.reason.no_leader_name", "Leader name is not set.");
                return false;
            }

            if (this.Mode == FollowControlMode.VirtualGamepad)
            {
                if (this.pads.Pads.Count != this.ActiveFollowerCount)
                {
                    reason = this.F("pf.reason.pad", "Virtual pad not ready: {0}", this.pads.Status);
                    return false;
                }
            }
            else
            {
                if (!Core.Process.Foreground)
                {
                    reason = this.L("pf.reason.foreground", "Game window is not in the foreground.");
                    return false;
                }

                var ui = Core.States.InGameStateObject.GameUi;
                if (this.Settings.PauseOnPanels && (ui.ChatParent.IsChatActive || ui.IsAnyLargePanelOpen))
                {
                    reason = this.L("pf.reason.panel", "Chat or a large panel is open.");
                    return false;
                }
            }

            reason = string.Empty;
            return true;
        }

        private void Pause(FollowerAgent a, string reason)
        {
            this.StopMoving(a);
            a.State = FollowState.Paused;
            a.Status = reason;
        }

        private bool TryFindFollower(int index, out Entity follower)
        {
            var area = Core.States.InGameStateObject.CurrentAreaInstance;
            var name = this.Settings.Followers[index].Name?.Trim() ?? string.Empty;
            if (name.Length == 0)
            {
                follower = area.Player;
                return index == 0 && this.Settings.Scenario == FollowScenario.Solo && follower.IsValid;
            }

            foreach (var p in AllPlayers())
            {
                if (string.Equals(PlayerName(p), name, StringComparison.Ordinal))
                {
                    follower = p;
                    return true;
                }
            }

            follower = area.Player;
            return false;
        }

        private bool TryFindLeader([NotNullWhen(true)] out Entity? leader)
        {
            var name = this.EffectiveLeaderName;
            foreach (var p in AllPlayers())
            {
                if (string.Equals(PlayerName(p), name, StringComparison.Ordinal))
                {
                    leader = p;
                    return true;
                }
            }

            leader = null;
            return false;
        }

        private string FollowerLabel(int index)
        {
            var name = this.Settings.Followers[index].Name;
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }

            return index == 0 && this.Settings.Scenario == FollowScenario.Solo
                ? this.L("pf.local_player", "local player")
                : this.F("pf.unnamed", "follower {0} (no name)", index + 1);
        }

        private void FollowLeader(long now, FollowerAgent a, Entity follower, Vector2 followerGrid, Vector2 leaderGrid)
        {
            var dist = Vector2.Distance(followerGrid, leaderGrid);
            var moving = a.State == FollowState.Following;
            var shouldMove = moving ? dist > this.Settings.StopFollowDistance : dist > this.Settings.StartFollowDistance;

            if (!shouldMove)
            {
                this.StopMoving(a);
                a.State = FollowState.InRange;
                a.Status = this.F("pf.status.in_range", "In range ({0:0}).", dist);
                return;
            }

            a.State = FollowState.Following;
            a.Status = this.F("pf.status.following", "Following, distance {0:0}.", dist);
            this.NavigateTo(now, a, follower, followerGrid, leaderGrid);
        }

        private void FollowThroughTransition(long now, FollowerAgent a, Entity follower, Vector2 followerGrid)
        {
            if (a.TransitionId == 0)
            {
                if (!this.TryFindTransition(this.leaderLastGrid, out var t, out var tGrid))
                {
                    this.StopMoving(a);
                    a.State = FollowState.WaitingForLeader;
                    a.Status = this.L("pf.status.no_transition", "Leader vanished, no transition nearby. Waiting.");
                    return;
                }

                a.TransitionId = t.Id;
                a.TransitionGrid = tGrid;
                a.TransitionAttempts = 0;
                a.LastInteractMs = 0;
                a.Navigator.Reset();
            }

            if (a.TransitionAttempts >= this.Settings.TransitionMaxAttempts)
            {
                this.StopMoving(a);
                a.State = FollowState.WaitingForLeader;
                a.Status = this.L("pf.status.transition_failed", "Could not use the transition. Waiting.");
                return;
            }

            a.State = FollowState.GoingToTransition;
            var transition = this.FindEntityById(a.TransitionId);
            if (transition != null)
            {
                TryGrid(transition, out a.TransitionGrid);
            }

            var dist = Vector2.Distance(followerGrid, a.TransitionGrid);
            if (transition == null || dist > this.Settings.TransitionInteractDistance)
            {
                a.Status = this.F("pf.status.to_transition_dist", "Walking to transition ({0:0}).", dist);
                this.NavigateTo(now, a, follower, followerGrid, a.TransitionGrid);
                return;
            }

            this.StopMoving(a);
            if (now - a.LastInteractMs < this.Settings.TransitionRetryMs)
            {
                return;
            }

            a.LastInteractMs = now;
            a.TransitionAttempts++;
            a.Status = this.F("pf.status.interact", "Using transition (attempt {0}).", a.TransitionAttempts);
            this.Interact(a, follower, transition);
        }

        private bool TryFindTransition(Vector2 nearGrid, out Entity transition, out Vector2 grid)
        {
            var keywords = this.Settings.TransitionPathKeywords
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            Entity? best = null;
            var bestGrid = default(Vector2);
            var bestDist = float.MaxValue;
            foreach (var e in Core.States.InGameStateObject.CurrentAreaInstance.AwakeEntities.Values)
            {
                if (!e.IsValid || !TryGrid(e, out var g))
                {
                    continue;
                }

                var d = Vector2.Distance(g, nearGrid);
                if (d > this.Settings.TransitionSearchRadius || d >= bestDist)
                {
                    continue;
                }

                if (!this.IsTransition(e, keywords))
                {
                    continue;
                }

                if (e.TryGetComponent<Targetable>(out var targetable, false) && !targetable.IsTargetable)
                {
                    continue;
                }

                best = e;
                bestGrid = g;
                bestDist = d;
            }

            transition = best!;
            grid = bestGrid;
            return best != null;
        }

        private bool IsTransition(Entity e, string[] keywords)
        {
            var path = e.Path ?? string.Empty;
            return e.TryGetComponent<Transitionable>(out _, false) ||
                   keywords.Any(k => path.Contains(k, StringComparison.OrdinalIgnoreCase));
        }

        private Entity? FindEntityById(uint id)
        {
            foreach (var e in Core.States.InGameStateObject.CurrentAreaInstance.AwakeEntities.Values)
            {
                if (e.IsValid && e.Id == id)
                {
                    return e;
                }
            }

            return null;
        }

        /// <summary>
        ///     Moves towards a grid target, going around terrain via A* when there's no line of sight.
        /// </summary>
        private void NavigateTo(long now, FollowerAgent a, Entity follower, Vector2 followerGrid, Vector2 targetGrid)
        {
            var waypoint = targetGrid;
            if (this.Settings.EnablePathfinding)
            {
                waypoint = a.Navigator.NextWaypoint(
                    now,
                    Core.States.InGameStateObject.CurrentAreaInstance,
                    followerGrid,
                    targetGrid,
                    this.Settings.RepathIntervalMs,
                    this.Settings.RepathTargetMove,
                    this.Settings.MaxPathDistance);
            }

            if (!follower.TryGetComponent<Render>(out var fr))
            {
                return;
            }

            // Steer in screen space so camera rotation / isometric projection is handled for free.
            var world = Core.States.InGameStateObject.CurrentWorldInstance;
            var fs = world.WorldToScreen(fr.WorldPosition, fr.WorldPosition.Z);
            var ts = GridToScreen(waypoint, fr.WorldPosition.Z);
            var delta = ts - fs;
            if (delta.LengthSquared() < 1f)
            {
                this.StopMoving(a);
                return;
            }

            var dir = this.ApplyStuckRecovery(now, a, followerGrid, Vector2.Normalize(delta));
            a.HaveLine = true;
            a.LineFrom = fs;
            a.LineTo = GridToScreen(targetGrid, fr.WorldPosition.Z);

            if (this.Mode == FollowControlMode.VirtualGamepad)
            {
                // Screen Y grows downward, stick Y grows upward.
                var stick = new Vector2(dir.X, -dir.Y) * Math.Clamp(this.Settings.StickMagnitude, 0.2f, 1f);
                this.pads.Get(a.Index)?.SetLeftStick(stick);
                return;
            }

            if (now - this.lastClickMs < this.Settings.ClickIntervalMs)
            {
                return;
            }

            this.lastClickMs = now;
            var reach = MathF.Min(delta.Length(), this.Settings.ClickRadiusPx);
            this.ClickScreen(fs + (dir * reach));
        }

        private Vector2 ApplyStuckRecovery(long now, FollowerAgent a, Vector2 followerGrid, Vector2 dir)
        {
            if (!this.Settings.EnableStuckRecovery)
            {
                return dir;
            }

            if (now < a.SidestepUntilMs)
            {
                return Rotate(dir, a.SidestepAngle);
            }

            if (a.StuckRefMs == 0)
            {
                a.StuckRefGrid = followerGrid;
                a.StuckRefMs = now;
                return dir;
            }

            if (now - a.StuckRefMs < StuckCheckMs)
            {
                return dir;
            }

            var moved = Vector2.Distance(followerGrid, a.StuckRefGrid);
            a.StuckRefGrid = followerGrid;
            a.StuckRefMs = now;
            if (moved >= StuckMinGridMove)
            {
                return dir;
            }

            // Stuck: force a fresh path and alternate left / right 70 degree sidesteps.
            a.Navigator.Reset();
            a.SidestepLeft = !a.SidestepLeft;
            a.SidestepAngle = (a.SidestepLeft ? -1f : 1f) * (70f * MathF.PI / 180f);
            a.SidestepUntilMs = now + SidestepMs;
            return Rotate(dir, a.SidestepAngle);
        }

        private void Interact(FollowerAgent a, Entity follower, Entity transition)
        {
            if (this.Mode == FollowControlMode.VirtualGamepad)
            {
                var pad = this.pads.Get(a.Index);

                // Controller interaction targets what the character faces: nudge towards it first.
                if (follower.TryGetComponent<Render>(out var fr) && transition.TryGetComponent<Render>(out var tr))
                {
                    var world = Core.States.InGameStateObject.CurrentWorldInstance;
                    var d = world.WorldToScreen(tr.WorldPosition, tr.WorldPosition.Z) -
                            world.WorldToScreen(fr.WorldPosition, fr.WorldPosition.Z);
                    if (d.LengthSquared() > 1f)
                    {
                        d = Vector2.Normalize(d) * 0.3f;
                        pad?.SetLeftStick(new Vector2(d.X, -d.Y));
                    }
                }

                pad?.Press(ResolveButton(this.Settings.InteractButton), this.Settings.ButtonHoldMs);
                return;
            }

            if (transition.TryGetComponent<Render>(out var r))
            {
                var p = Core.States.InGameStateObject.CurrentWorldInstance.WorldToScreen(r.WorldPosition, r.WorldPosition.Z);
                this.ClickScreen(p);
            }
        }

        private void ClickScreen(Vector2 gamePoint)
        {
            var wa = Core.Process.WindowArea;
            var m = this.Settings.ScreenMarginPx;
            var x = Math.Clamp(gamePoint.X, m, Math.Max(m, wa.Width - m));
            var y = Math.Clamp(gamePoint.Y, m, Math.Max(m, wa.Height - m));
            MouseInput.ClickAt(wa.X + (int)x, wa.Y + (int)y);
        }

        private void StopMoving(FollowerAgent a)
        {
            a.SidestepUntilMs = 0;
            a.StuckRefMs = 0;
            if (this.Mode == FollowControlMode.VirtualGamepad)
            {
                try
                {
                    this.pads.Get(a.Index)?.SetLeftStick(Vector2.Zero);
                }
                catch
                {
                }
            }
        }

        private void DrawOverlay()
        {
            var dl = ImGui.GetBackgroundDrawList();
            for (var i = 0; i < this.ActiveFollowerCount; i++)
            {
                var a = this.agents[i];
                if (!a.HaveLine)
                {
                    continue;
                }

                var col = a.State == FollowState.GoingToTransition ? 0xFF00A5FFu : AgentColors[i % AgentColors.Length];
                var path = this.Settings.EnablePathfinding ? a.Navigator.CurrentPath : null;
                if (path != null && path.Count > 1)
                {
                    var prev = a.LineFrom;
                    for (var p = a.Navigator.CurrentIndex; p < path.Count; p++)
                    {
                        var s = GridToScreen(path[p], a.FollowerZ);
                        dl.AddLine(prev, s, col, 2f);
                        prev = s;
                    }

                    dl.AddCircle(prev, 8f, col, 16, 2f);
                }
                else
                {
                    dl.AddLine(a.LineFrom, a.LineTo, col, 2f);
                    dl.AddCircle(a.LineTo, 8f, col, 16, 2f);
                }
            }
        }

        private string PadLabel(int index) =>
            this.F("pf.keymap.pad_label", "Pad {0} ({1})", index + 1, this.FollowerLabel(index));

        private void DrawActivePadOverlay()
        {
            if (!this.Settings.EnableKeyMapping || !this.Settings.ShowActivePadOverlay ||
                this.Mode != FollowControlMode.VirtualGamepad || !this.pads.IsReady ||
                Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                return;
            }

            var text = this.F("pf.keymap.overlay", "Keyboard -> {0}", this.PadLabel(this.activePad));
            if (!this.KeyMappingLive)
            {
                text += "  " + this.L("pf.keymap.overlay_off", "(inactive)");
            }

            var col = AgentColors[this.activePad % AgentColors.Length];
            var dl = ImGui.GetBackgroundDrawList();
            var pos = new Vector2(Core.Process.WindowArea.Width * 0.5f - 120f, 8f);
            dl.AddPlate(pos - new Vector2(6, 3), pos + ImGui.CalcTextSize(text) + new Vector2(6, 3), 0xAA000000u);
            dl.AddLabel(pos, col, text);
        }

        private void DrawKeyMappingSettings()
        {
            ImGui.SeparatorText(this.L("pf.section.keymap", "Keyboard -> virtual pad"));
            ImGui.Checkbox(this.PluginText.Label("pf.keymap.enable", "Enable keyboard mapping", "PFKmEnable"), ref this.Settings.EnableKeyMapping);
            ImGuiHelper.ToolTip(this.L(
                "pf.keymap.enable.tooltip",
                "Mapped keys drive the virtual pads while the game window is focused and chat is closed.\n" +
                "Works whether or not following is enabled. Keys still reach the game as keyboard input\n" +
                "(PoE2 ignores the keyboard in controller mode)."));
            if (!this.Settings.EnableKeyMapping)
            {
                return;
            }

            if (this.pads.Pads.Count > 1)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.Text(this.L("pf.keymap.switch_key", "Switch active pad"));
                ImGui.SameLine();
                ImGuiHelper.NonContinuousEnumComboBox("##PFSwitchPad", ref this.Settings.SwitchPadKey);
                ImGui.SameLine();
                ImGui.TextColored(ImGuiTheme.Success, this.F("pf.keymap.active", "Active: {0}", this.PadLabel(this.activePad)));
            }

            ImGui.Checkbox(this.PluginText.Label("pf.keymap.pause_follow", "Keyboard movement pauses auto-follow on that pad", "PFKmPause"), ref this.Settings.KeyMapPausesFollow);
            if (this.Settings.KeyMapPausesFollow)
            {
                ImGui.SetNextItemWidth(200);
                ImGui.SliderInt(this.PluginText.Label("pf.keymap.resume_ms", "Resume auto-follow after (ms)", "PFKmResume"), ref this.Settings.ManualOverrideMs, 0, 10000);
            }

            ImGui.Checkbox(this.PluginText.Label("pf.keymap.overlay_show", "Show active pad on screen", "PFKmOverlay"), ref this.Settings.ShowActivePadOverlay);
            ImGui.TextDisabled(this.L(
                "pf.keymap.target_hint",
                "Target: Active = pad chosen with the switch key; Pad 1 / Pad 2 = fixed; Both = every pad at once."));

            var bindings = this.Settings.KeyBindings;
            var removeAt = -1;
            if (ImGui.BeginTable("##PFKeyMap", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            {
                ImGui.TableSetupColumn(this.L("pf.keymap.col.on", "On"));
                ImGui.TableSetupColumn(this.L("pf.keymap.col.key", "Key"));
                ImGui.TableSetupColumn(this.L("pf.keymap.col.output", "Pad input"));
                ImGui.TableSetupColumn(this.L("pf.keymap.col.target", "Target"));
                ImGui.TableSetupColumn(string.Empty);
                ImGui.TableHeadersRow();

                for (var i = 0; i < bindings.Count; i++)
                {
                    var b = bindings[i];
                    ImGui.PushID(i);
                    ImGui.TableNextRow();

                    ImGui.TableNextColumn();
                    ImGui.Checkbox("##on", ref b.Enabled);

                    ImGui.TableNextColumn();
                    if (this.capturingBinding == i)
                    {
                        ImGui.TextColored(ImGuiTheme.Warning, this.L("pf.keymap.press_key", "Press a key... (Esc = cancel)"));
                        if (KeyMapper.FirstKeyDown() is { } pressed)
                        {
                            if (pressed != VK.ESCAPE)
                            {
                                b.Key = pressed;
                            }

                            this.capturingBinding = -1;
                        }
                    }
                    else
                    {
                        if (ImGui.Button($"{b.Key}##key", new Vector2(110, 0)))
                        {
                            this.capturingBinding = i;
                        }

                        ImGuiHelper.ToolTip(this.L("pf.keymap.click_to_bind", "Click, then press the key to bind."));
                    }

                    ImGui.TableNextColumn();
                    ImGui.SetNextItemWidth(130);
                    DrawPlainEnumCombo("##out", ref b.Output, o => o.ToString());

                    ImGui.TableNextColumn();
                    ImGui.SetNextItemWidth(110);
                    DrawPlainEnumCombo("##tgt", ref b.Target, this.TargetLabel);

                    ImGui.TableNextColumn();
                    if (ImGui.SmallButton("X"))
                    {
                        removeAt = i;
                    }

                    ImGui.PopID();
                }

                ImGui.EndTable();
            }

            if (removeAt >= 0)
            {
                bindings.RemoveAt(removeAt);
                this.capturingBinding = -1;
            }

            if (ImGui.Button(this.PluginText.Label("pf.keymap.add", "Add binding", "PFKmAdd")))
            {
                bindings.Add(new KeyBinding { Key = 0, Output = PadOutput.A });
                this.capturingBinding = bindings.Count - 1;
            }

            ImGui.SameLine();
            if (ImGui.Button(this.PluginText.Label("pf.keymap.reset", "Reset to defaults", "PFKmReset")))
            {
                this.Settings.KeyBindings = KeyMapper.DefaultBindings();
                this.capturingBinding = -1;
            }

            if (this.capturingBinding >= 0 && !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            {
                // Settings window lost focus while capturing; give up so the mapping goes live again.
                this.capturingBinding = -1;
            }
        }

        private static void DrawPlainEnumCombo<T>(string id, ref T value, Func<T, string> label)
            where T : struct, Enum
        {
            if (ImGui.BeginCombo(id, label(value)))
            {
                foreach (var v in Enum.GetValues<T>())
                {
                    var selected = EqualityComparer<T>.Default.Equals(v, value);
                    if (ImGui.Selectable(label(v), selected))
                    {
                        value = v;
                    }

                    if (selected)
                    {
                        ImGui.SetItemDefaultFocus();
                    }
                }

                ImGui.EndCombo();
            }
        }

        private string TargetLabel(PadTarget t) => t switch
        {
            PadTarget.Active => this.L("pf.keymap.target.active", "Active"),
            PadTarget.Pad1 => this.L("pf.keymap.target.pad1", "Pad 1"),
            PadTarget.Pad2 => this.L("pf.keymap.target.pad2", "Pad 2"),
            PadTarget.Both => this.L("pf.keymap.target.both", "Both"),
            _ => t.ToString(),
        };

        private void DrawPadStatus()
        {
            if (!VirtualPadManager.IsViGEmBusInstalled())
            {
                ImGui.TextColored(ImGuiTheme.Danger, this.L("pf.vigem.missing", "ViGEmBus driver not installed."));
                ImGui.SameLine();
                if (ImGui.SmallButton(this.L("pf.vigem.download", "[Download]")))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "https://github.com/ViGEm/ViGEmBus/releases") { UseShellExecute = true });
                }

                return;
            }

            if (!this.pads.IsReady)
            {
                ImGui.TextColored(ImGuiTheme.Danger, this.F("pf.vigem.failed", "Virtual pad error: {0}", this.pads.Status));
                return;
            }

            for (var i = 0; i < this.pads.Pads.Count; i++)
            {
                var pad = this.pads.Pads[i];
                ImGui.Text(this.F("pf.vigem.follower_slot", "Follower {0} pad: XInput slot {1}", i + 1, pad.UserIndex + 1));
                ImGui.SameLine();
                if (ImGui.SmallButton(this.PluginText.Label("pf.vigem.test", "Test", $"PFTest{i}")))
                {
                    pad.Press(ResolveButton(this.Settings.InteractButton), 150);
                }
            }

            if (ImGui.SmallButton(this.PluginText.Label("pf.vigem.replug", "Re-plug pads", "PFReplug")))
            {
                this.pads.Dispose();
                this.lastPadAttemptMs = -10000;
            }
        }

        private void DrawDebugWindow()
        {
            ImGui.SetNextWindowSize(new Vector2(520, 380), ImGuiCond.FirstUseEver);
            if (UiWindow.Begin(this.PluginText.Title("pf.debug.title", "PartyFollower Debug", "PFDebugWindow"), ref this.Settings.ShowDebugWindow))
            {
                ImGui.Text($"Leader: '{this.EffectiveLeaderName}'  Area: {Core.States.InGameStateObject.CurrentAreaInstance.AreaHash}");
                if (!string.IsNullOrEmpty(this.globalStatus))
                {
                    ImGui.TextWrapped(this.globalStatus);
                }

                for (var i = 0; i < this.ActiveFollowerCount; i++)
                {
                    var a = this.agents[i];
                    ImGui.Text($"#{i + 1} '{this.FollowerLabel(i)}': {this.StateLabel(a.State)}  {a.Status}");
                    var path = a.Navigator.CurrentPath;
                    ImGui.TextDisabled($"    path {(path == null ? "direct" : $"{a.Navigator.CurrentIndex}/{path.Count}")}" +
                                       $"{(a.Navigator.LastSearchFailed ? "  (A* failed)" : string.Empty)}" +
                                       $"{(a.State == FollowState.GoingToTransition ? $"  transition {a.TransitionId} x{a.TransitionAttempts}" : string.Empty)}");
                }

                ImGui.SeparatorText(this.L("pf.debug.players", "Players in area (click to assign)"));
                if (Core.States.GameCurrentState == GameStateTypes.InGameState)
                {
                    foreach (var p in AllPlayers().ToList())
                    {
                        var name = PlayerName(p);
                        TryGrid(p, out var g);
                        ImGui.Text($"{name}  [{p.EntitySubtype}]  grid ({g.X:0}, {g.Y:0})");
                        ImGui.SameLine();
                        if (ImGui.SmallButton($"{this.L("pf.debug.set_leader", "Leader")}##L{p.Id}"))
                        {
                            this.Settings.LeaderName = name;
                        }

                        for (var i = 0; i < PartyFollowerSettings.MaxFollowers; i++)
                        {
                            ImGui.SameLine();
                            if (ImGui.SmallButton($"{this.F("pf.debug.set_follower", "Follower {0}", i + 1)}##F{i}_{p.Id}"))
                            {
                                this.Settings.Followers[i].Name = name;
                            }
                        }
                    }

                    if (this.leaderSeen && ImGui.TreeNode(this.L("pf.debug.transitions", "Transitions near leader's last position")))
                    {
                        var keywords = this.Settings.TransitionPathKeywords
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        foreach (var e in Core.States.InGameStateObject.CurrentAreaInstance.AwakeEntities.Values)
                        {
                            if (e.IsValid && TryGrid(e, out var g) && this.IsTransition(e, keywords))
                            {
                                ImGui.Text($"{Vector2.Distance(g, this.leaderLastGrid):0}  {e.Path}");
                            }
                        }

                        ImGui.TreePop();
                    }
                }
            }

            ImGui.End();
        }

        private void DrawScenarioCombo()
        {
            ImGui.SetNextItemWidth(360);
            if (ImGui.BeginCombo("##PFScenario", this.ScenarioLabel(this.Settings.Scenario)))
            {
                foreach (var v in Enum.GetValues<FollowScenario>())
                {
                    var selected = v == this.Settings.Scenario;
                    if (ImGui.Selectable(this.ScenarioLabel(v), selected) && !selected)
                    {
                        this.Settings.Scenario = v;
                        this.SetEnabled(false);
                    }

                    if (selected)
                    {
                        ImGui.SetItemDefaultFocus();
                    }
                }

                ImGui.EndCombo();
            }
        }

        private string ScenarioLabel(FollowScenario s) => s switch
        {
            FollowScenario.CoopRealLeader => this.L("pf.scenario.coop_real", "Local co-op: real-controller leader + GH follower"),
            FollowScenario.CoopRemoteLeader => this.L("pf.scenario.coop_remote", "Local co-op: GH drives both characters, leader on another PC"),
            FollowScenario.Solo => this.L("pf.scenario.solo", "Solo: GH follows a leader on another PC"),
            _ => s.ToString(),
        };

        private string ScenarioHint(FollowScenario s) => s switch
        {
            FollowScenario.CoopRealLeader => this.L(
                "pf.scenario.coop_real.hint",
                "Leader = P1 with the real controller (plug it in first). One virtual pad is added as P2 for the follower."),
            FollowScenario.CoopRemoteLeader => this.L(
                "pf.scenario.coop_remote.hint",
                "Two virtual pads: pad 1 = P1 = follower 1, pad 2 = P2 = follower 2. Unplug / hide (HidHide) real controllers.\nThe leader is a party member playing on another PC."),
            FollowScenario.Solo => this.L(
                "pf.scenario.solo.hint",
                "Your only character follows a party member on another PC, via a virtual pad or mouse clicks."),
            _ => string.Empty,
        };

        private void DrawControlModeCombo()
        {
            ImGui.AlignTextToFramePadding();
            ImGui.Text(this.L("pf.control_mode", "Control mode"));
            ImGui.SameLine();
            ImGui.SetNextItemWidth(220);
            if (ImGui.BeginCombo("##PFMode", this.ControlModeLabel(this.Settings.ControlMode)))
            {
                foreach (var v in Enum.GetValues<FollowControlMode>())
                {
                    var selected = v == this.Settings.ControlMode;
                    if (ImGui.Selectable(this.ControlModeLabel(v), selected))
                    {
                        this.Settings.ControlMode = v;
                    }

                    if (selected)
                    {
                        ImGui.SetItemDefaultFocus();
                    }
                }

                ImGui.EndCombo();
            }
        }

        private string ControlModeLabel(FollowControlMode m) => m switch
        {
            FollowControlMode.VirtualGamepad => this.L("pf.mode.gamepad", "Virtual gamepad"),
            FollowControlMode.MouseClick => this.L("pf.mode.mouse", "Mouse click"),
            _ => m.ToString(),
        };

        private string StateLabel(FollowState s) => s switch
        {
            FollowState.Idle => this.L("pf.state.idle", "Idle"),
            FollowState.Following => this.L("pf.state.following", "Following"),
            FollowState.InRange => this.L("pf.state.in_range", "In range"),
            FollowState.WaitingForLeader => this.L("pf.state.waiting", "Waiting for leader"),
            FollowState.GoingToTransition => this.L("pf.state.transition", "Following through transition"),
            FollowState.Paused => this.L("pf.state.paused", "Paused"),
            FollowState.Manual => this.L("pf.state.manual", "Manual (keyboard)"),
            _ => s.ToString(),
        };
    }
}

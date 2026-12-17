// <copyright file="FollowNavigator.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PartyFollower
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using System.Threading.Tasks;
    using GameHelper.RemoteObjects.States.InGameStateObjects;
    using Radar;

    /// <summary>
    ///     Terrain-aware waypoint provider built on Radar's A* <see cref="Pathfinder" /> and
    ///     <see cref="LineWalker" /> (source-linked from Plugins/Radar). A* runs on a worker
    ///     task; the render thread only reads the finished path.
    /// </summary>
    internal sealed class FollowNavigator
    {
        private const float WaypointReach = 4f;
        private const int LookAheadPoints = 6;

        private List<Vector2>? path;
        private Vector2 pathTarget = new(float.NaN);
        private int index;
        private Task<List<Vector2>?>? job;
        private Vector2 jobTarget;
        private long nextRepathMs;

        /// <summary>Current path for drawing (grid space), or null when walking straight.</summary>
        public IReadOnlyList<Vector2>? CurrentPath => this.path;

        public int CurrentIndex => this.index;

        public bool LastSearchFailed { get; private set; }

        public void Reset()
        {
            this.path = null;
            this.pathTarget = new Vector2(float.NaN);
            this.index = 0;
            this.job = null;
            this.nextRepathMs = 0;
            this.LastSearchFailed = false;
        }

        /// <summary>
        ///     Returns the grid point the follower should currently steer at.
        /// </summary>
        public Vector2 NextWaypoint(
            long now,
            AreaInstance area,
            Vector2 from,
            Vector2 to,
            int repathIntervalMs,
            float repathTargetMove,
            float maxDistance)
        {
            var walkable = area.GridWalkableData;
            var bytesPerRow = area.TerrainMetadata.BytesPerRow;
            if (walkable == null || walkable.Length == 0 || bytesPerRow <= 0)
            {
                this.path = null;
                return to;
            }

            var doors = LineWalker.BuildDoorOverrideMap(area);

            // Direct line of sight: no A* needed.
            if (LineWalker.CheckLine(walkable, bytesPerRow, from, to, doors).IsClear)
            {
                this.path = null;
                this.LastSearchFailed = false;
                return to;
            }

            // Collect a finished search.
            if (this.job is { IsCompleted: true } done)
            {
                var result = done.IsCompletedSuccessfully ? done.Result : null;
                this.job = null;
                this.LastSearchFailed = result == null || result.Count == 0;
                if (!this.LastSearchFailed)
                {
                    this.path = result;
                    this.pathTarget = this.jobTarget;
                    this.index = 0;
                }
            }

            var targetMoved = this.path == null || Vector2.Distance(this.pathTarget, to) > repathTargetMove;
            if (this.job == null && (targetMoved || now >= this.nextRepathMs))
            {
                this.nextRepathMs = now + repathIntervalMs;
                this.jobTarget = to;
                var start = from;
                this.job = Task.Run(() => Pathfinder.FindPath(walkable, bytesPerRow, start, to, doors, maxDistance: maxDistance));
            }

            if (this.path == null || this.path.Count == 0)
            {
                // No path yet (or none exists): steer straight; stuck recovery takes over.
                return to;
            }

            // Drop waypoints we've reached.
            while (this.index < this.path.Count - 1 && Vector2.Distance(from, this.path[this.index]) < WaypointReach)
            {
                this.index++;
            }

            // Skip ahead to the farthest waypoint that's in line of sight (bounded lookahead).
            var last = Math.Min(this.path.Count - 1, this.index + LookAheadPoints);
            for (var i = last; i > this.index; i--)
            {
                if (LineWalker.CheckLine(walkable, bytesPerRow, from, this.path[i], doors).IsClear)
                {
                    this.index = i;
                    break;
                }
            }

            return this.path[this.index];
        }
    }
}

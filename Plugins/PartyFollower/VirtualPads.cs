// <copyright file="VirtualPads.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PartyFollower
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using Microsoft.Win32;
    using Nefarius.ViGEm.Client;
    using Nefarius.ViGEm.Client.Targets;
    using Nefarius.ViGEm.Client.Targets.Xbox360;

    /// <summary>
    ///     One ViGEm virtual Xbox 360 controller. Auto-follow output and keyboard-mapped
    ///     (manual) output are merged in <see cref="Tick" /> and submitted once, only when
    ///     the resulting report changed.
    /// </summary>
    internal sealed class VirtualPad
    {
        private readonly IXbox360Controller controller;

        private Vector2 autoStick;
        private ManualPadState manual;
        private ushort pulseMask;
        private long pulseUntilMs;

        private bool hasLast;
        private (short Lx, short Ly, short Rx, short Ry, ushort Buttons, byte Lt, byte Rt) last;

        public VirtualPad(ViGEmClient client)
        {
            this.controller = client.CreateXbox360Controller();
            this.controller.Connect();
        }

        /// <summary>XInput slot (0-3) Windows assigned to this pad, or -1 if unknown.</summary>
        public int UserIndex
        {
            get
            {
                try
                {
                    return this.controller.UserIndex;
                }
                catch
                {
                    return -1;
                }
            }
        }

        /// <summary>Until when the keyboard owns this pad's movement (auto-follow yields).</summary>
        public long ManualUntilMs { get; private set; }

        public bool HasManualInput => this.manual.Any;

        /// <summary>Auto-follow left stick. x right = +1, y up = +1.</summary>
        public void SetLeftStick(Vector2 v)
        {
            this.autoStick = Vector2.Clamp(v, new Vector2(-1f), new Vector2(1f));
        }

        /// <summary>Keyboard-mapped state for this frame.</summary>
        public void SetManual(in ManualPadState state, long now, int overrideMs)
        {
            this.manual = state;
            if (state.StickActive)
            {
                this.ManualUntilMs = now + Math.Max(0, overrideMs);
            }
        }

        /// <summary>Taps a button (auto-follow interact); released by <see cref="Tick" /> after holdMs.</summary>
        public void Press(Xbox360Button button, int holdMs)
        {
            if (this.pulseMask != 0)
            {
                return;
            }

            this.pulseMask = button.Value;
            this.pulseUntilMs = Environment.TickCount64 + Math.Max(16, holdMs);
        }

        /// <summary>Merges auto + manual state and submits a report if anything changed.</summary>
        public void Tick(long now)
        {
            if (this.pulseMask != 0 && now >= this.pulseUntilMs)
            {
                this.pulseMask = 0;
            }

            // Keyboard stick wins over auto-follow; buttons are OR-ed.
            var left = this.manual.StickActive ? this.manual.Left : this.autoStick;
            var report = (
                ToAxis(left.X),
                ToAxis(left.Y),
                ToAxis(this.manual.Right.X),
                ToAxis(this.manual.Right.Y),
                (ushort)(this.manual.Buttons | this.pulseMask),
                this.manual.LT ? byte.MaxValue : (byte)0,
                this.manual.RT ? byte.MaxValue : (byte)0);

            if (this.hasLast && report == this.last)
            {
                return;
            }

            this.hasLast = true;
            this.last = report;
            this.controller.SetAxisValue(Xbox360Axis.LeftThumbX, report.Item1);
            this.controller.SetAxisValue(Xbox360Axis.LeftThumbY, report.Item2);
            this.controller.SetAxisValue(Xbox360Axis.RightThumbX, report.Item3);
            this.controller.SetAxisValue(Xbox360Axis.RightThumbY, report.Item4);
            this.controller.SetButtonsFull(report.Item5);
            this.controller.SetSliderValue(Xbox360Slider.LeftTrigger, report.Item6);
            this.controller.SetSliderValue(Xbox360Slider.RightTrigger, report.Item7);
            this.controller.SubmitReport();
        }

        public void Neutral()
        {
            this.autoStick = Vector2.Zero;
            this.manual = default;
            this.pulseMask = 0;
            this.ManualUntilMs = 0;
        }

        public void Disconnect()
        {
            try
            {
                this.controller.Disconnect();
            }
            catch
            {
            }
        }

        private static short ToAxis(float v) => (short)(Math.Clamp(v, -1f, 1f) * short.MaxValue);
    }

    /// <summary>
    ///     Owns the ViGEm client and one virtual pad per follower. The leader uses a real
    ///     controller, which should already be plugged in (P1); virtual pads are plugged in
    ///     follower order so follower 1 = next slot, follower 2 = the one after.
    /// </summary>
    internal sealed class VirtualPadManager : IDisposable
    {
        private readonly List<VirtualPad> pads = new();
        private ViGEmClient? client;

        public IReadOnlyList<VirtualPad> Pads => this.pads;

        public string Status { get; private set; } = string.Empty;

        public bool IsReady => this.pads.Count > 0;

        public static bool IsViGEmBusInstalled()
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ViGEmBus");
                return key != null;
            }
            catch
            {
                return false;
            }
        }

        public VirtualPad? Get(int index) => index >= 0 && index < this.pads.Count ? this.pads[index] : null;

        /// <summary>Makes sure exactly <paramref name="count" /> pads are plugged in.</summary>
        public void Ensure(int count)
        {
            if (this.pads.Count == count)
            {
                return;
            }

            this.Dispose();
            try
            {
                this.client = new ViGEmClient();
                for (var i = 0; i < count; i++)
                {
                    this.pads.Add(new VirtualPad(this.client));
                }

                this.Status = "OK";
            }
            catch (Exception ex)
            {
                this.Dispose();
                this.Status = ex.Message;
            }
        }

        public void Tick(long now)
        {
            foreach (var p in this.pads)
            {
                p.Tick(now);
            }
        }

        public void Dispose()
        {
            foreach (var p in this.pads)
            {
                p.Disconnect();
            }

            this.pads.Clear();
            try
            {
                this.client?.Dispose();
            }
            catch
            {
            }

            this.client = null;
        }
    }
}

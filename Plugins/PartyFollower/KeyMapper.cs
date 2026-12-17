// <copyright file="KeyMapper.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace PartyFollower
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using System.Runtime.InteropServices;
    using ClickableTransparentOverlay.Win32;

    /// <summary>
    ///     A controller input a keyboard key can be mapped to.
    /// </summary>
    public enum PadOutput
    {
        A,
        B,
        X,
        Y,
        LB,
        RB,
        LT,
        RT,
        Back,
        Start,
        LS,
        RS,
        DPadUp,
        DPadDown,
        DPadLeft,
        DPadRight,
        LStickUp,
        LStickDown,
        LStickLeft,
        LStickRight,
        RStickUp,
        RStickDown,
        RStickLeft,
        RStickRight,
    }

    /// <summary>
    ///     Which virtual pad(s) a key binding drives.
    /// </summary>
    public enum PadTarget
    {
        /// <summary>The pad currently selected with the switch hotkey.</summary>
        Active,

        /// <summary>Always pad 1.</summary>
        Pad1,

        /// <summary>Always pad 2.</summary>
        Pad2,

        /// <summary>Every virtual pad at once (e.g. both characters cast / move together).</summary>
        Both,
    }

    /// <summary>
    ///     One keyboard → controller binding.
    /// </summary>
    public sealed class KeyBinding
    {
        public bool Enabled = true;
        public VK Key;
        public PadOutput Output;
        public PadTarget Target = PadTarget.Active;
    }

    /// <summary>
    ///     Manual (keyboard-driven) state of one virtual pad for this frame.
    /// </summary>
    internal struct ManualPadState
    {
        public Vector2 Left;
        public Vector2 Right;
        public ushort Buttons;
        public bool LT;
        public bool RT;

        public readonly bool StickActive => this.Left != Vector2.Zero;

        public readonly bool Any => this.StickActive || this.Right != Vector2.Zero || this.Buttons != 0 || this.LT || this.RT;
    }

    /// <summary>
    ///     Polls the keyboard and turns the bindings into per-pad controller state.
    /// </summary>
    internal static class KeyMapper
    {
        public static List<KeyBinding> DefaultBindings() => new()
        {
            new() { Key = VK.KEY_W, Output = PadOutput.LStickUp },
            new() { Key = VK.KEY_S, Output = PadOutput.LStickDown },
            new() { Key = VK.KEY_A, Output = PadOutput.LStickLeft },
            new() { Key = VK.KEY_D, Output = PadOutput.LStickRight },
            new() { Key = VK.SPACE, Output = PadOutput.A },
            new() { Key = VK.KEY_Q, Output = PadOutput.X },
            new() { Key = VK.KEY_E, Output = PadOutput.Y },
            new() { Key = VK.KEY_R, Output = PadOutput.B },
            new() { Key = VK.KEY_F, Output = PadOutput.RB },
            new() { Key = VK.KEY_C, Output = PadOutput.LB },
            new() { Key = VK.KEY_Z, Output = PadOutput.LT },
            new() { Key = VK.KEY_X, Output = PadOutput.RT },
            new() { Key = VK.KEY_1, Output = PadOutput.DPadLeft },
            new() { Key = VK.KEY_2, Output = PadOutput.DPadRight },
            new() { Key = VK.KEY_3, Output = PadOutput.DPadUp },
            new() { Key = VK.KEY_4, Output = PadOutput.DPadDown },
            new() { Key = VK.TAB, Output = PadOutput.Back },
            new() { Key = VK.UP, Output = PadOutput.RStickUp, Enabled = false },
            new() { Key = VK.DOWN, Output = PadOutput.RStickDown, Enabled = false },
            new() { Key = VK.LEFT, Output = PadOutput.RStickLeft, Enabled = false },
            new() { Key = VK.RIGHT, Output = PadOutput.RStickRight, Enabled = false },
        };

        public static bool IsKeyDown(VK key) => key != 0 && (GetAsyncKeyState((int)key) & 0x8000) != 0;

        /// <summary>
        ///     Returns the first keyboard key currently held (mouse buttons excluded), for "press a key to bind".
        /// </summary>
        public static VK? FirstKeyDown()
        {
            for (var vk = 0x08; vk <= 0xFE; vk++)
            {
                if ((GetAsyncKeyState(vk) & 0x8000) != 0)
                {
                    return (VK)vk;
                }
            }

            return null;
        }

        /// <summary>
        ///     Evaluates all bindings into <paramref name="result" /> (one entry per pad).
        /// </summary>
        public static void Poll(IReadOnlyList<KeyBinding> bindings, int activePad, ManualPadState[] result)
        {
            Array.Clear(result);
            var padCount = result.Length;
            foreach (var b in bindings)
            {
                if (!b.Enabled || !IsKeyDown(b.Key))
                {
                    continue;
                }

                switch (b.Target)
                {
                    case PadTarget.Active:
                        Apply(ref result[Math.Clamp(activePad, 0, padCount - 1)], b.Output);
                        break;
                    case PadTarget.Pad1:
                        Apply(ref result[0], b.Output);
                        break;
                    case PadTarget.Pad2:
                        if (padCount > 1)
                        {
                            Apply(ref result[1], b.Output);
                        }

                        break;
                    case PadTarget.Both:
                        for (var i = 0; i < padCount; i++)
                        {
                            Apply(ref result[i], b.Output);
                        }

                        break;
                }
            }

            for (var i = 0; i < padCount; i++)
            {
                result[i].Left = Normalize(result[i].Left);
                result[i].Right = Normalize(result[i].Right);
            }
        }

        private static Vector2 Normalize(Vector2 v) => v.LengthSquared() > 1f ? Vector2.Normalize(v) : v;

        private static void Apply(ref ManualPadState s, PadOutput o)
        {
            switch (o)
            {
                case PadOutput.LStickUp: s.Left.Y = 1f; break;
                case PadOutput.LStickDown: s.Left.Y = -1f; break;
                case PadOutput.LStickLeft: s.Left.X = -1f; break;
                case PadOutput.LStickRight: s.Left.X = 1f; break;
                case PadOutput.RStickUp: s.Right.Y = 1f; break;
                case PadOutput.RStickDown: s.Right.Y = -1f; break;
                case PadOutput.RStickLeft: s.Right.X = -1f; break;
                case PadOutput.RStickRight: s.Right.X = 1f; break;
                case PadOutput.LT: s.LT = true; break;
                case PadOutput.RT: s.RT = true; break;
                default: s.Buttons |= ButtonMask(o); break;
            }
        }

        /// <summary>XInput button bits (same values as Nefarius Xbox360Button.Value).</summary>
        private static ushort ButtonMask(PadOutput o) => o switch
        {
            PadOutput.DPadUp => 0x0001,
            PadOutput.DPadDown => 0x0002,
            PadOutput.DPadLeft => 0x0004,
            PadOutput.DPadRight => 0x0008,
            PadOutput.Start => 0x0010,
            PadOutput.Back => 0x0020,
            PadOutput.LS => 0x0040,
            PadOutput.RS => 0x0080,
            PadOutput.LB => 0x0100,
            PadOutput.RB => 0x0200,
            PadOutput.A => 0x1000,
            PadOutput.B => 0x2000,
            PadOutput.X => 0x4000,
            PadOutput.Y => 0x8000,
            _ => 0,
        };

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
    }
}

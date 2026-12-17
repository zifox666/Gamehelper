// <copyright file="UiDraw.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Ui
{
    using System;
    using System.Numerics;
    using ImGuiNET;

    /// <summary>
    ///     Text and plates drawn straight over the game. Everything a plugin paints on a draw list
    ///     goes through here so that shadow, sharpness and plate style are the same everywhere.
    /// </summary>
    public static class UiDraw
    {
        /// <summary>Draws text in the current font and size with the standard shadow.</summary>
        /// <param name="draw">draw list.</param>
        /// <param name="pos">top left of the text.</param>
        /// <param name="color">packed text color.</param>
        /// <param name="text">text.</param>
        public static void AddLabel(this ImDrawListPtr draw, Vector2 pos, uint color, string text) =>
            AddLabel(draw, ImGui.GetFontSize(), pos, color, text);

        /// <summary>Draws text at any pixel size, using the sharpest rasterized font for it.</summary>
        /// <param name="draw">draw list.</param>
        /// <param name="size">text height in pixels.</param>
        /// <param name="pos">top left of the text.</param>
        /// <param name="color">packed text color.</param>
        /// <param name="text">text.</param>
        public static void AddLabel(this ImDrawListPtr draw, float size, Vector2 pos, uint color, string text)
        {
            if (string.IsNullOrEmpty(text) || color >> 24 == 0)
            {
                return;
            }

            var font = UiFonts.Nearest(size, text);
            pos = new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));

            // Dark text sits on a bright fill, where a shadow would only smear it.
            if (!IsDark(color))
            {
                var shadow = (uint)((color >> 24) * 0.8f) << 24;
                draw.AddText(font, size, pos + Vector2.One, shadow, text);
            }

            draw.AddText(font, size, pos, color, text);
        }

        /// <summary>Draws the square, hairline-bordered plate behind a label.</summary>
        /// <param name="draw">draw list.</param>
        /// <param name="min">top left.</param>
        /// <param name="max">bottom right.</param>
        /// <param name="fill">packed fill color.</param>
        public static void AddPlate(this ImDrawListPtr draw, Vector2 min, Vector2 max, uint fill)
        {
            var alpha = fill >> 24;
            if (alpha == 0)
            {
                return;
            }

            min = new Vector2(MathF.Round(min.X), MathF.Round(min.Y));
            max = new Vector2(MathF.Round(max.X), MathF.Round(max.Y));
            draw.AddRectFilled(min, max, fill);
            draw.AddRect(min, max, ImGuiTheme.U32(ImGuiTheme.Border, alpha / 255f));
        }

        /// <summary>Draws a plate in the theme's label color.</summary>
        /// <param name="draw">draw list.</param>
        /// <param name="min">top left.</param>
        /// <param name="max">bottom right.</param>
        public static void AddPlate(this ImDrawListPtr draw, Vector2 min, Vector2 max) =>
            AddPlate(draw, min, max, ImGuiTheme.U32(ImGuiTheme.LabelBg));

        private static bool IsDark(uint color)
        {
            var r = color & 0xFF;
            var g = (color >> 8) & 0xFF;
            var b = (color >> 16) & 0xFF;
            return (r * 3) + (g * 6) + b < 600;
        }
    }
}

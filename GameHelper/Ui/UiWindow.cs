// <copyright file="UiWindow.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Ui
{
    using System;
    using System.Numerics;
    using ImGuiNET;
    using SkiaSharp;

    /// <summary>
    ///     Themed window frame: cut lower-right corner, dotted surface and a glowing top edge while
    ///     focused. Drop-in for ImGui.Begin; the window is still closed with ImGui.End.
    /// </summary>
    public static class UiWindow
    {
        private const float Cut = 10f;
        private const float DotTile = 4f;
        private const string DotTexture = "GameHelper.Ui.Dots";
        private static IntPtr dots;

        /// <summary>Begins a window without a close button.</summary>
        /// <param name="name">title and ImGui id.</param>
        /// <param name="flags">window flags.</param>
        /// <param name="bgAlpha">background opacity; replaces SetNextWindowBgAlpha.</param>
        /// <returns>false while the window is collapsed or fully clipped.</returns>
        public static bool Begin(string name, ImGuiWindowFlags flags = ImGuiWindowFlags.None, float? bgAlpha = null)
        {
            var background = Prepare(flags, bgAlpha, out var border);
            var visible = ImGui.Begin(name, flags);
            Finish(visible, flags, background, border);
            return visible;
        }

        /// <summary>Begins a window with a close button.</summary>
        /// <param name="name">title and ImGui id.</param>
        /// <param name="open">set to false when the user closes the window.</param>
        /// <param name="flags">window flags.</param>
        /// <param name="bgAlpha">background opacity; replaces SetNextWindowBgAlpha.</param>
        /// <returns>false while the window is collapsed or fully clipped.</returns>
        public static bool Begin(
            string name, ref bool open, ImGuiWindowFlags flags = ImGuiWindowFlags.None, float? bgAlpha = null)
        {
            var background = Prepare(flags, bgAlpha, out var border);
            var visible = ImGui.Begin(name, ref open, flags);
            Finish(visible, flags, background, border);
            return visible;
        }

        /// <summary>
        ///     Fills a rectangle with the window surface: background, dots, cut corner and border.
        /// </summary>
        /// <param name="draw">draw list.</param>
        /// <param name="min">top left.</param>
        /// <param name="max">bottom right.</param>
        /// <param name="background">surface color.</param>
        /// <param name="border">border color.</param>
        /// <param name="cut">size of the cut corner, 0 for none.</param>
        public static void DrawSurface(
            ImDrawListPtr draw, Vector2 min, Vector2 max, Vector4 background, Vector4 border, float cut = Cut)
        {
            cut = MathF.Min(cut, MathF.Min(max.X - min.X, max.Y - min.Y) * 0.4f);
            if (cut < 1f)
            {
                draw.AddRectFilled(min, max, ImGui.GetColorU32(background));
                DrawDots(draw, min, max, background.W);
                if (border.W > 0f)
                {
                    draw.AddRect(min, max, ImGui.GetColorU32(border));
                }

                return;
            }

            CutPath(draw, min, max, cut);
            draw.PathFillConvex(ImGui.GetColorU32(background));
            DrawDots(draw, min, max - new Vector2(0f, cut), background.W);
            if (border.W > 0f)
            {
                CutPath(draw, min + new Vector2(0.5f), max - new Vector2(0.5f), cut);
                draw.PathStroke(ImGui.GetColorU32(border), ImDrawFlags.Closed, 1f);
            }
        }

        /// <summary>Draws the glowing line that marks the active window.</summary>
        /// <param name="draw">draw list.</param>
        /// <param name="min">left end.</param>
        /// <param name="width">line length.</param>
        public static void DrawActiveEdge(ImDrawListPtr draw, Vector2 min, float width)
        {
            var line = ImGui.GetColorU32(ImGuiTheme.Accent);
            var glow = ImGui.GetColorU32(ImGuiTheme.Accent with { W = 0.28f });
            var none = ImGui.GetColorU32(ImGuiTheme.Accent with { W = 0f });
            var max = new Vector2(min.X + width, min.Y);
            draw.AddRectFilledMultiColor(min - new Vector2(0f, 5f), max, none, none, glow, glow);
            draw.AddRectFilledMultiColor(min, max + new Vector2(0f, 7f), glow, glow, none, none);
            draw.AddRectFilled(min, max + new Vector2(0f, 1f), line);
        }

        // Returns the surface color to paint, or null when the caller asked for an invisible window.
        private static Vector4? Prepare(ImGuiWindowFlags flags, float? bgAlpha, out Vector4 border)
        {
            var background = ReadColor(ImGuiCol.WindowBg);
            border = ImGui.GetStyle().WindowBorderSize > 0f ? ReadColor(ImGuiCol.Border) : Vector4.Zero;
            if (bgAlpha is { } alpha)
            {
                background.W = alpha;
                border.W *= Math.Clamp(alpha * 1.5f, 0f, 1f);
            }

            if ((flags & ImGuiWindowFlags.NoBackground) != 0 || background.W <= 0f)
            {
                if (bgAlpha is not null)
                {
                    ImGui.SetNextWindowBgAlpha(0f);
                }

                return null;
            }

            ImGui.PushStyleColor(ImGuiCol.WindowBg, Vector4.Zero);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
            return background;
        }

        private static void Finish(bool visible, ImGuiWindowFlags flags, Vector4? surface, Vector4 border)
        {
            if (surface is not { } background)
            {
                return;
            }

            ImGui.PopStyleVar();
            ImGui.PopStyleColor();

            var draw = ImGui.GetWindowDrawList();
            var min = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            var max = min + size;
            draw.PushClipRect(min - new Vector2(0f, 6f), max, false);

            var top = (flags & ImGuiWindowFlags.NoTitleBar) != 0 ? 0f : ImGui.GetFrameHeight();
            if (visible && !ImGui.IsWindowCollapsed())
            {
                if ((flags & ImGuiWindowFlags.MenuBar) != 0)
                {
                    top += ImGui.GetFrameHeight();
                }

                // ImGui has already painted the scrollbar, so the surface stops short of it.
                var scroll = (flags & ImGuiWindowFlags.NoScrollbar) == 0 && ImGui.GetScrollMaxY() > 0f
                    ? ImGui.GetStyle().ScrollbarSize
                    : 0f;
                DrawSurface(
                    draw,
                    new Vector2(min.X, min.Y + top),
                    new Vector2(max.X - scroll, max.Y),
                    background,
                    scroll > 0f ? Vector4.Zero : border,
                    scroll > 0f ? 0f : Cut);
                if (scroll > 0f && border.W > 0f)
                {
                    draw.AddRect(min, max, ImGui.GetColorU32(border));
                }
                else if (top > 0f && border.W > 0f)
                {
                    FrameSides(draw, min, max, top, border);
                }
            }
            else if (border.W > 0f)
            {
                draw.AddRect(min, max, ImGui.GetColorU32(border));
            }

            if ((flags & ImGuiWindowFlags.NoInputs) != ImGuiWindowFlags.NoInputs &&
                ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            {
                DrawActiveEdge(draw, min, size.X);
            }

            draw.PopClipRect();
        }

        private static void FrameSides(ImDrawListPtr draw, Vector2 min, Vector2 max, float top, Vector4 border)
        {
            var color = ImGui.GetColorU32(border);
            draw.AddRectFilled(min, new Vector2(max.X, min.Y + 1f), color);
            draw.AddRectFilled(min, new Vector2(min.X + 1f, min.Y + top), color);
            draw.AddRectFilled(new Vector2(max.X - 1f, min.Y), new Vector2(max.X, min.Y + top), color);
        }

        private static void CutPath(ImDrawListPtr draw, Vector2 min, Vector2 max, float cut)
        {
            draw.PathClear();
            draw.PathLineTo(min);
            draw.PathLineTo(new Vector2(max.X, min.Y));
            draw.PathLineTo(new Vector2(max.X, max.Y - cut));
            draw.PathLineTo(new Vector2(max.X - cut, max.Y));
            draw.PathLineTo(new Vector2(min.X, max.Y));
        }

        // One repeating tile instead of one rectangle per dot.
        private static void DrawDots(ImDrawListPtr draw, Vector2 min, Vector2 max, float alpha)
        {
            if (Core.Overlay == null || max.X <= min.X || max.Y <= min.Y)
            {
                return;
            }

            if (dots == IntPtr.Zero)
            {
                using var tile = new SKBitmap(
                    new SKImageInfo((int)DotTile, (int)DotTile, SKColorType.Rgba8888, SKAlphaType.Unpremul));
                tile.Erase(new SKColor(255, 255, 255, 0));
                tile.SetPixel(1, 1, SKColors.White);
                Core.Overlay.AddOrGetImagePointer(DotTexture, tile, false, out dots);
            }

            draw.AddImage(
                dots,
                min,
                max,
                Vector2.Zero,
                (max - min) / DotTile,
                ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.045f * alpha)));
        }

        private static unsafe Vector4 ReadColor(ImGuiCol color) => *ImGui.GetStyleColorVec4(color);
    }
}

// <copyright file="ImGuiTheme.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Ui
{
    using System;
    using System.Numerics;
    using ImGuiNET;

    /// <summary>
    ///     Central theme for every GameHelper window, modelled on the EVE Online (Photon) UI:
    ///     near-black surfaces, square edges, hairline borders and one cyan accent.
    ///     Plugins should take their colors from here instead of hard-coding them.
    /// </summary>
    public static class ImGuiTheme
    {
        /// <summary>Accent used for selection, check marks and active lines.</summary>
        public static readonly Vector4 Accent = Hex(0x58A7BF);

        /// <summary>Brighter accent for hover and focus.</summary>
        public static readonly Vector4 AccentLight = Hex(0x71BED3);

        /// <summary>Dim accent for borders and pressed surfaces.</summary>
        public static readonly Vector4 AccentMuted = Hex(0x41707F);

        /// <summary>Titles and selected items.</summary>
        public static readonly Vector4 TextBright = new(1f, 1f, 1f, 0.95f);

        /// <summary>Body text.</summary>
        public static readonly Vector4 Text = new(1f, 1f, 1f, 0.84f);

        /// <summary>Secondary text.</summary>
        public static readonly Vector4 TextMuted = new(1f, 1f, 1f, 0.52f);

        /// <summary>Informational values that should stand out from body text.</summary>
        public static readonly Vector4 Info = Hex(0xC3E9FF);

        /// <summary>Positive state.</summary>
        public static readonly Vector4 Success = Hex(0x8DC169);

        /// <summary>Needs attention.</summary>
        public static readonly Vector4 Warning = Hex(0xFFB845);

        /// <summary>Error or negative state.</summary>
        public static readonly Vector4 Danger = Hex(0xFF5A5F);

        /// <summary>Currency and highlighted loot.</summary>
        public static readonly Vector4 Gold = Hex(0xFFC64A);

        /// <summary>Window surface.</summary>
        public static readonly Vector4 WindowBg = Hex(0x070707, 0.96f);

        /// <summary>Background of section title strips and buttons.</summary>
        public static readonly Vector4 SectionBg = Hex(0x172327);

        /// <summary>Hairline border.</summary>
        public static readonly Vector4 Border = Hex(0x263A42);

        /// <summary>Background of text labels drawn over the game.</summary>
        public static readonly Vector4 LabelBg = Hex(0x070707, 0.86f);

        /// <summary>
        ///     Applies colors and metrics to the current ImGui context.
        /// </summary>
        internal static void Apply()
        {
            ImGui.StyleColorsDark();
            var style = ImGui.GetStyle();
            style.WindowRounding = 0f;
            style.ChildRounding = 0f;
            style.FrameRounding = 0f;
            style.PopupRounding = 0f;
            style.ScrollbarRounding = 0f;
            style.GrabRounding = 0f;
            style.TabRounding = 0f;
            style.WindowBorderSize = 1f;
            style.ChildBorderSize = 1f;
            style.FrameBorderSize = 1f;
            style.PopupBorderSize = 1f;
            style.TabBorderSize = 0f;
            style.TabBarBorderSize = 1f;
            style.WindowPadding = new Vector2(12f, 10f);
            style.FramePadding = new Vector2(8f, 4f);
            style.CellPadding = new Vector2(8f, 4f);
            style.ItemSpacing = new Vector2(8f, 6f);
            style.ItemInnerSpacing = new Vector2(8f, 4f);
            style.ScrollbarSize = 10f;
            style.GrabMinSize = 10f;
            style.IndentSpacing = 18f;
            style.SeparatorTextBorderSize = 1f;
            style.SeparatorTextPadding = new Vector2(8f, 4f);
            style.WindowTitleAlign = new Vector2(0f, 0.5f);
            style.WindowMenuButtonPosition = ImGuiDir.None;
            style.DisabledAlpha = 0.4f;

            var clear = Vector4.Zero;
            var hover = Hex(0x1F3138);
            var press = Hex(0x355866);
            var divider = Hex(0x1E2426);
            var colors = style.Colors;
            colors[(int)ImGuiCol.Text] = Text;
            colors[(int)ImGuiCol.TextDisabled] = TextMuted;
            colors[(int)ImGuiCol.TextLink] = Hex(0x94CCFF);
            colors[(int)ImGuiCol.TextSelectedBg] = press;
            colors[(int)ImGuiCol.WindowBg] = WindowBg;
            colors[(int)ImGuiCol.ChildBg] = clear;
            colors[(int)ImGuiCol.PopupBg] = Hex(0x05080A, 0.98f);
            colors[(int)ImGuiCol.Border] = Border;
            colors[(int)ImGuiCol.BorderShadow] = clear;
            colors[(int)ImGuiCol.FrameBg] = Hex(0x0C1113, 0.9f);
            colors[(int)ImGuiCol.FrameBgHovered] = Hex(0x131C1F);
            colors[(int)ImGuiCol.FrameBgActive] = SectionBg;
            colors[(int)ImGuiCol.TitleBg] = Hex(0x070707, 0.97f);
            colors[(int)ImGuiCol.TitleBgActive] = Hex(0x0A1215, 0.98f);
            colors[(int)ImGuiCol.TitleBgCollapsed] = Hex(0x070707, 0.85f);
            colors[(int)ImGuiCol.MenuBarBg] = Hex(0x0A0D0E, 0.97f);
            colors[(int)ImGuiCol.ScrollbarBg] = Hex(0x070707, 0.6f);
            colors[(int)ImGuiCol.ScrollbarGrab] = Hex(0x303A3E);
            colors[(int)ImGuiCol.ScrollbarGrabHovered] = AccentMuted;
            colors[(int)ImGuiCol.ScrollbarGrabActive] = Accent;
            colors[(int)ImGuiCol.CheckMark] = Accent;
            colors[(int)ImGuiCol.SliderGrab] = Accent;
            colors[(int)ImGuiCol.SliderGrabActive] = Hex(0x99E5EE);
            colors[(int)ImGuiCol.Button] = SectionBg;
            colors[(int)ImGuiCol.ButtonHovered] = Hex(0x36525E);
            colors[(int)ImGuiCol.ButtonActive] = AccentMuted;
            colors[(int)ImGuiCol.Header] = SectionBg;
            colors[(int)ImGuiCol.HeaderHovered] = hover;
            colors[(int)ImGuiCol.HeaderActive] = press;
            colors[(int)ImGuiCol.Separator] = divider;
            colors[(int)ImGuiCol.SeparatorHovered] = AccentMuted;
            colors[(int)ImGuiCol.SeparatorActive] = Accent;
            colors[(int)ImGuiCol.ResizeGrip] = clear;
            colors[(int)ImGuiCol.ResizeGripHovered] = AccentMuted;
            colors[(int)ImGuiCol.ResizeGripActive] = Accent;
            colors[(int)ImGuiCol.Tab] = clear;
            colors[(int)ImGuiCol.TabHovered] = hover;
            colors[(int)ImGuiCol.TabSelected] = SectionBg;
            colors[(int)ImGuiCol.TabSelectedOverline] = Accent;
            colors[(int)ImGuiCol.TabDimmed] = clear;
            colors[(int)ImGuiCol.TabDimmedSelected] = SectionBg;
            colors[(int)ImGuiCol.TabDimmedSelectedOverline] = AccentMuted;
            colors[(int)ImGuiCol.PlotLines] = Accent;
            colors[(int)ImGuiCol.PlotLinesHovered] = AccentLight;
            colors[(int)ImGuiCol.PlotHistogram] = Hex(0x0D557E);
            colors[(int)ImGuiCol.PlotHistogramHovered] = Accent;
            colors[(int)ImGuiCol.TableHeaderBg] = Hex(0x10181B);
            colors[(int)ImGuiCol.TableBorderStrong] = Border;
            colors[(int)ImGuiCol.TableBorderLight] = divider;
            colors[(int)ImGuiCol.TableRowBg] = clear;
            colors[(int)ImGuiCol.TableRowBgAlt] = new Vector4(1f, 1f, 1f, 0.022f);
            colors[(int)ImGuiCol.DragDropTarget] = AccentLight;
            colors[(int)ImGuiCol.NavCursor] = AccentLight;
            colors[(int)ImGuiCol.ModalWindowDimBg] = new Vector4(0f, 0f, 0f, 0.6f);
        }

        /// <summary>
        ///     Draws a full-width section title strip. Extra detail is shown on hover.
        /// </summary>
        /// <param name="title">section title.</param>
        /// <param name="detail">optional tooltip text.</param>
        public static void SectionHeader(string title, string? detail = null)
        {
            ImGui.Dummy(new Vector2(0f, 2f));
            UiFonts.Push(UiFont.Header);
            var size = new Vector2(
                MathF.Max(ImGui.GetContentRegionAvail().X, 1f),
                MathF.Floor(ImGui.GetFontSize() * 1.5f));
            var min = ImGui.GetCursorScreenPos();
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(min, min + size, ImGui.GetColorU32(SectionBg));
            draw.AddRectFilled(min, min + new Vector2(2f, size.Y), ImGui.GetColorU32(Accent));
            draw.AddText(
                min + new Vector2(10f, MathF.Floor((size.Y - ImGui.GetFontSize()) * 0.5f)),
                ImGui.GetColorU32(TextBright),
                title);
            UiFonts.Pop();
            ImGui.Dummy(size);
            if (!string.IsNullOrWhiteSpace(detail))
            {
                Utils.ImGuiHelper.ToolTip(detail);
            }

            ImGui.Dummy(new Vector2(0f, 1f));
        }

        /// <summary>Converts a 0xRRGGBB value into an ImGui color.</summary>
        /// <param name="rgb">0xRRGGBB.</param>
        /// <param name="alpha">opacity.</param>
        /// <returns>the color.</returns>
        public static Vector4 Hex(uint rgb, float alpha = 1f) => new(
            ((rgb >> 16) & 0xFF) / 255f,
            ((rgb >> 8) & 0xFF) / 255f,
            (rgb & 0xFF) / 255f,
            alpha);

        /// <summary>Packs a color for draw lists, ignoring the ImGui style alpha.</summary>
        /// <param name="color">color.</param>
        /// <param name="alpha">opacity multiplier.</param>
        /// <returns>packed color.</returns>
        public static uint U32(Vector4 color, float alpha = 1f) =>
            ImGui.ColorConvertFloat4ToU32(color with { W = color.W * alpha });
    }
}

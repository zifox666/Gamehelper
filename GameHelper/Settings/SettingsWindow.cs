// <copyright file="SettingsWindow.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Settings
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Numerics;
    using ClickableTransparentOverlay;
    using ClickableTransparentOverlay.Win32;
    using Coroutine;
    using CoroutineEvents;
    using ImGuiNET;
    using Plugin;
    using GameHelper.Prices;
    using Utils;
    using GameOffsets.Objects.States.InGameState;
    using GameHelper.RemoteEnums.Entity;
    using GameHelper.RemoteEnums;
    using GameHelper.Ui;
    using L = GameHelper.Localization.OverlayLocalization;

    /// <summary>
    ///     Creates the MainMenu on the UI.
    /// </summary>
    internal static class SettingsWindow
    {
        private static bool isOverlayRunningLocal = true;
        private static bool isSettingsWindowVisible = true;
        private const string GeneralPageId = "core:general";
        private const string ControlsPageId = "core:controls";
        private const string ToolsPageId = "core:tools";
        private const string FiltersPageId = "core:filters";
        private const string AdvancedPageId = "core:advanced";
        private const string PricesPageId = "core:prices";
        private const string AboutPageId = "core:about";
        private const string PluginManagerPageId = "core:plugins";
        private static string selectedSettingsPage = PluginManagerPageId;
        private static string pluginReloadStatus = string.Empty;

        private static EntityFilterType efilterType = EntityFilterType.PATH;
        private static string filterText = string.Empty;
        private static Rarity erarity = Rarity.Normal;
        private static GameStats eStats = 0;
        private static int filterGroup = 0;

        private static string specialNpcPath = string.Empty;

        private static string specialMiscObjPath = string.Empty;

        private static string monterPathToIgnore = string.Empty;

#if DEBUG
        private static string pluginForHotReload = string.Empty;
        private static bool pluginLoaded = true;
        private static bool showImGuiDemo = false;
#endif

        /// <summary>
        ///     Initializes the Main Menu.
        /// </summary>
        internal static void InitializeCoroutines()
        {
            HideOnStartCheck();
            CoroutineHandler.Start(SaveCoroutine());
            Core.CoroutinesRegistrar.Add(CoroutineHandler.Start(
                RenderCoroutine(),
                "[Settings] Draw Core/Plugin settings",
                UiRenderPriority.CoreWindows));
        }

        /// <summary>
        ///     Draws the title bar: brand, version and the hide/close buttons.
        /// </summary>
        private static void DrawTitleBar()
        {
            var draw = ImGui.GetWindowDrawList();
            var min = ImGui.GetWindowPos();
            var width = ImGui.GetWindowWidth();
            var height = MathF.Round(UiFonts.BodySize * 2.4f);
            var pad = ImGui.GetStyle().WindowPadding.X;

            UiFonts.Push(UiFont.Headline);
            var mark = MathF.Round(ImGui.GetFontSize() * 0.7f);
            var markMin = new Vector2(min.X + pad, min.Y + MathF.Round((height - mark) * 0.5f));
            UiWindow.DrawSurface(
                draw, markMin, markMin + new Vector2(mark), ImGuiTheme.SectionBg, ImGuiTheme.Accent, mark * 0.35f);

            var pen = new Vector2(markMin.X + mark + 10f, min.Y + MathF.Round((height - ImGui.GetFontSize()) * 0.5f));
            draw.AddText(pen, ImGui.GetColorU32(ImGuiTheme.TextBright), "GAME");
            pen.X += ImGui.CalcTextSize("GAME").X;
            draw.AddText(pen, ImGui.GetColorU32(ImGuiTheme.Accent), "HELPER");
            pen.X += ImGui.CalcTextSize("HELPER").X + 12f;
            var baseline = pen.Y + ImGui.GetFontSize();
            UiFonts.Pop();

            UiFonts.Push(UiFont.Mono);
            draw.AddText(
                new Vector2(pen.X, baseline - (ImGui.GetFontSize() * 1.12f)),
                ImGui.GetColorU32(ImGuiTheme.TextMuted),
                Core.GetVersion());
            UiFonts.Pop();

            var button = MathF.Round(UiFonts.BodySize * 1.5f);
            var buttonTop = min.Y + MathF.Round((height - button) * 0.5f);
            ImGui.SetCursorScreenPos(new Vector2(min.X + width - pad - button, buttonTop));
            if (DrawTitleButton("Close", button, true))
            {
                isOverlayRunningLocal = false;
            }

            ImGui.SetCursorScreenPos(new Vector2(min.X + width - pad - (button * 2f) - 4f, buttonTop));
            if (DrawTitleButton("Hide", button, false))
            {
                HideSettingsWindow();
            }

            ImGuiHelper.ToolTip(L.F(
                "settings.window.hide",
                "Hide settings window ({0})",
                Core.GHSettings.MainMenuHotKey));

#if DEBUG
            ImGui.SetCursorScreenPos(new Vector2(min.X + width - pad - (button * 2f) - 180f, buttonTop));
            ImGui.Checkbox(L.Label("settings.debug.imgui_demo", "ImGui Demo", "ImGuiDemo"), ref showImGuiDemo);
            if (showImGuiDemo)
            {
                ImGui.ShowDemoWindow(ref showImGuiDemo);
            }
#endif

            draw.AddLine(
                new Vector2(min.X + 1f, min.Y + height),
                new Vector2(min.X + width - 1f, min.Y + height),
                ImGui.GetColorU32(ImGuiCol.Separator));
            ImGui.SetCursorScreenPos(new Vector2(min.X + pad, min.Y + height + 8f));
        }

        private static bool DrawTitleButton(string id, float size, bool close)
        {
            var min = ImGui.GetCursorScreenPos();
            var clicked = ImGui.InvisibleButton(id, new Vector2(size));
            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            if (hovered)
            {
                draw.AddRectFilled(
                    min,
                    min + new Vector2(size),
                    ImGui.GetColorU32(close ? ImGuiTheme.Hex(0x7F2628) : ImGuiTheme.Hex(0x1F3138)));
            }

            var ink = ImGui.GetColorU32(hovered ? ImGuiTheme.TextBright : ImGuiTheme.TextMuted);
            var center = min + new Vector2(MathF.Round(size * 0.5f));
            var arm = MathF.Round(size * 0.2f);
            if (close)
            {
                draw.AddLine(center - new Vector2(arm), center + new Vector2(arm), ink, 1.5f);
                draw.AddLine(center + new Vector2(arm, -arm), center + new Vector2(-arm, arm), ink, 1.5f);
            }
            else
            {
                draw.AddRectFilled(
                    center + new Vector2(-arm, arm - 1f), center + new Vector2(arm + 1f, arm + 0.5f), ink);
            }

            return clicked;
        }

        private static void DrawSettingsLayout()
        {
            var enabledPlugins = PManager.Plugins.Where(container => container.Metadata.Enable).ToList();
            EnsureSelectedSettingsPage(enabledPlugins);

            var availableWidth = ImGui.GetContentRegionAvail().X;
            var sidebarWidth = Math.Clamp(availableWidth * 0.22f, UiFonts.BodySize * 10f, UiFonts.BodySize * 14f);

            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
            if (ImGui.BeginChild("SettingsSidebar", new Vector2(sidebarWidth, 0)))
            {
                DrawSettingsNavigation(enabledPlugins);
            }

            ImGui.EndChild();
            ImGui.PopStyleVar();

            ImGui.SameLine(0f, 8f);
            var top = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddLine(
                top - new Vector2(0f, 8f),
                top + new Vector2(0f, ImGui.GetContentRegionAvail().Y),
                ImGui.GetColorU32(ImGuiCol.Separator));
            ImGui.SetCursorScreenPos(top + new Vector2(14f, 0f));

            if (ImGui.BeginChild("SettingsContent"))
            {
                DrawSelectedSettingsPage(enabledPlugins);
            }

            ImGui.EndChild();
        }

        /// <summary>
        ///     Draws the left navigation for core settings and enabled plugin settings.
        /// </summary>
        private static void DrawSettingsNavigation(IReadOnlyCollection<PluginContainer> enabledPlugins)
        {
            DrawNavigationGroup(L.T("settings.navigation.core", "Core"));
            foreach (var pageId in CorePages)
            {
                DrawNavigationItem(pageId, CorePageTitle(pageId));
            }

            ImGui.Dummy(new Vector2(0f, 10f));
            DrawNavigationGroup(L.T("settings.navigation.plugin_settings", "Plugin Settings"));
            if (enabledPlugins.Count == 0)
            {
                ImGui.SetCursorPosX(14f);
                ImGui.TextDisabled(L.T("settings.navigation.no_enabled_plugins", "No enabled plugins"));
                return;
            }

            foreach (var container in enabledPlugins)
            {
                DrawNavigationItem(PluginPageId(container.Name), container.Name);
            }
        }

        private static readonly string[] CorePages =
        {
            GeneralPageId, PluginManagerPageId, PricesPageId, ControlsPageId, ToolsPageId, FiltersPageId, AdvancedPageId, AboutPageId,
        };

        private static string CorePageTitle(string pageId) => pageId switch
        {
            ControlsPageId => L.T("settings.controls.title", "Controls & Display"),
            ToolsPageId => L.T("settings.tools.title", "Misc Tools"),
            FiltersPageId => L.T("settings.filters.title", "Filters & Tracking"),
            AdvancedPageId => L.T("settings.advanced.title", "Advanced"),
            PricesPageId => L.T("prices.title", "Prices"),
            AboutPageId => L.T("settings.about.title", "About"),
            PluginManagerPageId => L.T("settings.tabs.plugins", "Plugins"),
            _ => L.T("settings.tabs.general", "General"),
        };

        private static void DrawNavigationGroup(string label)
        {
            UiFonts.Push(UiFont.Detail);
            ImGui.SetCursorPos(new Vector2(6f, ImGui.GetCursorPosY() + 2f));
            ImGui.TextDisabled(label);
            UiFonts.Pop();
            ImGui.Dummy(new Vector2(0f, 4f));
        }

        private static void DrawNavigationItem(string pageId, string label)
        {
            var selected = selectedSettingsPage == pageId;
            var min = ImGui.GetCursorScreenPos();
            var size = new Vector2(ImGui.GetContentRegionAvail().X, MathF.Round(UiFonts.BodySize * 1.6f));
            if (ImGui.InvisibleButton($"nav_{pageId}", size))
            {
                selectedSettingsPage = pageId;
            }

            var hovered = ImGui.IsItemHovered();
            var draw = ImGui.GetWindowDrawList();
            if (selected || hovered)
            {
                draw.AddRectFilled(
                    min,
                    min + size,
                    ImGui.GetColorU32(selected ? ImGuiTheme.Hex(0x355866, 0.45f) : ImGuiTheme.Hex(0x131C1F)));
            }

            if (selected)
            {
                var accent = ImGuiTheme.Accent;
                draw.AddRectFilled(min, min + new Vector2(5f, size.Y), ImGui.GetColorU32(accent with { W = 0.3f }));
                draw.AddRectFilled(min, min + new Vector2(1.5f, size.Y), ImGui.GetColorU32(accent));
            }

            draw.PushClipRect(min, min + size, true);
            draw.AddText(
                min + new Vector2(14f, MathF.Round((size.Y - ImGui.GetFontSize()) * 0.5f)),
                ImGui.GetColorU32(selected || hovered ? ImGuiTheme.TextBright : ImGuiTheme.Text),
                label);
            draw.PopClipRect();
        }

        private static void DrawPageTitle(string title, string? detail = null)
        {
            UiFonts.Push(UiFont.Headline);
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.TextBright);
            ImGui.TextUnformatted(title);
            ImGui.PopStyleColor();
            UiFonts.Pop();
            if (!string.IsNullOrWhiteSpace(detail))
            {
                ImGuiHelper.ToolTip(detail);
            }

            ImGui.Dummy(new Vector2(0f, 2f));
        }

        private static void DrawSelectedSettingsPage(IReadOnlyCollection<PluginContainer> enabledPlugins)
        {
            var selectedPlugin = enabledPlugins.FirstOrDefault(
                container => selectedSettingsPage == PluginPageId(container.Name));
            if (selectedPlugin != null)
            {
                DrawPageTitle(selectedPlugin.Name, selectedPlugin.Plugin.GetDescription());
                selectedPlugin.Plugin.DrawSettings();
                return;
            }

            if (!CorePages.Contains(selectedSettingsPage))
            {
                selectedSettingsPage = PluginManagerPageId;
            }

            DrawPageTitle(CorePageTitle(selectedSettingsPage));
            switch (selectedSettingsPage)
            {
                case GeneralPageId:
                    DrawGeneralPage();
                    break;
                case ControlsPageId:
                    DrawInputConfigWidget();
                    DrawNearbyWidget();
                    ChangeFontWidget();
                    break;
                case ToolsPageId:
                    DrawToolsConfig();
                    break;
                case FiltersPageId:
                    DrawPoiWidget();
                    DrawMonstersToIgnore();
                    DrawNPCWidget();
                    DrawMiscObjWidget();
                    break;
                case AdvancedPageId:
                    DrawMiscConfig();
                    DrawReloadPluginWidget();
                    break;
                case PricesPageId:
                    PriceService.DrawSettings(PriceData.Market | PriceData.Ninja, inUse: false);
                    break;
                case AboutPageId:
                    DrawAboutPage();
                    break;
                default:
                    DrawPluginManager();
                    break;
            }
        }

        /// <summary>
        ///     Starts a form row: label on the left, the next widget fills the column on the right.
        /// </summary>
        private static void Field(string label, float widgetEm = 18f)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(label);
            ImGui.SameLine(MathF.Max(UiFonts.BodySize * 11f, ImGui.CalcTextSize(label).X + 16f));
            ImGui.SetNextItemWidth(MathF.Min(ImGui.GetContentRegionAvail().X, UiFonts.BodySize * widgetEm));
        }

        private static void EnsureSelectedSettingsPage(IReadOnlyCollection<PluginContainer> enabledPlugins)
        {
            if (CorePages.Contains(selectedSettingsPage))
            {
                return;
            }

            if (!enabledPlugins.Any(container => selectedSettingsPage == PluginPageId(container.Name)))
            {
                selectedSettingsPage = PluginManagerPageId;
            }
        }

        private static string PluginPageId(string pluginName) => $"plugin:{pluginName}";

        private static void HideSettingsWindow()
        {
            isSettingsWindowVisible = false;
            Core.IsSettingsMenuOpen = false;
            ImGui.GetIO().WantCaptureMouse = true;
            CoroutineHandler.RaiseEvent(GameHelperEvents.TimeToSaveAllSettings);
        }

        /// <summary>
        ///     Draws the plugin manager table (enable/disable plugins).
        /// </summary>
        private static void DrawPluginManager()
        {
            var enabledCount = PManager.Plugins.Count(p => p.Metadata.Enable);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled(L.F("settings.plugin.active_count", "Active: {0} / {1}", enabledCount, PManager.Plugins.Count));
            ImGui.SameLine();
            if (ImGui.Button(L.Label("settings.plugin.enable_all", "Enable all", "EnableAllPlugins")))
            {
                SetAllPlugins(true);
            }

            ImGui.SameLine();
            if (ImGui.Button(L.Label("settings.plugin.disable_all", "Disable all", "DisableAllPlugins")))
            {
                SetAllPlugins(false);
            }

            ImGui.SameLine();
            if (ImGui.Button(L.Label("settings.plugin.reload_all", "Reload all plugins", "ReloadAllPlugins")))
            {
                ReloadAllPlugins();
            }

            if (!string.IsNullOrEmpty(pluginReloadStatus))
            {
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.TextMuted);
                ImGui.TextUnformatted(pluginReloadStatus);
                ImGui.PopStyleColor();
            }

            ImGui.Spacing();

            if (!ImGui.BeginTable(
                "pluginTable",
                4,
                ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuterH | ImGuiTableFlags.ScrollY,
                new Vector2(0, 0)))
            {
                return;
            }

            ImGui.TableSetupColumn(L.T("settings.plugin.column.plugin", "Plugin"), ImGuiTableColumnFlags.WidthStretch, 0.45f);
            ImGui.TableSetupColumn(L.T("settings.plugin.column.description", "Description"), ImGuiTableColumnFlags.WidthStretch, 1.0f);
            ImGui.TableSetupColumn(L.T("settings.plugin.column.status", "Status"), ImGuiTableColumnFlags.WidthFixed, UiFonts.BodySize * 4f);
            ImGui.TableSetupColumn(L.T("settings.plugin.column.enable", "Enable"), ImGuiTableColumnFlags.WidthFixed, UiFonts.BodySize * 3f);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();

            foreach (var container in PManager.Plugins)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.Text(container.Name);

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                var description = container.Plugin.GetDescription();
                if (string.IsNullOrWhiteSpace(description))
                {
                    ImGui.TextDisabled("-");
                }
                else
                {
                    ImGui.TextUnformatted(description);
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip(description);
                    }
                }

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                if (container.Metadata.Enable)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.Success);
                    ImGui.Text(L.T("settings.plugin.status.active", "Active"));
                    ImGui.PopStyleColor();
                }
                else
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.TextMuted);
                    ImGui.Text(L.T("settings.plugin.status.off", "Off"));
                    ImGui.PopStyleColor();
                }

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                var enabled = container.Metadata.Enable;
                if (ImGui.Checkbox($"##enable_{container.Name}", ref enabled))
                {
                    SetPluginEnabled(container, enabled);
                }
            }

            ImGui.EndTable();
        }

        private static void SetAllPlugins(bool enabled)
        {
            foreach (var container in PManager.Plugins)
            {
                SetPluginEnabled(container, enabled);
            }
        }

        private static void SetPluginEnabled(PluginContainer container, bool enabled)
        {
            PManager.SetPluginEnabled(container, enabled);
            CoroutineHandler.RaiseEvent(GameHelperEvents.TimeToSaveAllSettings);
        }

        private static void ReloadAllPlugins()
        {
            try
            {
                var loadedCount = PManager.ReloadAllPlugins();
                pluginReloadStatus = L.F("settings.plugin.reload_done", "Reloaded {0} plugins", loadedCount);
                selectedSettingsPage = PluginManagerPageId;
                CoroutineHandler.RaiseEvent(GameHelperEvents.TimeToSaveAllSettings);
            }
            catch (Exception ex)
            {
                pluginReloadStatus = L.T(
                    "settings.plugin.reload_failed",
                    "Reload failed; check console/log output.");
                Console.WriteLine($"[SettingsWindow.ReloadAllPlugins] {ex}");
            }
        }

        private static void DrawGeneralPage()
        {
            ImGuiTheme.SectionHeader(
                L.T("settings.status.title", "Status"),
                L.F(
                    "settings.status.subtitle",
                    "All settings (including plugins) are saved automatically when you close the overlay or hide it via {0}.",
                    Core.GHSettings.MainMenuHotKey));
            Field(L.T("settings.status.current_game_state", "Current Game State:").TrimEnd(':', '：', ' '));
            ImGui.TextColored(ImGuiTheme.Accent, $"{Core.States.GameCurrentState}");
            Field(L.T("settings.status.party_leader_name", "Party Leader Name"));
            ImGui.InputText("##PartyLeaderName", ref Core.GHSettings.LeaderName, 200);

            ImGuiTheme.SectionHeader(L.T("settings.language.title", "Language"));
            DrawUiLanguageWidget();
        }

        private static void DrawAboutPage()
        {
            ImGui.PushTextWrapPos(ImGui.GetContentRegionAvail().X);
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.Warning);
            ImGui.TextWrapped(L.T("settings.about.scam", "This is free software, if you purchased a copy you have been scammed"));
            ImGui.PopStyleColor();
            ImGui.Spacing();
            ImGui.TextWrapped(L.T("settings.about.version", "For PoE2 1.0.0c"));
            ImGui.TextWrapped(L.T("settings.about.zero_day", "Zero Day developer is Kronos"));
            ImGui.TextWrapped(L.T("settings.about.offset", "Offset updater is Arsenic, Nabeora, Lafko"));
            ImGui.TextWrapped(L.T("settings.about.discord", "Official GameHelper2 Discord is https://discord.gg/864GyuM5S"));
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.TextMuted);
            ImGui.TextWrapped(
                L.T(
                    "settings.about.disclaimer",
                    "Developer of this software is not responsible for any loss that may happen due to the usage of this software. Use this software at your own risk."));
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
        }

        private static void DrawUiLanguageWidget()
        {
            var selectedLanguage = Core.GHSettings.UiLanguage;
            Field(L.T("settings.language.label", "UI Language"));
            if (ImGui.BeginCombo("##UiLanguage", L.DisplayName(selectedLanguage)))
            {
                foreach (var language in L.SupportedLanguages)
                {
                    var selected = language == selectedLanguage;
                    if (ImGui.Selectable(L.DisplayName(language), selected))
                    {
                        Core.GHSettings.UiLanguage = language;
                        CoroutineHandler.RaiseEvent(GameHelperEvents.TimeToSaveAllSettings);
                    }

                    if (selected)
                    {
                        ImGui.SetItemDefaultFocus();
                    }
                }

                ImGui.EndCombo();
            }

            ImGuiHelper.ToolTip(
                L.T(
                    "settings.language.tooltip",
                    "Controls GameHelper's main overlay text. Font glyph range is configured separately below."));
        }

        private static void DrawNearbyWidget()
        {
            ImGuiTheme.SectionHeader(L.T("settings.nearby.title", "Nearby Monster Config"));
            Field(L.T("settings.nearby.small_range", "Small Range"));
            ImGui.DragInt("##SmallRange", ref Core.GHSettings.InnerCircle.Meaning,
                1f, 0, Core.GHSettings.OuterCircle.Meaning);
            ImGui.SameLine();
            ImGui.Checkbox($"{L.T("settings.nearby.visible", "Visible")}##small", ref Core.GHSettings.InnerCircle.IsVisible);

            Field(L.T("settings.nearby.large_range", "Large Range"));
            ImGui.DragInt("##LargeRange", ref Core.GHSettings.OuterCircle.Meaning,
                1f, Core.GHSettings.InnerCircle.Meaning, AreaInstanceConstants.NETWORK_BUBBLE_RADIUS);
            ImGui.SameLine();
            ImGui.Checkbox($"{L.T("settings.nearby.visible", "Visible")}##large", ref Core.GHSettings.OuterCircle.IsVisible);

            // ImGui.SameLine(0f, 30f);
            // ImGui.Checkbox($"Follow Mouse##{name}", ref value.FollowMouse);
        }

        /// <summary>
        ///     Draws the ImGui widget for changing fonts.
        /// </summary>
        private static void ChangeFontWidget()
        {
            ImGuiTheme.SectionHeader(L.T("settings.font.title", "Change Fonts"));
            ImGui.Checkbox(
                L.Label(
                    "settings.font.universal",
                    "Universal Font (render any language across the whole overlay)",
                    "UniversalFont"),
                ref Core.GHSettings.UniversalFont);
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.font.universal.tooltip",
                    "Loads a bundled merged font (DejaVuSans + the font below + GNU Unifont over the whole Unicode BMP) so text in any language renders everywhere. The font below is still merged in as the priority for its language. Building the full atlas is heavier, so this is off by default."));

            Field(L.T("settings.font.pathname", "Pathname"));
            ImGui.InputText("##FontPathname", ref Core.GHSettings.FontPathName, 300);
            Field(L.T("settings.font.size", "Size"));
            ImGui.DragInt("##FontSize", ref Core.GHSettings.FontSize, 0.1f, 13, 40);
            Field(L.T("settings.font.glyph_range", "Font Glyph Range"));
            var languageChanged = ImGuiHelper.EnumComboBox(
                "##FontGlyphRange",
                ref Core.GHSettings.FontLanguage);
            Field(L.T("settings.font.custom_glyph_ranges", "Custom Glyph Ranges"));
            var customLanguage = ImGui.InputText(
                "##FontCustomGlyphRanges",
                ref Core.GHSettings.FontCustomGlyphRange,
                100);
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.font.custom_glyph_ranges.tooltip",
                    "This is advance level feature. Do not modify this if you don't know what you are doing. Example usage:- If you have downloaded and pointed to the ArialUnicodeMS.ttf font, you can use 0x0020, 0xFFFF, 0x00 text in this field to load all of the font texture in ImGui. Note the 0x00 as the last item in the range."));
            if (languageChanged)
            {
                Core.GHSettings.FontCustomGlyphRange = string.Empty;
            }

            if (customLanguage)
            {
                Core.GHSettings.FontLanguage = FontGlyphRangeType.English;
            }

            if (ImGui.Button(L.Label("settings.font.apply_changes", "Apply Changes", "ApplyFontChanges")))
            {
                UniversalFont.ApplyFromSettings();
            }
        }

        private static string FilterTooltip(EntityFilterType filterType) =>
            filterType == EntityFilterType.PATH ||
            filterType == EntityFilterType.PATHANDRARITY ||
            filterType == EntityFilterType.PATHANDSTAT
                ? L.T(
                    "settings.common.path_match.tooltip",
                    "Path is going to be checked from left to right (i.e. String.StartsWith), up till the filter length.")
                : L.T("settings.common.mod_match.tooltip", "Mod name is fully checked, it need to be 100% match.");

        /// <summary>
        ///     Draws the ImGui widget for changing POI monsters.
        /// </summary>
        private static void DrawPoiWidget()
        {
            var isOpened = ImGui.CollapsingHeader(L.Title("settings.poi.title", "Special Monster Tracker (A.K.A Monster POI)", "MonsterPoi"));
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.poi.tooltip",
                    "In order to figure out the path/mod to add please open DV -> States -> InGameState -> CurrentAreaInstance -> Awake Entities -> click dump button against the entity you want to add. This will create a new file in entity_dumps folder with all mod names and path of that entity."));
            if (isOpened)
            {
                ImGui.TextWrapped(L.T("settings.common.restart_or_zone", "Please restart gamehelper or change area/zone if you make any changes over here."));
                for (var i = Core.GHSettings.PoiMonstersCategories2.Count - 1; i >= 0; i--)
                {
                    var (filtertype, filter, rarity, stat, group) = Core.GHSettings.PoiMonstersCategories2[i];
                    var isChanged = false;
                    ImGui.SetNextItemWidth(ImGui.GetFontSize() * 10);
                    if (ImGuiHelper.EnumComboBox($"{L.T("settings.common.filter_type", "Filter type")}##{i}MonsterPoiWidgetFilterType", ref filtertype))
                    {
                        isChanged = true;
                    }

                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(ImGui.GetFontSize() * 27);
                    if (ImGui.InputText($"{L.T("settings.common.filter", "Filter")}##{i}MonsterPoiWidgetFilter", ref filter, 200))
                    {
                        isChanged = true;
                    }

                    ImGuiHelper.ToolTip(FilterTooltip(filtertype));
                    ImGui.SameLine();
                    if (filtertype == EntityFilterType.PATHANDRARITY || filtertype == EntityFilterType.MODANDRARITY)
                    {
                        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5);
                        if (ImGuiHelper.EnumComboBox($"{L.T("settings.common.rarity", "Rarity")}##{i}MonsterPoiWidgetRarity", ref rarity))
                        {
                            isChanged = true;
                        }

                        ImGui.SameLine();
                    }

                    if (filtertype == EntityFilterType.PATHANDSTAT)
                    {
                        ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5);
                        if (ImGuiHelper.NonContinuousEnumComboBox($"{L.T("settings.common.stat", "Stat")}##{i}MonsterPoiWidgetStat", ref stat))
                        {
                            isChanged = true;
                        }

                        ImGui.SameLine();
                    }

                    ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5);
                    if (ImGui.InputInt($"{L.T("settings.common.group_number", "Group Number")}##{i}MonsterPoiWidgetGroup", ref group))
                    {
                        if (group < 0)
                        {
                            group = 0;
                        }

                        isChanged = true;
                    }

                    if (isChanged)
                    {
                        Core.GHSettings.PoiMonstersCategories2[i] = new(filtertype, filter, rarity, stat, group);
                    }

                    ImGui.SameLine();
                    if (ImGui.Button($"{L.T("settings.common.delete_lower", "delete")}##{i}MonsterPoiWidget"))
                    {
                        Core.GHSettings.PoiMonstersCategories2.RemoveAt(i);
                    }
                }

                ImGui.Separator();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 10);
                ImGuiHelper.EnumComboBox($"{L.T("settings.common.filter_type", "Filter type")}##addMonsterPoiWidgetFilterType", ref efilterType);
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 17);
                ImGui.InputText($"{L.T("settings.common.filter", "Filter")}##addMonsterPoiWidgetFilter", ref filterText, 200);
                ImGuiHelper.ToolTip(FilterTooltip(efilterType));
                ImGui.SameLine();
                if (efilterType == EntityFilterType.PATHANDRARITY || efilterType == EntityFilterType.MODANDRARITY)
                {
                    ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5);
                    ImGuiHelper.EnumComboBox($"{L.T("settings.common.rarity", "Rarity")}##addMonsterPoiWidgetRarity", ref erarity);
                    ImGui.SameLine();
                }

                if (efilterType == EntityFilterType.PATHANDSTAT)
                {
                    ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5);
                    ImGuiHelper.NonContinuousEnumComboBox($"{L.T("settings.common.stat", "Stat")}##addMonsterPoiWidgetStat", ref eStats);
                    ImGui.SameLine();
                }

                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5);
                if (ImGui.InputInt($"{L.T("settings.common.group_number", "Group Number")}##addMonsterPoiWidgetGroup", ref filterGroup) && filterGroup < 0)
                {
                    filterGroup = 0;
                }

                ImGui.SameLine();
                if(ImGui.Button($"{L.T("settings.common.add_lower", "add")}##MonsterPoiWidget"))
                {
                    Core.GHSettings.PoiMonstersCategories2.Add(new(efilterType, filterText, erarity, eStats, filterGroup));
                    efilterType = EntityFilterType.PATH;
                    eStats = GameStats.is_capturable_monster;
                    filterText = string.Empty;
                    filterGroup = 0;
                }
            }
        }

        /// <summary>
        ///     Draws the ImGui widget for ignoring monsters.
        /// </summary>
        private static void DrawMonstersToIgnore()
        {
            var isOpened = ImGui.CollapsingHeader(L.Title("settings.ignore.title", "Ignore Monsters", "IgnoreMonsters"));
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.ignore.tooltip",
                    "In order to figure out the path, please open DV -> States -> InGameState -> CurrentAreaInstance -> Awake Entities -> Click Path -> see NPC path in the game world"));
            if (isOpened)
            {
                ImGui.TextWrapped(L.T("settings.common.restart_or_zone", "Please restart gamehelper or change area/zone if you make any changes over here."));
                ImGui.SetNextItemWidth(UiFonts.BodySize * 17f);
                ImGui.InputText(L.Label("settings.ignore.monster_metadata_path", "Monster metadata path", "ToRemove"), ref monterPathToIgnore, 200);
                ImGuiHelper.ToolTip(
                    L.T(
                        "settings.common.path_match.tooltip",
                        "Path is going to be checked from left to right (i.e. String.StartsWith), up till the filter length."));
                ImGui.SameLine();
                if (ImGui.Button($"{L.T("settings.common.add", "Add")}##monsterPathToRemove") && !string.IsNullOrEmpty(monterPathToIgnore))
                {
                    Core.GHSettings.MonstersPathsToIgnore.Add(monterPathToIgnore);
                    monterPathToIgnore = string.Empty;
                }

                for (var i = Core.GHSettings.MonstersPathsToIgnore.Count - 1; i >= 0; i--)
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.Text(L.F("settings.common.path", "Path: {0}", Core.GHSettings.MonstersPathsToIgnore[i]));
                    ImGui.SameLine();
                    if (ImGui.Button($"{L.T("settings.common.delete", "Delete")}##{i}monsterPathToRemove"))
                    {
                        Core.GHSettings.MonstersPathsToIgnore.RemoveAt(i);
                    }
                }
            }
        }

        /// <summary>
        ///     Draws the ImGui widget for defining important NPCs.
        /// </summary>
        private static void DrawNPCWidget()
        {
            var isOpened = ImGui.CollapsingHeader(L.Title("settings.npc.title", "Special NPC Metadata Paths", "SpecialNpcMetadataPaths"));
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.npc.tooltip",
                    "In order to figure out the path, please open DV -> States -> InGameState -> CurrentAreaInstance -> Awake Entities -> Click Path -> see NPC path in the game world"));
            if (isOpened)
            {
                ImGui.TextWrapped(L.T("settings.common.restart_or_zone", "Please restart gamehelper or change area/zone if you make any changes over here."));
                ImGui.SetNextItemWidth(UiFonts.BodySize * 17f);
                ImGui.InputText(L.Label("settings.npc.path", "NPC Path", "specialNPCPath"), ref specialNpcPath, 200);
                ImGuiHelper.ToolTip(
                    L.T(
                        "settings.common.path_match.tooltip",
                        "Path is going to be checked from left to right (i.e. String.StartsWith), up till the filter length."));
                ImGui.SameLine();
                if (ImGui.Button($"{L.T("settings.common.add", "Add")}##specialNPCPath") && !string.IsNullOrEmpty(specialNpcPath))
                {
                    Core.GHSettings.SpecialNPCPaths.Add(specialNpcPath);
                    specialNpcPath = string.Empty;
                }

                for (var i = Core.GHSettings.SpecialNPCPaths.Count - 1; i >= 0; i--)
                {
                    ImGui.Text(L.F("settings.common.path", "Path: {0}", Core.GHSettings.SpecialNPCPaths[i]));
                    ImGui.SameLine();
                    if(ImGui.Button($"{L.T("settings.common.delete", "Delete")}##{i}specialNPCPath"))
                    {
                        Core.GHSettings.SpecialNPCPaths.RemoveAt(i);
                    }
                }
            }
        }

        /// <summary>
        ///     Draws the ImGui widget for defining important MiscellaneousObjects.
        /// </summary>
        private static void DrawMiscObjWidget()
        {
            var isOpened = ImGui.CollapsingHeader(L.Title("settings.object.title", "Special Objects Metadata Paths", "SpecialObjectsMetadataPaths"));
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.object.tooltip",
                    "In order to figure out the path, please open DV -> States -> InGameState -> CurrentAreaInstance -> Awake Entities -> Click Path -> see objects path in the game world"));
            if (isOpened)
            {
                ImGui.TextWrapped(L.T("settings.common.restart_or_zone", "Please restart gamehelper or change area/zone if you make any changes over here."));
                ImGui.SetNextItemWidth(UiFonts.BodySize * 17f);
                ImGui.InputText(L.Label("settings.object.path", "Object Path", "MiscObjWidgetPath"), ref specialMiscObjPath, 200);
                ImGuiHelper.ToolTip(
                    L.T(
                        "settings.common.path_match.tooltip",
                        "Path is going to be checked from left to right (i.e. String.StartsWith), up till the filter length."));
                ImGui.SameLine();
                ImGui.SetNextItemWidth(ImGui.GetFontSize() * 5);
                if (ImGui.InputInt($"{L.T("settings.common.group_number", "Group Number")}##MiscObjgroup", ref filterGroup) && filterGroup < 0)
                {
                    filterGroup = 0;
                }

                ImGui.SameLine();
                if (ImGui.Button($"{L.T("settings.common.add_lower", "add")}##MiscObjadd"))
                {
                    Core.GHSettings.SpecialMiscObjPaths.Add(new(specialMiscObjPath, filterGroup));
                    specialMiscObjPath = string.Empty;
                    filterGroup = 0;
                }

                for (var i = Core.GHSettings.SpecialMiscObjPaths.Count - 1; i >= 0; i--)
                {
                    ImGui.Text(L.F(
                        "settings.common.path_group",
                        "Path: {0}, GroupId: {1}",
                        Core.GHSettings.SpecialMiscObjPaths[i].path,
                        Core.GHSettings.SpecialMiscObjPaths[i].group));
                    ImGui.SameLine();
                    if (ImGui.Button($"{L.T("settings.common.delete", "Delete")}##MiscObjDel{i}"))
                    {
                        Core.GHSettings.SpecialMiscObjPaths.RemoveAt(i);
                    }
                }
            }
        }

        /// <summary>
        ///     Draws the ImGui widget for changing keyboard related settings
        /// </summary>
        private static void DrawInputConfigWidget()
        {
            ImGuiTheme.SectionHeader(L.T("settings.input.title", "Input Config"));
            Field(L.T("settings.input.key_timeout", "Key Timeout"));
            ImGui.DragInt("##KeyTimeout", ref Core.GHSettings.KeyPressTimeout, 0.2f, 60, 300);
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.input.key_timeout.tooltip",
                    "When GameOverlay press a key in the game, the key has to go to the GGG server for it to work. This process takes time equal to your latency x 3. During this time GameOverlay might press that key again. Set the key timeout value to latency x 3 so this doesn't happen. e.g. for 30ms latency, set it to 90ms. Also, do not go below 60 (due to server ticks), no matter how good your latency is."));
            Field(L.T("settings.input.settings_window_key", "Settings Window Key"));
            ImGuiHelper.NonContinuousEnumComboBox("##SettingsWindowKey", ref Core.GHSettings.MainMenuHotKey);
            Field(L.T("settings.input.disable_rendering_key", "Disable Rendering Key"));
            ImGuiHelper.NonContinuousEnumComboBox("##DisableRenderingKey", ref Core.GHSettings.DisableAllRenderingKey);
            Field(L.T("settings.input.element_finder_key", "Element Finder Key"));
            ImGuiHelper.NonContinuousEnumComboBox("##ElementFinderKey", ref Core.GHSettings.ElementFinderHotKey);
        }

        /// <summary>
        ///     Draws the imgui widget for enabling/disabling tools.
        /// </summary>
        private static void DrawToolsConfig()
        {
            ImGui.Checkbox(L.Label("settings.tools.performance_stats", "Performance Stats", "PerformanceStats"), ref Core.GHSettings.ShowPerfStats);
            if (Core.GHSettings.ShowPerfStats)
            {
                ImGui.Spacing();
                ImGui.SameLine();
                ImGui.Spacing();
                ImGui.SameLine();
                ImGui.Checkbox(L.Label("settings.tools.hide_when_background", "Hide when game is in background", "HidePerfStatsWhenBg"), ref Core.GHSettings.HidePerfStatsWhenBg);
                ImGui.Spacing();
                ImGui.SameLine();
                ImGui.Spacing();
                ImGui.SameLine();
                ImGui.Checkbox(L.Label("settings.tools.show_minimum_stats", "Show minimum stats", "MinimumPerfStats"), ref Core.GHSettings.MinimumPerfStats);
            }

            ImGui.Checkbox(L.Label("settings.tools.game_ui_explorer", "Game UiExplorer (GE)", "GameUiExplorer"), ref Core.GHSettings.ShowGameUiExplorer);
            ImGui.Checkbox(L.Label("settings.tools.element_finder", "Element Finder", "ElementFinder"), ref Core.GHSettings.ShowElementFinder);
            ImGui.Checkbox(L.Label("settings.tools.data_visualization", "Data Visualization (DV)", "DataVisualization"), ref Core.GHSettings.ShowDataVisualization);
            ImGui.Checkbox(L.Label("settings.tools.performance_profiler", "Performance Profiler", "PerformanceProfiler"), ref Core.GHSettings.ShowPerfProfiler);
            ImGui.Checkbox(L.Label("settings.tools.memory_read_diagnostics", "Memory Read Diagnostics", "MemoryReadDiagnostics"), ref Core.GHSettings.ShowMemoryDiagnostics);
            ImGui.Checkbox(L.Label("settings.tools.offset_helper", "OffsetHelper (OH)", "OffsetHelper"), ref Core.GHSettings.ShowOffsetHelper);
#if DEBUG
            ImGui.Checkbox(L.Label("settings.tools.krangled_passive_detector", "Krangled Passive Detector", "KrangledPassiveDetector"), ref Core.GHSettings.ShowKrangledPassiveDetector);
#endif
        }

        /// <summary>
        ///     Draws the imgui widget for showing misc config
        /// </summary>
        private static void DrawMiscConfig()
        {
            ImGuiTheme.SectionHeader(L.T("settings.misc.title", "Miscellaneous Config"));
            if (ImGui.Checkbox(L.Label("settings.misc.fix_taskbar", "Fix Taskbar not showing", "FixTaskbarNotShowing"), ref Core.GHSettings.FixTaskbarNotShowing))
            {
                if (Core.States.GameCurrentState != GameStateTypes.GameNotLoaded)
                {
                    CoroutineHandler.RaiseEvent(GameHelperEvents.OnMoved);
                }
            }

            ImGui.Checkbox(L.Label("settings.misc.disable_entity_processing", "Disable entity processing when in town or hideout", "DisableEntityProcessingInTownOrHideout"),
                ref Core.GHSettings.DisableEntityProcessingInTownOrHideout);
            ImGui.Checkbox(L.Label("settings.misc.hide_overlay_on_start", "Hide overlay settings upon start", "HideSettingWindowOnStart"), ref Core.GHSettings.HideSettingWindowOnStart);
            ImGui.Checkbox(L.Label("settings.misc.close_when_game_exit", "Close GameHelper when Game Exit", "CloseWhenGameExit"), ref Core.GHSettings.CloseWhenGameExit);
            if (ImGui.Checkbox(L.Label("settings.misc.vsync", "V-Sync", "VSync"), ref Core.Overlay.VSync))
            {
                Core.GHSettings.Vsync = Core.Overlay.VSync;
            }

            ImGui.BeginDisabled(Core.Overlay.VSync);
            Field(L.T("settings.misc.fps_limiter", "FPS Limiter (0 to disable)"));
            if (ImGui.InputInt("##FPSLimiter", ref Core.GHSettings.FPSLimit))
            {
                Core.Overlay.FPSLimit = Core.GHSettings.FPSLimit;
            }

            ImGui.EndDisabled();

            ImGuiHelper.ToolTip(
                L.T(
                    "settings.misc.fps_limiter.tooltip",
                    "WARNING: There is no rate limiter in GameHelper, once V-Sync is off,\nit's your responsibility to use external rate limiter e.g. NVIDIA Control Panel\n-> Manage 3D Settings -> Set Max Framerate to what your monitor support."));
            ImGui.Checkbox(L.Label("settings.misc.process_all_renderable", "Process all renderable entities", "ProcessAllRenderableEntities"), ref Core.GHSettings.ProcessAllRenderableEntities);
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.misc.process_all_renderable.tooltip",
                    "WARNING: This will greatly reduce GH speed as well as increase crashes/glitches. Always keep it unchecked."));
            ImGui.Checkbox(L.Label("settings.misc.disable_debug_counters", "Disable debug counters (do it on 6 man party + juiced maps only)", "DisableAllCounters"), ref Core.GHSettings.DisableAllCounters);
            ImGui.AlignTextToFramePadding();
            ImGui.Text(L.T("settings.misc.entity_max_degree", "Entity MaxDegreeOfParallelism"));
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.misc.entity_max_degree.tooltip",
                    "This limits the entity reading algorithm to a set number of CPUs. Select -1 to disable this limit. Use Task Manager CPU usage stat + Misc Tools -> performance stats to figure out best FPS to CPU usage ratio."));
            ImGui.SameLine();
            if (ImGui.RadioButton("-1", Core.GHSettings.EntityReaderMaxDegreeOfParallelism == -1))
            {
                Core.GHSettings.EntityReaderMaxDegreeOfParallelism = -1;
            }
            ImGui.SameLine();

            for (var i = 2; i < 128; i*=2)
            {
                if (ImGui.RadioButton(i.ToString(), Core.GHSettings.EntityReaderMaxDegreeOfParallelism == i))
                {
                    Core.GHSettings.EntityReaderMaxDegreeOfParallelism = i;
                }

                if (i*2 < 128)
                {
                    ImGui.SameLine();
                }
            }

            ImGui.Checkbox(L.Label("settings.misc.is_taiwan_client", "Is Taiwan client", "IsTaiwanClient"), ref Core.GHSettings.IsTaiwanClient);

            ImGuiTheme.SectionHeader(
                L.T("settings.misc.entity_staleness", "Entity Staleness Fixes"),
                L.T(
                    "settings.misc.entity_staleness.tooltip",
                    "These options help detect and fix stale entity data (e.g. NPCs that teleport but keep old position in memory)."));

            ImGui.Checkbox(L.Label("settings.misc.enable_npc_cleanup", "Enable NPC entity cleanup", "EnableNpcEntityCleanup"), ref Core.GHSettings.EnableNpcEntityCleanup);
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.misc.enable_npc_cleanup.tooltip",
                    "Include NPC entities in the removal logic when they go invalid.\nPrevents stale NPC entities from lingering in the entity dictionary."));

            ImGui.Checkbox(L.Label("settings.misc.enable_stale_cleanup", "Enable stale entity cleanup", "EnableStaleEntityCleanup"), ref Core.GHSettings.EnableStaleEntityCleanup);
            ImGuiHelper.ToolTip(
                L.T(
                    "settings.misc.enable_stale_cleanup.tooltip",
                    "Remove any entity that stays invalid for many consecutive frames,\nregardless of entity type. Catches NPCs and other entities that\nthe default cleanup misses."));

            if (Core.GHSettings.EnableStaleEntityCleanup)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(UiFonts.BodySize * 6f);
                ImGui.InputInt(L.Label("settings.misc.threshold_frames", "threshold (frames)", "StaleEntityFrameThreshold"), ref Core.GHSettings.StaleEntityFrameThreshold);
                if (Core.GHSettings.StaleEntityFrameThreshold < 10)
                    Core.GHSettings.StaleEntityFrameThreshold = 10;
            }
        }

        /// <summary>
        ///     Draws the imgui widget for reloading plugins
        /// </summary>
        private static void DrawReloadPluginWidget()
        {
#if DEBUG
            if (ImGui.CollapsingHeader(L.Title("settings.reload.title", "Reload Plugin", "ReloadPlugin")))
            {
                ImGuiHelper.IEnumerableComboBox<string>(L.Label("settings.reload.plugins", "Plugins", "ReloadPlugins"), PManager.PluginNames, ref pluginForHotReload);
                ImGui.BeginDisabled(!pluginLoaded || string.IsNullOrEmpty(pluginForHotReload));
                if (ImGui.Button(L.Label("settings.reload.unload", "Unload Plugin", "UnloadPlugin")))
                {
                    if (PManager.UnloadPlugin(pluginForHotReload))
                    {
                        pluginLoaded = false;
                    }
                }

                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(pluginLoaded || string.IsNullOrEmpty(pluginForHotReload));
                if (ImGui.Button(L.Label("settings.reload.load", "Load Plugin", "LoadPlugin")))
                {
                    if (PManager.LoadPlugin(pluginForHotReload))
                    {
                        pluginLoaded = true;
                    }
                }

                ImGui.EndDisabled();
            }
#endif
        }

        /// <summary>
        ///     Draws the closing confirmation popup on ImGui.
        /// </summary>
        private static void DrawConfirmationPopup()
        {
            ImGui.SetNextWindowPos(new Vector2(Core.Overlay.Size.Width / 3f, Core.Overlay.Size.Height / 3f));
            if (ImGui.BeginPopup("GameHelperCloseConfirmation"))
            {
                ImGui.Text(L.T("settings.confirm.quit", "Do you want to quit the GameHelper overlay?"));
                ImGui.Separator();
                if (ImGui.Button(L.Label("settings.confirm.yes", "Yes", "ConfirmQuitYes"), new Vector2(ImGui.GetContentRegionAvail().X / 2f, ImGui.GetTextLineHeight() * 2)))
                {
                    Core.GHSettings.IsOverlayRunning = false;
                    ImGui.CloseCurrentPopup();
                    isOverlayRunningLocal = true;
                }

                ImGui.SameLine();
                if (ImGui.Button(L.Label("settings.confirm.no", "No", "ConfirmQuitNo"), new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetTextLineHeight() * 2)))
                {
                    ImGui.CloseCurrentPopup();
                    isOverlayRunningLocal = true;
                }

                ImGui.EndPopup();
            }
        }

        /// <summary>
        ///     Hides the overlay on startup.
        /// </summary>
        private static void HideOnStartCheck()
        {
            if (Core.GHSettings.HideSettingWindowOnStart)
            {
                isSettingsWindowVisible = false;
            }
        }

        /// <summary>
        ///     Draws the Settings Window.
        /// </summary>
        /// <returns>co-routine IWait.</returns>
        private static IEnumerator<Wait> RenderCoroutine()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.OnRender);
                if (Utils.IsKeyPressedAndNotTimeout(Core.GHSettings.MainMenuHotKey))
                {
                    if (isSettingsWindowVisible)
                    {
                        HideSettingsWindow();
                    }
                    else
                    {
                        isSettingsWindowVisible = true;
                        ImGui.GetIO().WantCaptureMouse = true;
                    }
                }

                Core.IsSettingsMenuOpen = isSettingsWindowVisible;
                if (!isSettingsWindowVisible)
                {
                    continue;
                }

                ImGui.SetNextWindowSizeConstraints(new Vector2(800, 600), Vector2.One * float.MaxValue);
                var isVisible = UiWindow.Begin(
                    "###GameOverlaySettings",
                    ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar |
                    ImGuiWindowFlags.NoScrollWithMouse);
                if (isVisible)
                {
                    DrawTitleBar();
                }

                if (!isOverlayRunningLocal)
                {
                    ImGui.OpenPopup("GameHelperCloseConfirmation");
                }

                DrawConfirmationPopup();
                if (!Core.GHSettings.IsOverlayRunning)
                {
                    CoroutineHandler.RaiseEvent(GameHelperEvents.TimeToSaveAllSettings);
                }

                if (!isVisible)
                {
                    ImGui.End();
                    continue;
                }

                DrawSettingsLayout();
                ImGui.End();
            }
        }

        /// <summary>
        ///     Saves the GameHelper settings to disk.
        /// </summary>
        /// <returns>co-routine IWait.</returns>
        private static IEnumerator<Wait> SaveCoroutine()
        {
            while (true)
            {
                yield return new Wait(GameHelperEvents.TimeToSaveAllSettings);
                JsonHelper.SafeToFile(Core.GHSettings, State.CoreSettingFile);
            }
        }
    }
}

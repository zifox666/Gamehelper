namespace StashUtility
{
    using GameHelper.Ui;
    using GameHelper.Plugin;
    using GameHelper.Utils;
    using ImGuiNET;
    using System;
    using System.Linq;
    using System.Numerics;

    public sealed partial class StashUtilityCore
    {
        private int stashTablets, stashTabletHits, bagTablets, bagTabletHits;
        private string simpleTabletSearch = "";
        private bool selectedTabletsOnly;

        private string TabletLabel(string type) =>
            PluginText.T("stashutility.tablet.category." + type.Replace(" ", ""), type);

        private string TabletName(Models.TabletMod mod) =>
            PluginText.T("stashutility.tablet.mod." + mod.Id, mod.Name);

        private bool TabletSearch(Models.TabletMod mod, string search) =>
            TabletName(mod).Contains(search, StringComparison.OrdinalIgnoreCase) ||
            mod.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            mod.Id.Contains(search, StringComparison.OrdinalIgnoreCase);

        private void DrawSimpleTablets()
        {
            string T(string key, string fallback) => PluginText.T("stashutility.tablet.quick." + key, fallback);
            ImGui.Checkbox(PluginText.T("stashutility.enable_tablet_manager", "Enable Tablet Manager"), ref Settings.EnableTabletManager);
            if (!Settings.EnableTabletManager) return;
            ImGui.SameLine();
            ImGui.Checkbox(PluginText.T("stashutility.simple.outline", "Draw borders"), ref Settings.ShowTabletModBorder);
            ImGui.TextColored(ImGuiTheme.Accent,
                PluginText.F("stashutility.tablet.quick.matches", "Tablets   Stash {0}/{1}    Bag {2}/{3}",
                    stashTabletHits, stashTablets, bagTabletHits, bagTablets));

            var filter = Settings.QuickTablets;
            ImGui.Checkbox(T("enabled", "Use quick rules instead of expert tablet rules"), ref filter.Enabled);
            if (!filter.Enabled) return;
            ImGui.TextWrapped(T("hint", "Choose a preset or set conditions below. Presets replace quick rules. Empty rules match nothing."));
            void Preset(string key, string label, string type, params string[] ids)
            {
                if (!ImGui.Button(T(key, label))) return;
                Settings.QuickTablets = filter = new TabletFilter { Enabled = true, Type = type };
                foreach (var id in ids) filter.Wanted.Add("Tower" + id, 0);
                simpleTabletSearch = "";
                selectedTabletsOnly = false;
            }

            Preset("loot", "Loot", "", "DroppedItemRarityIncrease", "MonsterEffectiveness", "RarePackIncrease");
            ImGui.SameLine();
            Preset("density", "Density", "", "PackSizeIncrease", "MagicPackIncrease", "RarePackIncrease");
            ImGui.SameLine();
            Preset("xp", "XP", "", "ExperienceGainIncrease", "PackSizeIncrease", "MagicPackIncrease");
            ImGui.SameLine();
            Preset("boss", "Boss", "Overseer Tablet", "MapBossQuantity", "MapBossRarity");
            ImGui.SameLine();
            Preset("reset", "Clear", "");
            Preset("ritual", "Ritual", "Ritual Tablet", "RitualOmenChance", "RitualAdditionalReroll", "RitualRerollCostIncrease", "RitualTributeIncrease");
            ImGui.SameLine();
            Preset("breach", "Breach", "Breach Tablet", "BreachHivebloodQuantity", "BreachWombgiftQuantity", "BreachMonsterQuantity");
            ImGui.SameLine();
            Preset("abyss", "Abyss", "Abyss Tablet", "AbyssExtraTickets", "AbyssAdditionalChance", "Abyss4AdditionalChance");
            ImGui.SameLine();
            Preset("fog", "Delirium", "Delirium Tablet", "DeliriumMonsterSplinterIncrease", "DeliriumPackSizeIncrease", "DeliriumFogPersistence");
            ImGui.SameLine();
            Preset("temple", "Temple", "Temple Tablet", "IncursionTokenChance", "IncursionBossChance", "IncursionExtraPacks");
            ImGui.SameLine();
            Preset("exp", "Expedition", "Expedition Tablet", "ExpeditionLogbookIncrease", "ExpeditionRunicMonsters", "ExpeditionChanceForTwinnedElites");

            var types = StashUtilitySettings.TabletTypes.Prepend("").ToArray();
            var labels = types.Select(t => t == "" ? T("any", "Any") : TabletLabel(t)).ToArray();
            int index = Math.Max(0, Array.IndexOf(types, filter.Type));
            ImGui.SetNextItemWidth(160);
            if (ImGui.Combo(T("type", "Type"), ref index, labels, labels.Length))
            {
                filter.Type = types[index];
                if (index != 0)
                {
                    foreach (var m in Data.ModDatabase.AllTabletMods.Where(m => m.Category != "General" && m.Category + " Tablet" != filter.Type))
                    {
                        filter.Wanted.Remove(m.Id);
                        filter.Required.Remove(m.Id);
                        filter.Excluded.Remove(m.Id);
                    }
                }
            }
            ImGuiHelper.ToolTip(T("typeHint", "Changing type removes incompatible mechanic rules."));
            string[] rarities = { T("any", "Any"), T("normal", "Normal"), T("magic", "Magic"), T("rare", "Rare"), T("unique", "Unique") };
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100);
            ImGui.Combo(T("rarity", "Rarity"), ref filter.RarityIndex, rarities, rarities.Length);
            ImGui.SetNextItemWidth(160);
            ImGui.SliderInt(PluginText.T("stashutility.simple.minmods", "Min explicit mods"), ref filter.MinMods, 0, 4, "%d", ImGuiSliderFlags.AlwaysClamp);
            ImGui.Checkbox(T("all", "Require all wanted mods"), ref filter.RequireAll);
            int optional = filter.Wanted.Count - filter.Required.Count;
            filter.MinimumWanted = Math.Clamp(filter.MinimumWanted, 1, Math.Max(1, optional));
            if (!filter.RequireAll && optional > 1)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(100);
                ImGui.SliderInt(T("minimum", "Min optional hits"), ref filter.MinimumWanted, 1, optional, "%d", ImGuiSliderFlags.AlwaysClamp);
            }
            ImGui.TextWrapped(T("rules", "Match all required mods plus any remaining wanted mod if selected. Exclusions always veto. Zero accepts any roll."));
            ImGui.SetNextItemWidth(210);
            ImGui.InputTextWithHint("##tabletSearch", T("search", "Search mods or IDs"), ref simpleTabletSearch, 80);
            ImGui.SameLine();
            ImGui.Checkbox(PluginText.F("stashutility.tablet.quick.selected", "Selected only ({0} / {1})", filter.Wanted.Count, filter.Excluded.Count) + "###selected", ref selectedTabletsOnly);

            if (ImGui.BeginChild("QuickTabletMods", new Vector2(0, 340), ImGuiChildFlags.Borders))
            {
                string group = "";
                foreach (var mod in Data.ModDatabase.AllTabletMods)
                {
                    bool want = filter.Wanted.TryGetValue(mod.Id, out int roll);
                    bool avoid = filter.Excluded.Contains(mod.Id);
                    if (selectedTabletsOnly && !want && !avoid) continue;
                    if (index != 0 && mod.Category != "General" && mod.Category + " Tablet" != filter.Type) continue;
                    if (!TabletSearch(mod, simpleTabletSearch)) continue;
                    if (group != mod.Category)
                    {
                        group = mod.Category;
                        ImGui.SeparatorText(TabletLabel(group == "General" ? group : group + " Tablet"));
                    }
                    ImGui.PushID(mod.Id);
                    if (ImGui.Checkbox(T("want", "Want"), ref want))
                    {
                        if (want) { filter.Wanted[mod.Id] = 0; filter.Excluded.Remove(mod.Id); avoid = false; }
                        else { filter.Wanted.Remove(mod.Id); filter.Required.Remove(mod.Id); }
                    }
                    ImGui.SameLine();
                    if (ImGui.Checkbox(T("avoid", "Avoid"), ref avoid))
                    {
                        if (avoid) { filter.Excluded.Add(mod.Id); filter.Wanted.Remove(mod.Id); filter.Required.Remove(mod.Id); want = false; }
                        else filter.Excluded.Remove(mod.Id);
                    }
                    ImGui.SameLine();
                    var range = mod.MaxRoll > mod.MinRoll ? $"  {mod.MinRoll}–{mod.MaxRoll}" + (mod.Name.Contains('%') ? "%" : "") : "";
                    ImGui.TextWrapped((TabletName(mod) + range).Replace("%", "%%"));
                    ImGuiHelper.ToolTip(mod.Id);
                    if (want && !filter.RequireAll)
                    {
                        bool required = filter.Required.Contains(mod.Id);
                        if (ImGui.Checkbox(T("required", "Required"), ref required))
                        {
                            if (required) filter.Required.Add(mod.Id);
                            else filter.Required.Remove(mod.Id);
                        }
                        if (mod.MaxRoll > mod.MinRoll) ImGui.SameLine();
                    }
                    if (want && mod.MaxRoll > mod.MinRoll)
                    {
                        ImGui.SetNextItemWidth(210);
                        if (ImGui.SliderInt(T("roll", "Minimum roll"), ref roll, 0, (int)mod.MaxRoll, "%d", ImGuiSliderFlags.AlwaysClamp))
                            filter.Wanted[mod.Id] = roll;
                    }
                    ImGui.PopID();
                }
                if (group == "") ImGui.TextDisabled(T("empty", "No matching modifiers"));
            }
            ImGui.EndChild();
        }
    }
}

// <copyright file="StashValueCore.cs" company="zx0CF1">
// Copyright (c) zx0CF1. All rights reserved.
// </copyright>

namespace StashValue
{
    // Adapted and inspired by LootValue (GameHelper2 upstream) and RitualHelper (by caio).
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Numerics;
    using System.Reflection;
    using System.Text.RegularExpressions;
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;
    using GameOffsets.Natives;
    using GameOffsets.Objects.UiElement;
    using ImGuiNET;
    using Newtonsoft.Json;

    /// <summary>
    ///     StashValue plugin — prices items inside the player's stash when opened
    ///     and overlays their values directly on the stash item slots.
    /// </summary>
    public sealed class StashValueCore : PCore<StashValueSettings>
    {
        private IReadOnlyList<VisibleStashSlots.Slot>? lastSnapshot;
        private readonly List<SlotInfo> priced = new();
        private readonly Dictionary<VisibleStashSlots.Slot, string> priceLabels = new(ReferenceEqualityComparer.Instance);
        private DateTime pricedAt;

        private string SettingPathname => Path.Join(this.DllDirectory, "config", "settings.txt");

        private string L(string key, string fallback) => this.PluginText.T(key, fallback);

        private string F(string key, string fallback, params object[] args) => this.PluginText.F(key, fallback, args);

        /// <inheritdoc/>
        public override void OnEnable(bool isGameOpened)
        {
            if (File.Exists(this.SettingPathname))
            {
                try
                {
                    this.Settings = JsonConvert.DeserializeObject<StashValueSettings>(File.ReadAllText(this.SettingPathname)) ?? new StashValueSettings();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[StashValue] Failed to load settings: {ex.Message}");
                    this.Settings = new StashValueSettings();
                }
            }

            if (!Settings.LeagueMigrated)
            {
                if (string.Equals(Settings.League, "Runes of Aldur", StringComparison.OrdinalIgnoreCase))
                    Settings.League = "Conquerors of Wraeclast";
                Settings.LeagueMigrated = true;
                SaveSettings();
            }

            PoeNinjaPriceFetcher.Configure(this.Settings.PriceSource, this.Settings.League ?? string.Empty, this.Settings.RefreshIntervalMin);
            PoeNinjaPriceFetcher.Initialize(this.DllDirectory);
        }

        /// <inheritdoc/>
        public override void OnDisable()
        {
            lastSnapshot = null;
            priced.Clear();
            priceLabels.Clear();
        }

        /// <inheritdoc/>
        public override void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(this.SettingPathname) ?? string.Empty);
                File.WriteAllText(this.SettingPathname, JsonConvert.SerializeObject(this.Settings, Formatting.Indented));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[StashValue] Failed to save settings: {ex.Message}");
            }
        }

        /// <inheritdoc/>
        public override void DrawSettings()
        {
            var changed = false;
            changed |= ImGui.Checkbox(this.L("stashvalue.show_stash", "Show stash item prices"), ref this.Settings.ShowOverlay);
            changed |= ImGui.Checkbox(this.L("stashvalue.show_inventory", "Show inventory item prices"), ref this.Settings.ShowInventoryOverlay);
            changed |= ImGui.Checkbox(this.L("stashvalue.hide_hover", "Hide price when hovering item"), ref this.Settings.HidePriceOnHover);

            var maxThreshold = this.Settings.DisplayCurrency switch
            {
                0 => 100f,   // Divine
                1 => 200f,   // Exalted
                _ => 1000f   // Chaos
            };
            var currencyLabel = this.Settings.DisplayCurrency switch
            {
                0 => "div",
                1 => "ex",
                _ => "c"
            };
            this.Settings.MinValueEx = Math.Clamp(this.Settings.MinValueEx, 0.0f, maxThreshold);
            changed |= ImGui.SliderFloat($"{this.L("stashvalue.min_threshold", "Min Price Threshold")} ({currencyLabel})##threshold", ref this.Settings.MinValueEx, 0.0f, maxThreshold, $"%.2f {currencyLabel}");

            changed |= ImGui.Checkbox(this.L("stashvalue.debug", "Show Debug Info (Draw Boxes & Diagnostics)"), ref this.Settings.ShowDebugInfo);

            ImGui.Separator();
            ImGui.Text(this.L("stashvalue.display_currency", "Display Currency"));
            if (ImGui.RadioButton(this.L("stashvalue.chaos", "Chaos"), this.Settings.DisplayCurrency == 2)) { this.Settings.DisplayCurrency = 2; changed = true; }
            ImGui.SameLine();
            if (ImGui.RadioButton(this.L("stashvalue.exalted", "Exalted"), this.Settings.DisplayCurrency == 1)) { this.Settings.DisplayCurrency = 1; changed = true; }
            ImGui.SameLine();
            if (ImGui.RadioButton(this.L("stashvalue.divine", "Divine"), this.Settings.DisplayCurrency == 0)) { this.Settings.DisplayCurrency = 0; changed = true; }

            changed |= ImGui.SliderFloat(this.L("stashvalue.font_scale", "Font Scale"), ref this.Settings.PriceFontScale, 0.5f, 2f, "%.2f");
            changed |= ImGui.SliderFloat(this.L("stashvalue.offset_x", "Horizontal Offset"), ref this.Settings.PriceOffsetX, -50f, 50f);
            changed |= ImGui.SliderFloat(this.L("stashvalue.offset_y", "Vertical Offset"), ref this.Settings.PriceOffsetY, -50f, 50f);
            changed |= ImGui.ColorEdit4(this.L("stashvalue.text_color", "Text Color"), ref this.Settings.TextColor);

            ImGui.Separator();
            ImGui.Text(this.L("stashvalue.price_source", "Price Source"));
            if (ImGui.RadioButton("poe2scout", this.Settings.PriceSource == PoeNinjaPriceFetcher.SourcePoe2Scout))
            {
                this.Settings.PriceSource = PoeNinjaPriceFetcher.SourcePoe2Scout;
                changed = true;
            }
            ImGui.SameLine();
            if (ImGui.RadioButton("poe.ninja", this.Settings.PriceSource == PoeNinjaPriceFetcher.SourcePoeNinja))
            {
                this.Settings.PriceSource = PoeNinjaPriceFetcher.SourcePoeNinja;
                changed = true;
            }

            changed |= ImGui.InputText(this.L("stashvalue.league", "League"), ref this.Settings.League, 64);
            changed |= ImGui.SliderInt(this.L("stashvalue.refresh_interval", "Refresh interval (min)"), ref this.Settings.RefreshIntervalMin, 1, 120);

            if (changed)
            {
                this.SaveSettings();
            }

            if (ImGui.Button(this.L("stashvalue.refresh_now", "Refresh prices now")))
            {
                PoeNinjaPriceFetcher.Configure(this.Settings.PriceSource, this.Settings.League ?? string.Empty, this.Settings.RefreshIntervalMin);
                PoeNinjaPriceFetcher.ForceRefresh(this.DllDirectory, ignoreCooldown: true);
            }

            ImGui.SameLine();
            if (PoeNinjaPriceFetcher.IsFetching)
            {
                ImGui.TextColored(new Vector4(0.7f, 0.7f, 0.2f, 1f), this.L("stashvalue.loading", "Loading..."));
            }
            else if (PoeNinjaPriceFetcher.LastFetchUtc > DateTime.MinValue)
            {
                var mins = Math.Max(0, (int)(DateTime.UtcNow - PoeNinjaPriceFetcher.LastFetchUtc).TotalMinutes);
                ImGui.TextColored(new Vector4(0.5f, 0.8f, 0.5f, 1f), this.F("stashvalue.loaded", "{0} items | {1} min ago", PoeNinjaPriceFetcher.LoadedItemCount, mins));
            }
        }

        private void DrawDebugWindow()
        {
            ImGui.Begin("StashValue Debugger");
            ImGui.Text($"Stash: {priced.Count(s => !s.Inventory)} | Inventory: {priced.Count(s => s.Inventory)} | Priced: {priced.Count(s => s.ValueText.Length > 0)}");
            var gameUi = Core.States.InGameStateObject.GameUi;
            if (gameUi != null)
            {
                ImGui.Text($"LeftPanel: {gameUi.LeftPanel.Address.ToString("X")} | Visible: {gameUi.LeftPanel.IsVisible}");
                ImGui.Text($"RightPanel: {gameUi.RightPanel.Address.ToString("X")} | Visible: {gameUi.RightPanel.IsVisible}");
            }
            else
            {
                ImGui.Text("GameUi is NULL");
            }

            var serverData = Core.States.InGameStateObject.CurrentAreaInstance.ServerDataObject;
            if (serverData != null)
            {
                var propInfo = typeof(ServerData).GetProperty("PlayerInventories", BindingFlags.Instance | BindingFlags.NonPublic);
                var playerInventories = propInfo?.GetValue(serverData) as Dictionary<InventoryName, IntPtr>;
                ImGui.Text($"PlayerInventories: {(playerInventories != null ? "Found" : "Not Found")}");
                if (playerInventories != null)
                {
                    foreach (var kvp in playerInventories)
                    {
                        ImGui.Text($"Inv {kvp.Key} ({(int)kvp.Key}): {kvp.Value.ToString("X")}");
                    }
                }
            }
            else
            {
                ImGui.Text("ServerData is NULL");
            }
            ImGui.End();
        }

        /// <inheritdoc/>
        public override void DrawUI()
        {
            if (Core.States.GameCurrentState != GameStateTypes.InGameState) return;

            PoeNinjaPriceFetcher.Configure(this.Settings.PriceSource, this.Settings.League ?? string.Empty, this.Settings.RefreshIntervalMin);
            PoeNinjaPriceFetcher.RefreshIfNeeded();

            if (this.Settings.ShowDebugInfo)
            {
                this.DrawDebugWindow();
            }

            if (!this.Settings.ShowOverlay && !this.Settings.ShowInventoryOverlay && !this.Settings.ShowDebugInfo)
            {
                return;
            }

            var gameUi = Core.States.InGameStateObject.GameUi;
            if (gameUi == null || gameUi.Address == IntPtr.Zero)
            {
                return;
            }

            var snapshot = VisibleStashSlots.Read();
            if (!ReferenceEquals(snapshot, lastSnapshot))
            {
                var fetched = PoeNinjaPriceFetcher.LastFetchUtc;
                var previous = new Dictionary<VisibleStashSlots.Slot, string>(priceLabels, ReferenceEqualityComparer.Instance);
                priceLabels.Clear();
                priced.Clear();
                foreach (var slot in snapshot)
                {
                    if (!Settings.ShowDebugInfo && !(slot.Inventory ? Settings.ShowInventoryOverlay : Settings.ShowOverlay)) continue;
                    if (!previous.TryGetValue(slot, out var value) || Core.IsSettingsMenuOpen || pricedAt != fetched)
                    {
                        var item = slot.ReadItem();
                        if (item == null || !TryPriceItem(item, out value)) value = string.Empty;
                    }
                    priceLabels[slot] = value;
                    priced.Add(new SlotInfo(slot.Address, slot.Position, slot.Size, value, slot.Inventory));
                }
                pricedAt = fetched;
                lastSnapshot = snapshot;
            }
            DrawSlots(priced);
        }

        private readonly record struct SlotInfo(IntPtr Ptr, Vector2 Pos, Vector2 Size, string ValueText, bool Inventory);

        private void DrawSlots(List<SlotInfo> slots)
        {
            var mouse = ImGui.GetIO().MousePos;
            var fg = ImGui.GetForegroundDrawList();
            var font = ImGui.GetFont();
            var baseFontSize = ImGui.GetFontSize();
            var fontSize = baseFontSize * this.Settings.PriceFontScale;

            foreach (var slot in slots)
            {
                if (Settings.ShowDebugInfo)
                {
                    fg.AddRect(slot.Pos, slot.Pos + slot.Size, 0xFFFF00FFu, 0f, ImDrawFlags.None, 2f);
                    fg.AddText(font, fontSize, slot.Pos, 0xFFFFFFFFu, $"E: {slot.Ptr.ToString("X")}");
                }

                if (slot.Inventory ? Settings.ShowInventoryOverlay : Settings.ShowOverlay)
                {
                    if (Settings.HidePriceOnHover && !Core.GHSettings.EnableControllerMode &&
                        mouse.X >= slot.Pos.X && mouse.X < slot.Pos.X + slot.Size.X &&
                        mouse.Y >= slot.Pos.Y && mouse.Y < slot.Pos.Y + slot.Size.Y)
                    {
                        continue;
                    }

                    var valueText = slot.ValueText;
                    if (!string.IsNullOrEmpty(valueText))
                    {
                        try
                        {
                            var textWidth = ImGui.CalcTextSize(valueText).X * this.Settings.PriceFontScale;
                            var drawPos = new Vector2(
                                slot.Pos.X + this.Settings.PriceOffsetX,
                                slot.Pos.Y + slot.Size.Y - fontSize + this.Settings.PriceOffsetY);

                            // Draw background chip
                            fg.AddRectFilled(
                                drawPos - new Vector2(3f, 1f),
                                drawPos + new Vector2(textWidth + 3f, fontSize + 1f),
                                0xB0000000u,
                                3f);

                            // Draw shadowed text
                            fg.AddText(font, fontSize, drawPos + new Vector2(1f, 1f), 0xCC000000u, valueText);
                            fg.AddText(font, fontSize, drawPos, ImGui.ColorConvertFloat4ToU32(this.Settings.TextColor), valueText);
                        }
                        catch
                        {
                            // Stale/freed element
                        }
                    }
                }
            }
        }

        private bool TryPriceItem(Item item, out string valueText)
        {
            valueText = string.Empty;

            var rarity = Rarity.Normal;
            if (item.TryGetComponent<Mods>(out var mods)) rarity = mods.Rarity;

            var baseName = item.TryGetComponent<Base>(out var baseComp) ? baseComp.BaseItemName?.Trim() ?? string.Empty : string.Empty;
            var artBasename = item.TryGetComponent<RenderItem>(out var renderItem) ? ExtractArtBasename(renderItem.ResourcePath) : string.Empty;
            var fullItemPath = item.Path ?? string.Empty;
            var internalName = fullItemPath.Contains('/') ? fullItemPath[(fullItemPath.LastIndexOf('/') + 1)..] : fullItemPath;

            var itemName = baseName;
            if (rarity == Rarity.Unique && !string.IsNullOrEmpty(artBasename))
            {
                foreach (var key in ArtKeyVariants(artBasename))
                {
                    if (PoeNinjaPriceFetcher.TryResolveDisplayName(key, out var uniqueName) &&
                        !PoeNinjaPriceFetcher.IsGenericLookupName(uniqueName))
                    {
                        itemName = uniqueName;
                        break;
                    }

                    if (PoeNinjaPriceFetcher.HasPriceDataForName(key))
                    {
                        itemName = key;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(itemName)) itemName = internalName;

            var modLines = ItemModHelper.GetModLines(item);
            var price = PoeNinjaPriceFetcher.GetPrice(itemName, modLines, internalName, fullItemPath);
            if (price == null) return false;

            var stack = item.TryGetComponent<Stack>(out var stackComp) && stackComp.Count > 1 ? stackComp.Count : 1;
            var priceChaos = price.PriceChaos * stack;

            var priced = new PoeNinjaPrice { PriceChaos = priceChaos };
            var (displayValue, displayCurrency) = PoeNinjaPriceFetcher.GetDisplayPrice(priced, this.Settings.DisplayCurrency);

            if (this.Settings.MinValueEx > 0f && displayValue < this.Settings.MinValueEx)
            {
                return false;
            }

            valueText = FormatValue(displayValue, displayCurrency);
            return true;
        }

        private static string FormatValue(double value, string currency) => currency switch
        {
            "divine" => value.ToString("0.00", CultureInfo.InvariantCulture) + " div",
            "chaos" => value.ToString("0.#", CultureInfo.InvariantCulture) + " c",
            _ => value.ToString("0.#", CultureInfo.InvariantCulture) + " ex",
        };

        private static string ExtractArtBasename(string? artPath)
        {
            if (string.IsNullOrWhiteSpace(artPath)) return string.Empty;
            var slash = artPath.LastIndexOfAny(new[] { '/', '\\' });
            var file = slash >= 0 && slash < artPath.Length - 1 ? artPath[(slash + 1)..] : artPath;
            var dot = file.LastIndexOf('.');
            return dot > 0 ? file[..dot] : file;
        }

        private static IEnumerable<string> ArtKeyVariants(string artBasename)
        {
            if (string.IsNullOrWhiteSpace(artBasename)) yield break;
            yield return artBasename;
            if (artBasename.StartsWith("The", StringComparison.OrdinalIgnoreCase) && artBasename.Length > 3)
                yield return artBasename[3..];
            else
                yield return "The" + artBasename;
        }
    }

    /// <summary>
    ///     Module initializer to dynamically resolve GameHelper vs GameHelper.App assembly references.
    /// </summary>
#pragma warning disable CA2255
    public static class StashValueModuleInitializer
    {
        /// <summary>
        ///     Initializes the assembly resolution redirection.
        /// </summary>
        [System.Runtime.CompilerServices.ModuleInitializer]
        public static void Initialize()
        {
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                var requestedName = new System.Reflection.AssemblyName(args.Name).Name;
                if (requestedName == "GameHelper" || requestedName == "GameHelper.App")
                {
                    var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                    return assemblies.FirstOrDefault(a => 
                        a.GetName().Name == "GameHelper" || a.GetName().Name == "GameHelper.App");
                }
                return null;
            };
        }
    }
#pragma warning restore CA2255
}

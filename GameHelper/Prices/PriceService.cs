// <copyright file="PriceService.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

#nullable enable

namespace GameHelper.Prices
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using GameHelper.Localization;
    using GameHelper.Plugin;
    using GameHelper.Ui;
    using ImGuiNET;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using L = GameHelper.Localization.OverlayLocalization;

    /// <summary>The price lists a plugin can ask for.</summary>
    [Flags]
    public enum PriceData
    {
        None = 0,

        /// <summary><see cref="MarketPrices"/>: by item name, from the selected source.</summary>
        Market = 1,

        /// <summary><see cref="PriceService.Ninja"/>: by art id, always from poe.ninja.</summary>
        Ninja = 2,
    }

    /// <summary>
    ///     The single place prices are downloaded and cached. Plugins call <see cref="Need"/> while they
    ///     are active and read <see cref="MarketPrices"/> or <see cref="Ninja"/>; only lists somebody
    ///     needs are downloaded.
    /// </summary>
    public static class PriceService
    {
        private const int MinInterval = 5;
        private const int MaxInterval = 120;

        private static readonly TimeSpan DemandLifetime = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan ManualCooldown = TimeSpan.FromSeconds(30);

        // Plugins start one after another; wait for all of them before the first download.
        private static readonly TimeSpan GatherDelay = TimeSpan.FromSeconds(2);

        private static readonly object Gate = new();
        private static PriceSettings settings = new();
        private static DateTime marketNeededUtc;
        private static DateTime ninjaNeededUtc;
        private static PriceData loaded;
        private static DateTime nextCheckUtc;
        private static DateTime nextLeagueListUtc;
        private static DateTime retryUtc;
        private static int failures;
        private static DateTime lastRefreshUtc;
        private static volatile bool isRefreshing;
        private static string replacedLeague = string.Empty;

        /// <summary>poe.ninja prices by language-independent art id and by name, in Exalted.</summary>
        public static NinjaPrices Ninja { get; } = new();

        public static bool IsRefreshing => isRefreshing;

        public static string League => settings.League;

        private static string SettingsFile => Path.Combine(UserStorage.Root, "configs", "price_settings.json");

        /// <summary>Marks price lists as in use. Cheap enough to call every frame.</summary>
        public static void Need(PriceData data)
        {
            var now = DateTime.UtcNow;
            lock (Gate)
            {
                if (data.HasFlag(PriceData.Market)) marketNeededUtc = now;
                if (data.HasFlag(PriceData.Ninja)) ninjaNeededUtc = now;

                var missing = data & ~loaded;
                if (missing == PriceData.None && now < nextCheckUtc) return;
                nextCheckUtc = now.AddSeconds(1);
                LoadCaches(missing);

                if (NinjaLeagues.IsStale && now >= nextLeagueListUtc)
                {
                    nextLeagueListUtc = now.AddMinutes(1);
                    NinjaLeagues.StartRefresh(CacheFile("leagues.json"));
                }

                ReplaceEndedLeague();
                if (!isRefreshing && now >= retryUtc && Due(Demand(now), now) != PriceData.None)
                {
                    StartRefresh(GatherDelay, all: false);
                }
            }
        }

        // Called once, before any plugin can overwrite the settings this imports from.
        internal static void Initialize()
        {
            try
            {
                if (File.Exists(SettingsFile))
                {
                    settings = JsonConvert.DeserializeObject<PriceSettings>(File.ReadAllText(SettingsFile)) ?? new();
                }
                else
                {
                    settings = ImportPluginSettings();
                    Save();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Console.WriteLine($"[Prices] Could not load settings: {ex.Message}");
                settings = new();
            }

            settings.RefreshIntervalMin = Math.Clamp(settings.RefreshIntervalMin, MinInterval, MaxInterval);
            if (string.IsNullOrWhiteSpace(settings.League)) settings.League = new PriceSettings().League;
            if (settings.PriceSource != MarketPrices.SourcePoeNinja) settings.PriceSource = MarketPrices.SourcePoe2Scout;
            NinjaLeagues.TryLoadFromDisk(CacheFile("leagues.json"), NinjaLeagues.DefaultTtlHours);
        }

        internal static string CacheFile(string name) => Path.Combine(UserStorage.Root, "cache", name);

        internal static T? ReadCache<T>(string path)
            where T : class
        {
            try
            {
                return File.Exists(path) ? JsonConvert.DeserializeObject<T>(File.ReadAllText(path)) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        internal static void WriteCache(string path, object data)
        {
            try
            {
                WriteAtomic(path, JsonConvert.SerializeObject(data));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[Prices] Could not write {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        /// <summary>Draws the shared price settings and the status of the given price lists.</summary>
        /// <param name="data">Lists to show.</param>
        /// <param name="inUse">False on a page whose owner does not read the prices itself.</param>
        public static void DrawSettings(PriceData data, bool inUse = true)
        {
            if (inUse) Need(data);
            ImGui.PushID("SharedPrices");
            if (data.HasFlag(PriceData.Market))
            {
                DrawSource();
            }

            DrawLeague();
            ImGui.SliderInt(
                L.Label("prices.refresh_interval", "Refresh interval (min)", "Interval"),
                ref settings.RefreshIntervalMin,
                MinInterval,
                MaxInterval);
            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                settings.RefreshIntervalMin = Math.Clamp(settings.RefreshIntervalMin, MinInterval, MaxInterval);
                Save();
            }

            ImGui.BeginDisabled(isRefreshing || DateTime.UtcNow - lastRefreshUtc < ManualCooldown);
            if (ImGui.Button(L.Label("prices.refresh_now", "Refresh prices now", "Refresh")))
            {
                lock (Gate)
                {
                    StartRefresh(TimeSpan.Zero, all: true);
                }
            }

            ImGui.EndDisabled();
            if (isRefreshing)
            {
                ImGui.SameLine();
                ImGui.TextColored(ImGuiTheme.Warning, L.T("prices.loading", "Loading..."));
            }

            if (data.HasFlag(PriceData.Market))
            {
                DrawStatus(
                    MarketPrices.ActiveSourceName,
                    MarketPrices.LoadedItemCount,
                    MarketPrices.LastFetchUtc,
                    MarketPrices.DivineToExaltedRate,
                    MarketPrices.LastError);
            }

            if (data.HasFlag(PriceData.Ninja))
            {
                DrawStatus("poe.ninja", Ninja.PriceCount, Ninja.LastSyncUtc, Ninja.DivineToExaltedRate, Ninja.LastError);
            }

            ImGui.PopID();
        }

        private static void DrawSource()
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(L.T("prices.source", "Price source"));
            foreach (var (name, source) in new[]
                     {
                         ("poe2scout", MarketPrices.SourcePoe2Scout),
                         ("poe.ninja", MarketPrices.SourcePoeNinja),
                     })
            {
                ImGui.SameLine();
                if (ImGui.RadioButton(name, settings.PriceSource == source) && settings.PriceSource != source)
                {
                    settings.PriceSource = source;
                    SettingsChanged();
                }
            }

            if (MarketPrices.IsUsingFallback)
            {
                ImGui.TextColored(
                    ImGuiTheme.Warning,
                    L.F("prices.fallback", "Automatic fallback active: {0}", MarketPrices.ActiveSourceName));
            }
        }

        private static void DrawLeague()
        {
            if (settings.UseCustomLeague)
            {
                ImGui.InputText(L.Label("prices.league", "League", "LeagueInput"), ref settings.League, 64);
                if (ImGui.IsItemDeactivatedAfterEdit())
                {
                    settings.League = settings.League.Trim();
                    SettingsChanged();
                }
            }
            else if (ImGui.BeginCombo(L.Label("prices.league", "League", "LeagueCombo"), settings.League))
            {
                var leagues = NinjaLeagues.ComboItems(settings.League).Select(NinjaLeagues.Resolve).ToLookup(l => l.Hardcore);
                foreach (var hardcore in new[] { false, true })
                {
                    if (!leagues[hardcore].Any()) continue;
                    ImGui.SeparatorText(hardcore
                        ? L.T("prices.league_hardcore", "Hardcore")
                        : L.T("prices.league_softcore", "Softcore"));
                    foreach (var league in leagues[hardcore])
                    {
                        var selected = string.Equals(league.Name, settings.League, StringComparison.OrdinalIgnoreCase);
                        if (ImGui.Selectable($"{NinjaLeagues.LabelOf(league)}##{league.Name}", selected) && !selected)
                        {
                            settings.League = league.Name;
                            replacedLeague = string.Empty;
                            SettingsChanged();
                        }
                    }
                }

                ImGui.EndCombo();
            }

            if (ImGui.Checkbox(
                    L.Label("prices.custom_league", "Type the league name manually", "CustomLeague"),
                    ref settings.UseCustomLeague))
            {
                Save();
            }

            ImGui.SameLine();
            ImGui.BeginDisabled(NinjaLeagues.Status == LeagueListStatus.Syncing);
            if (ImGui.Button(L.Label("prices.refresh_leagues", "Refresh league list", "RefreshLeagues")))
            {
                NinjaLeagues.StartRefresh(CacheFile("leagues.json"));
            }

            ImGui.EndDisabled();
            if (replacedLeague.Length > 0)
            {
                ImGui.TextColored(
                    ImGuiTheme.Warning,
                    L.F("prices.league_replaced", "League \"{0}\" has ended; switched to \"{1}\".", replacedLeague, settings.League));
            }
        }

        private static void DrawStatus(string source, int count, DateTime updatedUtc, double divineRate, string error)
        {
            if (updatedUtc > DateTime.MinValue)
            {
                var minutes = Math.Max(0, (int)(DateTime.UtcNow - updatedUtc).TotalMinutes);
                var text = L.F("prices.loaded", "{0}: {1} items | {2} min ago", source, count, minutes);
                if (divineRate > 0)
                {
                    text += " | " + L.F("prices.divine_rate", "1 Divine = {0:F1} Exalted", divineRate);
                }

                ImGui.TextColored(ImGuiTheme.Success, text);
            }

            if (error.Length > 0 && !isRefreshing)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, ImGuiTheme.Warning);
                ImGui.TextWrapped(L.F("prices.error", "{0}: {1}", source, error));
                ImGui.PopStyleColor();
            }
        }

        private static void SettingsChanged(TimeSpan delay = default)
        {
            Save();
            lock (Gate)
            {
                // Never show prices of the previous league or source as if they were current.
                if (!MarketPrices.Matches(settings.League, settings.PriceSource)) MarketPrices.Clear();
                if (!string.Equals(Ninja.League, settings.League, StringComparison.OrdinalIgnoreCase)) Ninja.Clear();
                failures = 0;
                retryUtc = DateTime.MinValue;
                nextCheckUtc = DateTime.MinValue;
                StartRefresh(delay, all: false);
            }
        }

        private static void LoadCaches(PriceData data)
        {
            if (data.HasFlag(PriceData.Market)) MarketPrices.TryLoadFromDisk(settings.League, settings.PriceSource);
            if (data.HasFlag(PriceData.Ninja)) Ninja.TryLoadFromDisk(settings.League);
            loaded |= data;
        }

        private static PriceData Demand(DateTime now) =>
            (now - marketNeededUtc < DemandLifetime ? PriceData.Market : PriceData.None) |
            (now - ninjaNeededUtc < DemandLifetime ? PriceData.Ninja : PriceData.None);

        private static PriceData Due(PriceData data, DateTime now)
        {
            var oldest = now.AddMinutes(-settings.RefreshIntervalMin);
            var due = PriceData.None;
            if (data.HasFlag(PriceData.Market) &&
                (MarketPrices.LastFetchUtc < oldest || !MarketPrices.Matches(settings.League, settings.PriceSource)))
            {
                due |= PriceData.Market;
            }

            if (data.HasFlag(PriceData.Ninja) &&
                (Ninja.LastSyncUtc < oldest || !string.Equals(Ninja.League, settings.League, StringComparison.OrdinalIgnoreCase)))
            {
                due |= PriceData.Ninja;
            }

            return due;
        }

        // Caller holds Gate.
        private static void StartRefresh(TimeSpan delay, bool all)
        {
            if (isRefreshing) return;
            isRefreshing = true;
            _ = Task.Run(() => RefreshAsync(delay, all));
        }

        private static async Task RefreshAsync(TimeSpan delay, bool all)
        {
            var ok = false;
            try
            {
                await Task.Delay(delay).ConfigureAwait(false);

                string league;
                int source;
                PriceData wanted;
                lock (Gate)
                {
                    // The league list may have arrived during the delay.
                    ReplaceEndedLeague();
                    var now = DateTime.UtcNow;
                    league = settings.League;
                    source = settings.PriceSource;

                    // One due list refreshes all lists in use, so they stay in step and share downloads.
                    wanted = Demand(now);
                    if (all && wanted == PriceData.None) wanted = PriceData.Market | PriceData.Ninja;
                    if (!all && Due(wanted, now) == PriceData.None)
                    {
                        ok = true;
                        return;
                    }
                }

                if (league.Length == 0) return;

                bool SameLeague() => string.Equals(settings.League, league, StringComparison.OrdinalIgnoreCase);
                var session = new PriceSession();
                var results = await Task.WhenAll(
                    wanted.HasFlag(PriceData.Market)
                        ? MarketPrices.FetchAsync(session, league, source, () => SameLeague() && settings.PriceSource == source)
                        : Task.FromResult(true),
                    wanted.HasFlag(PriceData.Ninja)
                        ? Ninja.FetchAsync(session, league, SameLeague)
                        : Task.FromResult(true)).ConfigureAwait(false);
                ok = results.All(r => r);
                Console.WriteLine($"[Prices] {wanted} for \"{league}\": {session.RequestCount} requests, {(ok ? "ok" : "failed")}.");
            }
            finally
            {
                lock (Gate)
                {
                    lastRefreshUtc = DateTime.UtcNow;
                    failures = ok ? 0 : Math.Min(failures + 1, 6);
                    retryUtc = ok ? DateTime.MinValue : lastRefreshUtc + (FirstRetryDelay * (1 << (failures - 1)));
                    isRefreshing = false;
                }
            }
        }

        // Moves on when a league is no longer listed, i.e. it has ended.
        private static void ReplaceEndedLeague()
        {
            if (settings.UseCustomLeague || !NinjaLeagues.IsLoaded || NinjaLeagues.Contains(settings.League) ||
                !NinjaLeagues.TryPickDefault(out var current))
            {
                return;
            }

            replacedLeague = settings.League;
            settings.League = current;
            SettingsChanged(GatherDelay);
        }

        private static void Save()
        {
            try
            {
                WriteAtomic(SettingsFile, JsonConvert.SerializeObject(settings, Formatting.Indented));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[Prices] Could not save settings: {ex.Message}");
            }
        }

        private static void WriteAtomic(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", text);
            File.Move(path + ".tmp", path, overwrite: true);
        }

        // Each plugin used to have its own league and source: keep the league most of them agree on.
        private static PriceSettings ImportPluginSettings()
        {
            var result = new PriceSettings();
            var found = new List<JObject>();
            foreach (var plugin in new[] { "LootValue", "RitualHelper", "StashValueByZx0", "LootTracker", "RunecraftHelper" })
            {
                try
                {
                    var file = Path.Combine(UserStorage.Root, "Plugins", plugin, "config", "settings.txt");
                    if (File.Exists(file)) found.Add(JObject.Parse(File.ReadAllText(file)));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    Console.WriteLine($"[Prices] Skipped the {plugin} settings: {ex.Message}");
                }
            }

            var league = found
                .Select(s => s["League"]?.ToString().Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .GroupBy(s => s, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .FirstOrDefault()?.Key;
            if (league != null)
            {
                result.League = league;
                result.UseCustomLeague = found.Any(s =>
                    s["UseCustomLeague"]?.ToString() == "True" &&
                    string.Equals(s["League"]?.ToString().Trim(), league, StringComparison.OrdinalIgnoreCase));
            }

            if (found.Select(s => s["PriceSource"]).FirstOrDefault(s => s?.Type == JTokenType.Integer) is { } source)
            {
                result.PriceSource = source.Value<int>();
            }

            return result;
        }
    }
}

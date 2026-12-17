// <copyright file="MarketPrices.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GameHelper.Prices
{
    public class MarketPrice
    {
        public double Price { get; set; }
        public double PriceChaos { get; set; }
        public string Currency { get; set; } = "ex";
        public double? MaxVolumeRate { get; set; }
        public string MaxVolumeCurrency { get; set; } = string.Empty;
        public double? TotalChange { get; set; }
        public double? Volume { get; set; }
        public string ExchangeRateDisplay { get; set; } = string.Empty;
        public string ChangePercentDisplay { get; set; } = string.Empty;
        public string VolumeDisplay { get; set; } = string.Empty;
    }

    internal sealed class UniquePriceListing
    {
        public string Name { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public string BaseType { get; set; } = string.Empty;
        public double PriceChaos { get; set; }
        public List<string> ExplicitMods { get; set; } = new();
    }

    internal sealed class PriceCacheSnapshot
    {
        public int CacheVersion { get; set; }
        public int PriceSource { get; set; }

        /// <summary>The source that actually answered; differs from PriceSource after a fallback.</summary>
        public int ActiveSource { get; set; }
        public string League { get; set; } = string.Empty;
        public DateTime LastFetchUtc { get; set; }
        public double ChaosPerDivine { get; set; }
        public double ChaosPerExalted { get; set; }
        public Dictionary<string, double> FlatPricesChaos { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<UniquePriceListing>> UniqueListings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> PathBasenameToItemName { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Market prices by item name, shared by every plugin. Fetched by <see cref="PriceService"/>
    ///     from poe2scout or poe.ninja, with the other one as an automatic fallback.
    /// </summary>
    public static class MarketPrices
    {
        public const int SourcePoeNinja = 0;
        public const int SourcePoe2Scout = 1;

        private const string ScoutApiBaseUrl = "https://api.poe2scout.com/poe2";

        // Bump when the cache shape or the name index changes: older files are then refetched.
        private const int CacheSchemaVersion = 1;

        private static readonly string[] ScoutCurrencyCategories =
        {
            "currency", "ritual", "runes", "idol", "essences", "fragments", "abyss", "breach",
            "delirium", "expedition", "incursion", "ultimatum", "vaal", "vaultkeys", "verisium",
            "uncutgems", "lineagesupportgems",
        };

        private static readonly string[] ScoutUniqueCategories =
        {
            "weapon", "armour", "accessory", "flask", "jewel", "map", "sanctum",
        };

        private static readonly string[] NinjaExchangeTypes =
        {
            "Ritual", "Currency", "Runes", "Idols", "Essences", "Fragments", "Abyss", "Breach",
            "Delirium", "Expedition", "Ultimatum", "UncutGems",
        };

        private static readonly string[] NinjaStashTypes =
        {
            "UniqueArmours", "UniqueAccessories", "UniqueCharms", "UniqueWeapons",
        };

        private static readonly HashSet<string> GenericLookupNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Charm", "Ring", "Belt", "Wand", "Staff", "Bow", "Spear", "Gloves", "Boots", "Helmet",
            "Shield", "Quiver", "Amulet", "Focus", "Body Armour", "Quarterstaff", "Sceptre", "Mace",
            "Map", "Idol", "Omen", "Gem", "Flask", "Currency", "Rune",
        };

        private static readonly Dictionary<string, string> DefaultPathBasenames = new(StringComparer.OrdinalIgnoreCase)
        {
            // Existing caches and ninja-only feeds may lack the game's metadata IDs.
            ["omenonannulremovesuffixes"] = "Omen of Dextral Annulment",
            ["omenonannulremoveprefixes"] = "Omen of Sinistral Annulment",
            ["omenonannulremovetwomods"] = "Omen of Greater Annulment",
            ["goldenuniquecharm"] = "Rite of Passage",
            ["silveruniquecharm"] = "The Fall of the Axe",
            ["stoneuniquecharm"] = "For Utopia",
            ["thawinguniquecharm"] = "Nascent Hope",
            ["dousinguniquecharm"] = "Beira's Anguish",
            ["topazuniquecharm"] = "Valako's Roar",
            ["staunchinguniquecharm"] = "Sanguis Heroum",
            ["groundinguniquecharm"] = "The Black Cat",
            ["rubyuniquecharm"] = "Ngamahu's Chosen",
            ["chaosuniquecharm"] = "Forsaken Bangle",
            ["antidoteuniquecharm"] = "Arakaali's Gift",
            ["sapphireuniquecharm"] = "Breath of the Mountains",
        };

        private static readonly object Gate = new();
        private static Dictionary<string, double> flatPricesChaos = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, List<UniquePriceListing>> uniqueListingsByName = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, string> pathBasenameToItemName = new(StringComparer.OrdinalIgnoreCase);

        private static int activeSource = SourcePoe2Scout;
        private static int fetchedSource = -1;
        private static DateTime lastFetchTime = DateTime.MinValue;
        private static double chaosPerDivine = 12.0;
        private static double chaosPerExalted = 0.1;
        /// <summary>League the loaded prices belong to; empty while nothing is loaded.</summary>
        public static string League { get; private set; } = string.Empty;

        public static double DivineToExaltedRate { get; private set; }

        public static int LoadedItemCount { get; private set; }

        public static DateTime LastFetchUtc => lastFetchTime;

        public static string LastError { get; private set; } = string.Empty;

        public static bool IsUsingFallback => fetchedSource >= 0 && activeSource != fetchedSource;

        public static string ActiveSourceName => SourceName(activeSource);

        private static string CacheFile => PriceService.CacheFile("market_prices.json");

        internal static bool Matches(string league, int source) =>
            fetchedSource == source && string.Equals(League, league, StringComparison.OrdinalIgnoreCase);

        /// <summary>Forgets the loaded prices, so a league switch never shows the previous league's values.</summary>
        internal static void Clear()
        {
            lock (Gate)
            {
                flatPricesChaos = new(StringComparer.OrdinalIgnoreCase);
                uniqueListingsByName = new(StringComparer.OrdinalIgnoreCase);
                pathBasenameToItemName = new(StringComparer.OrdinalIgnoreCase);
                League = string.Empty;
                fetchedSource = -1;
                LoadedItemCount = 0;
                DivineToExaltedRate = 0;
                lastFetchTime = DateTime.MinValue;
                LastError = string.Empty;
            }
        }

        /// <summary>Price in Chaos of an exact item name, ignoring roll variants; 0 when unknown.</summary>
        public static double GetChaosPrice(string name)
        {
            lock (Gate)
            {
                return flatPricesChaos.TryGetValue(NormalizeKey(name), out var chaos) ? chaos : 0;
            }
        }

        public static double GetChaosPerExalted()
        {
            lock (Gate)
            {
                return chaosPerExalted;
            }
        }

        public static bool TryResolveDisplayName(string internalPathBasename, out string displayName)
        {
            lock (Gate)
            {
                return TryResolveDisplayNameCore(internalPathBasename, out displayName);
            }
        }

        private static bool TryResolveDisplayNameCore(string internalPathBasename, out string displayName)
        {
            displayName = string.Empty;
            if (string.IsNullOrWhiteSpace(internalPathBasename)) return false;

            if (DefaultPathBasenames.TryGetValue(NormalizeKey(internalPathBasename), out var defaultName))
            {
                displayName = defaultName;
                return true;
            }

            if (pathBasenameToItemName.TryGetValue(NormalizeKey(internalPathBasename), out var resolvedName) &&
                !string.IsNullOrWhiteSpace(resolvedName))
            {
                displayName = resolvedName;
                return true;
            }

            return false;
        }

        public static bool IsGenericLookupName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            var trimmed = name.Trim();
            if (trimmed.Length < 4) return true;
            if (GenericLookupNames.Contains(trimmed)) return true;
            if (trimmed.StartsWith("Item ", StringComparison.Ordinal)) return true;
            return false;
        }

        public static bool HasPriceDataForName(string? name)
        {
            lock (Gate)
            {
                return HasPriceDataForNameUnlocked(name);
            }
        }

        private static bool HasPriceDataForNameUnlocked(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            var key = NormalizeKey(name);
            if (key.Length == 0)
            {
                return false;
            }

            return flatPricesChaos.ContainsKey(key) || uniqueListingsByName.ContainsKey(key);
        }

        public static double GetDivineValue(MarketPrice price)
        {
            if (price == null) return 0;
            if (chaosPerDivine <= 0) return 0;
            return price.PriceChaos / chaosPerDivine;
        }

        public static double GetChaosPerDivine()
        {
            lock (Gate)
            {
                return chaosPerDivine;
            }
        }

        public static (double Value, string Currency) GetDisplayPrice(MarketPrice price, int displayCurrency)
        {
            if (price == null) return (0, "divine");

            if (displayCurrency == 2)
                return (Math.Round(price.PriceChaos, 1), "chaos");

            if (displayCurrency == 1)
            {
                var ex = chaosPerExalted > 0 ? price.PriceChaos / chaosPerExalted : price.Price;
                return (Math.Round(ex, 1), "ex");
            }

            var div = chaosPerDivine > 0 ? price.PriceChaos / chaosPerDivine : price.Price;
            return (Math.Round(div, 3), "divine");
        }

        public static MarketPrice? GetPrice(
            string itemName,
            IReadOnlyList<string>? mods = null,
            string? internalPathBasename = null,
            string? fullItemPath = null,
            string? scoutText = null)
        {
            if (string.IsNullOrWhiteSpace(itemName) &&
                string.IsNullOrWhiteSpace(internalPathBasename) &&
                string.IsNullOrWhiteSpace(scoutText) &&
                (mods == null || mods.Count == 0))
            {
                return null;
            }

            lock (Gate)
            {
                foreach (var candidate in BuildNameCandidates(itemName, internalPathBasename, fullItemPath, scoutText))
                {
                    if (!HasPriceDataForNameUnlocked(candidate))
                    {
                        continue;
                    }

                    var direct = LookupPrice(candidate, mods);
                    if (direct != null) return direct;

                    if (mods != null && mods.Count > 0)
                    {
                        var byMods = LookupByModsForName(candidate, mods);
                        if (byMods != null) return byMods;
                    }
                }

                return null;
            }
        }

        private static List<string> BuildNameCandidates(
            string itemName,
            string? internalPathBasename,
            string? fullItemPath,
            string? scoutText)
        {
            var candidates = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void add(string? value)
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                var trimmed = value.Trim();
                if (IsGenericLookupName(trimmed)) return;
                if (seen.Add(trimmed)) candidates.Add(trimmed);
            }

            void addPathBasename(string? basename)
            {
                if (string.IsNullOrWhiteSpace(basename)) return;
                if (TryResolveDisplayNameCore(basename, out var mapped))
                    add(mapped);
                add(basename);
            }

            add(scoutText);
            addPathBasename(internalPathBasename);

            if (!string.IsNullOrWhiteSpace(fullItemPath))
            {
                foreach (var segment in fullItemPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
                    addPathBasename(segment);
            }

            add(itemName);
            return candidates;
        }

        private static MarketPrice? LookupPrice(string itemName, IReadOnlyList<string>? mods)
        {
            if (string.IsNullOrWhiteSpace(itemName)) return null;

            var chaosFromUnique = 0.0;
            if (mods != null && mods.Count > 0 &&
                uniqueListingsByName.TryGetValue(NormalizeKey(itemName), out var listings) && listings.Count > 0)
            {
                chaosFromUnique = ResolveUniquePrice(listings, mods);
            }

            flatPricesChaos.TryGetValue(NormalizeKey(itemName), out var chaosFromFlat);

            // Scout unique rows can be far below poe.ninja / trade (e.g. cheap uniques). Prefer the higher estimate.
            var chaos = Math.Max(chaosFromUnique, chaosFromFlat);
            if (chaos > 0) return FromChaos(chaos);

            return null;
        }

        private static MarketPrice? LookupByModsForName(string itemName, IReadOnlyList<string> mods)
        {
            if (string.IsNullOrWhiteSpace(itemName) || mods == null || mods.Count == 0) return null;
            if (!uniqueListingsByName.TryGetValue(NormalizeKey(itemName), out var listings) || listings.Count == 0)
                return null;

            var best = PickBestListingByMods(listings, mods);
            if (best == null) return null;

            flatPricesChaos.TryGetValue(NormalizeKey(itemName), out var chaosFromFlat);
            var chaos = Math.Max(best.PriceChaos, chaosFromFlat);
            return chaos > 0 ? FromChaos(chaos) : null;
        }

        private static double ResolveUniquePrice(List<UniquePriceListing> listings, IReadOnlyList<string>? mods)
        {
            if (listings == null || listings.Count == 0) return 0;

            if (mods != null && mods.Count > 0)
            {
                var best = PickBestListingByMods(listings, mods);
                if (best != null)
                    return best.PriceChaos;

                return GetMedianListingPrice(listings);
            }

            return GetMedianListingPrice(listings);
        }

        private static double GetMedianListingPrice(IEnumerable<UniquePriceListing> listings)
        {
            var prices = new List<double>();
            foreach (var listing in listings)
            {
                if (listing.PriceChaos > 0)
                    prices.Add(listing.PriceChaos);
            }

            if (prices.Count == 0)
                return 0;

            prices.Sort();
            return prices[prices.Count / 2];
        }

        private static UniquePriceListing? PickBestListingByMods(
            IEnumerable<UniquePriceListing> listings,
            IReadOnlyList<string> mods)
        {
            UniquePriceListing? best = null;
            var bestScore = 0;
            foreach (var listing in listings)
            {
                var score = ScoreModMatch(mods, listing.ExplicitMods);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = listing;
                }
            }

            var threshold = mods.Count >= 4 ? 2 : 3;
            return best != null && bestScore >= threshold ? best : null;
        }

        private static int ScoreModMatch(IReadOnlyList<string> itemMods, IReadOnlyList<string> listingMods)
        {
            if (itemMods == null || listingMods == null || itemMods.Count == 0 || listingMods.Count == 0)
                return 0;

            var score = 0;
            foreach (var itemMod in itemMods)
            {
                var itemNorm = NormalizeMod(itemMod);
                if (itemNorm.Length < 4) continue;

                foreach (var listingMod in listingMods)
                {
                    var listingNorm = NormalizeMod(listingMod);
                    if (listingNorm == itemNorm)
                    {
                        score += 3;
                        break;
                    }

                    if (listingNorm.Contains(itemNorm) || itemNorm.Contains(listingNorm))
                    {
                        score += 2;
                        break;
                    }

                    var itemNums = ExtractNumbers(itemMod);
                    var listNums = ExtractNumbers(listingMod);
                    if (itemNums.Count > 0 && itemNums.SequenceEqual(listNums))
                    {
                        score += 1;
                        break;
                    }
                }
            }

            return score;
        }

        private static List<int> ExtractNumbers(string text)
        {
            var nums = new List<int>();
            foreach (Match m in Regex.Matches(text ?? string.Empty, @"-?\d+"))
            {
                if (int.TryParse(m.Value, out var n)) nums.Add(n);
            }
            return nums;
        }

        private static string NormalizeMod(string mod)
        {
            if (string.IsNullOrWhiteSpace(mod)) return string.Empty;
            var s = mod.ToLowerInvariant();
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        private static MarketPrice? FromChaos(double chaosValue)
        {
            if (chaosValue <= 0) return null;

            var price = new MarketPrice { PriceChaos = chaosValue };

            if (chaosPerDivine > 0 && chaosValue >= chaosPerDivine)
            {
                price.Price = chaosValue / chaosPerDivine;
                price.Currency = "divine";
                return price;
            }

            if (chaosPerExalted > 0 && chaosValue >= chaosPerExalted)
            {
                price.Price = chaosValue / chaosPerExalted;
                price.Currency = "ex";
                return price;
            }

            price.Price = chaosValue;
            price.Currency = "chaos";
            return price;
        }

        internal static async Task<bool> FetchAsync(PriceSession session, string league, int source, Func<bool> isCurrent)
        {
            try
            {
                var usedSource = source;
                var attempt = new Attempt();
                var ok = await FetchProviderAsync(session, league, source, attempt).ConfigureAwait(false);
                if (!ok)
                {
                    usedSource = source == SourcePoe2Scout ? SourcePoeNinja : SourcePoe2Scout;
                    Console.WriteLine(
                        $"[Prices] {SourceName(source)} returned no usable prices or failed repeatedly; " +
                        $"trying {SourceName(usedSource)}.");
                    attempt = new Attempt();
                    ok = await FetchProviderAsync(session, league, usedSource, attempt).ConfigureAwait(false);
                }

                if (!ok)
                {
                    LastError = $"no prices for \"{league}\"";
                    return false;
                }

                PriceCacheSnapshot snapshot;
                lock (Gate)
                {
                    // The league or source was changed while this was loading.
                    if (!isCurrent()) return true;

                    snapshot = new PriceCacheSnapshot
                    {
                        CacheVersion = CacheSchemaVersion,
                        PriceSource = source,
                        ActiveSource = usedSource,
                        League = league,
                        LastFetchUtc = DateTime.UtcNow,
                        ChaosPerDivine = attempt.Rates.DivChaos,
                        ChaosPerExalted = attempt.Rates.ExChaos,
                        FlatPricesChaos = attempt.Flat,
                        UniqueListings = attempt.Uniques,
                        PathBasenameToItemName = attempt.PathNames,
                    };
                    Apply(snapshot);
                }

                // The dictionaries are never modified after Apply, so they can be written unlocked.
                PriceService.WriteCache(CacheFile, snapshot);
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        private static void Apply(PriceCacheSnapshot snapshot)
        {
            flatPricesChaos = new(snapshot.FlatPricesChaos, StringComparer.OrdinalIgnoreCase);
            uniqueListingsByName = new(snapshot.UniqueListings, StringComparer.OrdinalIgnoreCase);
            pathBasenameToItemName = new(snapshot.PathBasenameToItemName, StringComparer.OrdinalIgnoreCase);
            if (snapshot.ChaosPerDivine > 0) chaosPerDivine = snapshot.ChaosPerDivine;
            if (snapshot.ChaosPerExalted > 0) chaosPerExalted = snapshot.ChaosPerExalted;
            DivineToExaltedRate = chaosPerExalted > 0 ? chaosPerDivine / chaosPerExalted : 0;
            LoadedItemCount = flatPricesChaos.Count + uniqueListingsByName.Values.Sum(v => v.Count);
            League = snapshot.League;
            fetchedSource = snapshot.PriceSource;
            activeSource = snapshot.ActiveSource;
            lastFetchTime = snapshot.LastFetchUtc;
            LastError = string.Empty;
        }

        internal static void TryLoadFromDisk(string league, int source)
        {
            var snapshot = PriceService.ReadCache<PriceCacheSnapshot>(CacheFile);
            if (snapshot == null || snapshot.CacheVersion != CacheSchemaVersion || snapshot.PriceSource != source ||
                !string.Equals(snapshot.League, league, StringComparison.OrdinalIgnoreCase) ||
                snapshot.FlatPricesChaos == null || snapshot.UniqueListings == null || snapshot.PathBasenameToItemName == null)
            {
                return;
            }

            lock (Gate)
            {
                Apply(snapshot);
            }
        }

        // What one provider returned; starts from the last known rates.
        private sealed class Attempt
        {
            public Dictionary<string, double> Flat { get; } = new(StringComparer.OrdinalIgnoreCase);

            public Dictionary<string, List<UniquePriceListing>> Uniques { get; } = new(StringComparer.OrdinalIgnoreCase);

            public Dictionary<string, string> PathNames { get; } = new(StringComparer.OrdinalIgnoreCase);

            public RatePair Rates { get; set; } = new(chaosPerDivine, chaosPerExalted);
        }

        private static async Task<bool> FetchProviderAsync(PriceSession session, string league, int source, Attempt attempt)
        {
            var health = new ProviderFetchState(session, league);
            var (div, ex) = (attempt.Rates.DivChaos, attempt.Rates.ExChaos);
            if (source == SourcePoe2Scout)
            {
                attempt.Rates = await FetchFromScoutAsync(
                    attempt.Flat, attempt.Uniques, attempt.PathNames, div, ex, health).ConfigureAwait(false);

                if (!health.FailedRepeatedly && HasUsablePrices(attempt.Flat, attempt.Uniques))
                {
                    // Scout unique prices are often too low; merge poe.ninja stash uniques as a
                    // floor/ceiling check. This optional merge does not affect Scout's health.
                    attempt.Rates = await FetchNinjaStashOverviewsAsync(
                        attempt.Flat,
                        attempt.PathNames,
                        attempt.Rates.DivChaos,
                        attempt.Rates.ExChaos,
                        new ProviderFetchState(session, league)).ConfigureAwait(false);
                }
            }
            else
            {
                attempt.Rates = await FetchFromNinjaAsync(
                    attempt.Flat, attempt.PathNames, div, ex, health).ConfigureAwait(false);
            }

            return !health.FailedRepeatedly && health.SuccessfulRequests > 0 &&
                   HasUsablePrices(attempt.Flat, attempt.Uniques);
        }

        private static bool HasUsablePrices(
            Dictionary<string, double> flat,
            Dictionary<string, List<UniquePriceListing>> uniques) =>
            flat.Count > 0 || uniques.Values.Any(list => list.Count > 0);

        private readonly struct RatePair
        {
            public RatePair(double divChaos, double exChaos)
            {
                DivChaos = divChaos;
                ExChaos = exChaos;
            }

            public double DivChaos { get; }
            public double ExChaos { get; }
        }

        private static async Task<RatePair> FetchFromScoutAsync(
            Dictionary<string, double> flat,
            Dictionary<string, List<UniquePriceListing>> uniques,
            Dictionary<string, string> pathNames,
            double divChaos,
            double exChaos,
            ProviderFetchState health)
        {
            var league = Uri.EscapeDataString(health.League);
            var rates = await UpdateScoutRatesAsync(league, divChaos, exChaos, health).ConfigureAwait(false);
            divChaos = rates.DivChaos;
            exChaos = rates.ExChaos;

            if (health.FailedRepeatedly)
            {
                return rates;
            }

            foreach (var category in ScoutCurrencyCategories)
            {
                await FetchScoutCurrencyCategoryAsync(league, category, flat, pathNames, health).ConfigureAwait(false);
                if (health.FailedRepeatedly) return new RatePair(divChaos, exChaos);
            }

            foreach (var category in ScoutUniqueCategories)
            {
                await FetchScoutUniqueCategoryAsync(league, category, uniques, pathNames, health).ConfigureAwait(false);
                if (health.FailedRepeatedly) return new RatePair(divChaos, exChaos);
            }

            return new RatePair(divChaos, exChaos);
        }

        private static async Task<RatePair> UpdateScoutRatesAsync(
            string leagueEscaped,
            double divChaos,
            double exChaos,
            ProviderFetchState health)
        {
            try
            {
                var json = await health.GetAsync($"{ScoutApiBaseUrl}/Leagues").ConfigureAwait(false);
                if (json != null)
                {
                    var token = ParseScoutResponse(json);
                    var leagues = token as JArray;
                    if (leagues == null && token is JObject root)
                    {
                        leagues = root["value"] as JArray ?? root["Value"] as JArray;
                    }

                    if (leagues == null) return new RatePair(divChaos, exChaos);

                    foreach (var league in leagues)
                    {
                        if (!string.Equals(league["Value"]?.ToString(), health.League, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var chaosDiv = league["ChaosDivinePrice"]?.Value<double?>() ?? 0;
                        if (chaosDiv > 0) divChaos = chaosDiv;

                        var divEx = league["DivinePrice"]?.Value<double?>() ?? 0;
                        if (divEx > 0 && chaosDiv > 0)
                            exChaos = chaosDiv / divEx;
                        break;
                    }
                }
            }
            catch { }

            if (health.FailedRepeatedly)
            {
                return new RatePair(divChaos, exChaos);
            }

            try
            {
                var url = $"{ScoutApiBaseUrl}/Leagues/{leagueEscaped}/Currencies/ByCategory?Category=currency&ReferenceCurrency=chaos&PerPage=250&Page=1";
                var json = await health.GetAsync(url).ConfigureAwait(false);
                if (json == null) return new RatePair(divChaos, exChaos);
                var items = (ParseScoutResponse(json) as JObject)?["Items"] as JArray;
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        var text = item["Text"]?.ToString();
                        var price = item["CurrentPrice"]?.Value<double?>() ?? 0;
                        if (string.IsNullOrEmpty(text) || price <= 0) continue;

                        if (text.Contains("Divine Orb", StringComparison.OrdinalIgnoreCase))
                            divChaos = price;
                        if (text.Contains("Exalted Orb", StringComparison.OrdinalIgnoreCase))
                            exChaos = price;
                    }
                }
            }
            catch { }

            return new RatePair(divChaos, exChaos);
        }

        private static JToken ParseScoutResponse(string json)
        {
            var token = JToken.Parse(json);
            if (token.Type == JTokenType.String && token.Value<string>() is { } nestedJson)
            {
                token = JToken.Parse(nestedJson);
            }

            return token;
        }

        private static async Task FetchScoutCurrencyCategoryAsync(
            string leagueEscaped,
            string category,
            Dictionary<string, double> flat,
            Dictionary<string, string> pathNames,
            ProviderFetchState health)
        {
            var page = 1;
            var pages = 1;
            while (page <= pages)
            {
                try
                {
                    var url = $"{ScoutApiBaseUrl}/Leagues/{leagueEscaped}/Currencies/ByCategory?Category={category}&ReferenceCurrency=chaos&PerPage=250&Page={page}";
                    var json = await health.GetAsync(url).ConfigureAwait(false);
                    if (json == null) break;
                    if (ParseScoutResponse(json) is not JObject data) break;
                    pages = data["Pages"]?.Value<int?>() ?? 1;

                    if (data["Items"] is not JArray items) break;

                    foreach (var item in items.OfType<JObject>())
                    {
                        var price = item["CurrentPrice"]?.Value<double?>() ?? 0;
                        if (price <= 0) continue;

                        var text = item["Text"]?.ToString();
                        var metadata = item["ItemMetadata"] as JObject;
                        AddFlatPrice(flat, text, price);
                        AddFlatPrice(flat, item["ApiId"]?.ToString(), price);
                        AddFlatPrice(flat, metadata?["name"]?.ToString(), price);
                        AddFlatPrice(flat, metadata?["base_type"]?.ToString(), price);
                        IndexPathName(pathNames, item["ApiId"]?.ToString(), text);
                        // UI names can be localized; the metadata basename is language independent.
                        IndexPathName(pathNames, item["BaseItemTypeId"]?.ToString()?.Split('/').LastOrDefault(), text);
                        IndexPathName(pathNames, ExtractIconBasename(item["IconUrl"]?.ToString()), text);
                    }
                }
                catch { break; }

                page++;
            }
        }

        private static async Task FetchScoutUniqueCategoryAsync(
            string leagueEscaped,
            string category,
            Dictionary<string, List<UniquePriceListing>> uniques,
            Dictionary<string, string> pathNames,
            ProviderFetchState health)
        {
            var page = 1;
            var pages = 1;
            while (page <= pages)
            {
                try
                {
                    var url = $"{ScoutApiBaseUrl}/Leagues/{leagueEscaped}/Uniques/ByCategory?Category={category}&ReferenceCurrency=chaos&PerPage=250&Page={page}";
                    var json = await health.GetAsync(url).ConfigureAwait(false);
                    if (json == null) break;
                    if (ParseScoutResponse(json) is not JObject data) break;
                    pages = data["Pages"]?.Value<int?>() ?? 1;
                    if (data["Items"] is not JArray items) break;

                    foreach (var item in items.OfType<JObject>())
                    {
                        var price = item["CurrentPrice"]?.Value<double?>() ?? 0;
                        if (price <= 0) continue;

                        var metadata = item["ItemMetadata"] as JObject;
                        var listing = new UniquePriceListing
                        {
                            Name = item["Name"]?.ToString() ?? string.Empty,
                            Text = item["Text"]?.ToString() ?? string.Empty,
                            BaseType = item["Type"]?.ToString() ?? metadata?["base_type"]?.ToString() ?? string.Empty,
                            PriceChaos = price,
                            ExplicitMods = CombineModLists(
                                ReadScoutModList(metadata?["implicit_mods"]),
                                ReadScoutModList(metadata?["explicit_mods"])),
                        };

                        AddUniqueListing(uniques, listing);
                        IndexPathName(pathNames, ExtractIconBasename(item["IconUrl"]?.ToString()), listing.Name);
                        IndexPathName(pathNames, listing.Name, listing.Name);
                    }
                }
                catch { break; }

                page++;
            }
        }

        private static string SourceName(int source) => source == SourcePoeNinja ? "poe.ninja" : "poe2scout";

        private sealed class ProviderFetchState
        {
            private readonly PriceSession session;

            public ProviderFetchState(PriceSession session, string league)
            {
                this.session = session;
                this.League = league;
            }

            public string League { get; }

            private const int FailureThreshold = 2;

            public int SuccessfulRequests { get; private set; }

            public int ConsecutiveFailures { get; private set; }

            public bool FailedRepeatedly => this.ConsecutiveFailures >= FailureThreshold;

            /// <summary>Returns null when the request failed or did not answer with JSON.</summary>
            public async Task<string?> GetAsync(string url)
            {
                var json = await this.session.GetAsync(url).ConfigureAwait(false);
                if (json != null)
                {
                    this.SuccessfulRequests++;
                    this.ConsecutiveFailures = 0;
                }
                else
                {
                    this.ConsecutiveFailures = this.session.IsRateLimited(url)
                        ? FailureThreshold
                        : this.ConsecutiveFailures + 1;
                }

                return json;
            }
        }

        private static List<string> ReadScoutModList(JToken? token)
        {
            var mods = new List<string>();
            if (token is not JArray entries)
                return mods;

            foreach (var entry in entries)
            {
                var description = entry switch
                {
                    JValue { Type: JTokenType.String } value => value.Value<string>(),
                    JObject value => value["description"]?.ToString(),
                    _ => null,
                };

                if (!string.IsNullOrWhiteSpace(description))
                    mods.Add(description.Trim());
            }

            return mods;
        }

        private static List<string> CombineModLists(IReadOnlyList<string>? first, IReadOnlyList<string>? second)
        {
            var mods = new List<string>();
            if (first != null) mods.AddRange(first);
            if (second != null) mods.AddRange(second);
            return mods;
        }

        private static void IndexPathName(Dictionary<string, string> pathNames, string? pathBasename, string? displayName)
        {
            if (string.IsNullOrWhiteSpace(pathBasename) || string.IsNullOrWhiteSpace(displayName)) return;
            pathNames[NormalizeKey(pathBasename)] = displayName.Trim();
        }

        private static string ExtractIconBasename(string? iconUrl)
        {
            if (string.IsNullOrWhiteSpace(iconUrl)) return string.Empty;

            var withoutQuery = iconUrl.Split('?')[0];
            var file = withoutQuery.Split('/').LastOrDefault();
            if (string.IsNullOrWhiteSpace(file)) return string.Empty;

            var dot = file.LastIndexOf('.');
            return dot > 0 ? file[..dot] : file;
        }

        private static void AddFlatPrice(Dictionary<string, double> flat, string? key, double price)
        {
            if (string.IsNullOrWhiteSpace(key) || price <= 0) return;
            var norm = NormalizeKey(key);
            if (!flat.ContainsKey(norm) || flat[norm] < price)
                flat[norm] = price;
        }

        private static void AddUniqueListing(Dictionary<string, List<UniquePriceListing>> uniques, UniquePriceListing listing)
        {
            if (string.IsNullOrWhiteSpace(listing.Name)) return;

            void add(string key)
            {
                if (string.IsNullOrWhiteSpace(key)) return;
                var norm = NormalizeKey(key);
                if (!uniques.TryGetValue(norm, out var list))
                {
                    list = new List<UniquePriceListing>();
                    uniques[norm] = list;
                }
                list.Add(listing);
            }

            add(listing.Name);
            add(listing.Text);
            if (!string.IsNullOrWhiteSpace(listing.BaseType))
                add($"{listing.Name} {listing.BaseType}");
        }

        private static async Task<RatePair> FetchFromNinjaAsync(
            Dictionary<string, double> flat,
            Dictionary<string, string> pathNames,
            double divChaos,
            double exChaos,
            ProviderFetchState health)
        {
            var leagueParam = Uri.EscapeDataString(health.League).Replace("%20", "+");

            foreach (var type in NinjaExchangeTypes)
            {
                var url = $"https://poe.ninja/poe2/api/economy/exchange/current/overview?league={leagueParam}&type={type}";
                var rates = await FetchNinjaExchangeApi(url, flat, pathNames, divChaos, exChaos, health).ConfigureAwait(false);
                divChaos = rates.DivChaos;
                exChaos = rates.ExChaos;
                if (health.FailedRepeatedly) return rates;
            }

            return await FetchNinjaStashOverviewsAsync(flat, pathNames, divChaos, exChaos, health).ConfigureAwait(false);
        }

        private static async Task<RatePair> FetchNinjaStashOverviewsAsync(
            Dictionary<string, double> flat,
            Dictionary<string, string> pathNames,
            double divChaos,
            double exChaos,
            ProviderFetchState health)
        {
            var leagueParam = Uri.EscapeDataString(health.League).Replace("%20", "+");

            foreach (var type in NinjaStashTypes)
            {
                var url = $"https://poe.ninja/poe2/api/economy/stash/current/item/overview?league={leagueParam}&type={type}";
                exChaos = await FetchNinjaStashApi(url, flat, pathNames, divChaos, exChaos, health).ConfigureAwait(false);
                if (health.FailedRepeatedly) break;
            }

            return new RatePair(divChaos, exChaos);
        }

        private static async Task<RatePair> FetchNinjaExchangeApi(
            string url,
            Dictionary<string, double> flat,
            Dictionary<string, string> pathNames,
            double divChaos,
            double exChaos,
            ProviderFetchState health)
        {
            try
            {
                var response = await health.GetAsync(url).ConfigureAwait(false);
                if (response == null) return new RatePair(divChaos, exChaos);
                var data = JObject.Parse(response);

                var primaryCurrency = data["core"]?["primary"]?.ToString() ?? "divine";
                // Read the rates before converting anything. `rates` lists units per base currency and
                // leaves the base currency itself out.
                double Per(string currency) =>
                    string.Equals(primaryCurrency, currency, StringComparison.OrdinalIgnoreCase)
                        ? 1.0
                        : data["core"]?["rates"]?[currency]?.Value<double?>() ?? 0;
                var chaosPerBase = Per("chaos");
                if (chaosPerBase > 0 && Per("divine") > 0) divChaos = chaosPerBase / Per("divine");
                if (chaosPerBase > 0 && Per("exalted") > 0) exChaos = chaosPerBase / Per("exalted");

                var idToName = new Dictionary<string, string>();
                var idToIcon = new Dictionary<string, string>();
                if (data["items"] is JArray itemsArray)
                {
                    foreach (var item in itemsArray)
                    {
                        var id = item["id"]?.ToString();
                        if (id == null) continue;
                        var name = item["name"]?.ToString();
                        if (name != null) idToName[id] = name;
                        var icon = item["image"]?.ToString() ?? item["icon"]?.ToString();
                        if (!string.IsNullOrEmpty(icon)) idToIcon[id] = icon;
                    }
                }

                if (data["lines"] is JArray lines)
                {
                    foreach (var line in lines)
                    {
                        var id = line["id"]?.ToString();
                        if (id == null || !idToName.TryGetValue(id, out var name)) continue;

                        var pval = line["primaryValue"]?.Value<double>() ?? 0.0;
                        if (pval <= 0) continue;

                        var chaos = PrimaryValueToChaos(pval, primaryCurrency, divChaos, exChaos);
                        AddFlatPrice(flat, name, chaos);
                        if (idToIcon.TryGetValue(id, out var iconUrl))
                            IndexPathName(pathNames, ExtractIconBasename(iconUrl), name);
                    }
                }
            }
            catch { }

            return new RatePair(divChaos, exChaos);
        }

        private static async Task<double> FetchNinjaStashApi(
            string url,
            Dictionary<string, double> flat,
            Dictionary<string, string> pathNames,
            double divChaos,
            double exChaos,
            ProviderFetchState health)
        {
            try
            {
                var response = await health.GetAsync(url).ConfigureAwait(false);
                if (response == null) return exChaos;
                var data = JObject.Parse(response);

                var primaryCurrency = data["core"]?["primary"]?.ToString() ?? "exalted";

                if (data["lines"] is JArray lines)
                {
                    foreach (var line in lines)
                    {
                        var name = line["name"]?.ToString();
                        var baseType = line["baseType"]?.ToString() ?? string.Empty;
                        var pval = line["primaryValue"]?.Value<double>() ?? 0.0;
                        if (string.IsNullOrEmpty(name) || pval <= 0) continue;

                        var chaos = PrimaryValueToChaos(pval, primaryCurrency, divChaos, exChaos);
                        var cacheKey = BuildStashCacheKey(name, baseType);
                        AddFlatPrice(flat, cacheKey, chaos);
                        var icon = line["icon"]?.ToString() ?? line["image"]?.ToString();
                        IndexPathName(pathNames, ExtractIconBasename(icon), name);
                    }
                }
            }
            catch { }

            return exChaos;
        }

        private static double PrimaryValueToChaos(double value, string primaryCurrency, double divChaos, double exChaos)
        {
            if (primaryCurrency.Equals("divine", StringComparison.OrdinalIgnoreCase))
                return value * (divChaos > 0 ? divChaos : 1.0);

            if (primaryCurrency.Equals("chaos", StringComparison.OrdinalIgnoreCase))
                return value;

            return value * (exChaos > 0 ? exChaos : 0.1);
        }

        private static string BuildStashCacheKey(string name, string baseType)
        {
            if (baseType.Contains("Runeforged", StringComparison.OrdinalIgnoreCase))
                return $"{name} Runeforged";

            if (baseType.Contains("Runemastered", StringComparison.OrdinalIgnoreCase))
                return $"{name} Runemastered";

            return name;
        }

        private static string NormalizeKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return string.Empty;
            return Regex.Replace(key.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "");
        }
    }
}

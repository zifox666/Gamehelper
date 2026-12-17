namespace RitualPlanner
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using Newtonsoft.Json;

    // English short labels are persisted as filter/weight keys. Only translate at display time.
    internal sealed class RewardPrices
    {
        internal sealed class Cache
        {
            public string League { get; set; }
            public DateTime LastFetchUtc { get; set; }
            public double ChaosPerDivine { get; set; }
            public Dictionary<string, double> FlatPricesChaos { get; set; }
        }

        private Task<Cache> pending;
        private long nextCheck;
        private Cache current;
        private readonly Dictionary<string, (double Value, bool Tradeable)> amounts = new();
        public string League => current?.League;
        public DateTime Updated => current?.LastFetchUtc ?? DateTime.MinValue;

        public bool Refresh(string directory)
        {
            bool changed = false;
            if (pending?.IsCompleted == true)
            {
                var latest = pending.Status == TaskStatus.RanToCompletion ? pending.Result : null;
                pending = null;
                if (latest != null && (latest.LastFetchUtc != Updated || latest.League != League))
                {
                    current = latest;
                    amounts.Clear();
                    changed = true;
                }
            }
            if (pending == null && Environment.TickCount64 >= nextCheck)
            {
                nextCheck = Environment.TickCount64 + 30000;
                pending = Task.Run(() => Load(Path.GetFullPath(Path.Combine(directory, ".."))));
            }
            return changed;
        }

        private static Cache Load(string root)
        {
            string league = null;
            Cache best = null;
            foreach (var plugin in new[] { "RitualHelper", "StashValueByZx0", "LootValue" })
            {
                try
                {
                    var dir = Path.Combine(root, plugin);
                    var settings = global::GameHelper.Plugin.UserStorage.GetPluginConfig(dir);
                    if (string.IsNullOrWhiteSpace(league) && File.Exists(settings))
                        league = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(settings))["League"]?.ToString();
                    var file = global::GameHelper.Plugin.UserStorage.GetCacheFile(dir, "price_cache.json");
                    if (!File.Exists(file)) continue;
                    var cache = JsonConvert.DeserializeObject<Cache>(File.ReadAllText(file));
                    if (cache?.FlatPricesChaos == null || cache.FlatPricesChaos.Count == 0 ||
                        string.IsNullOrEmpty(cache.League) || cache.LastFetchUtc == default ||
                        (!string.IsNullOrWhiteSpace(league) && !string.Equals(league, cache.League, StringComparison.OrdinalIgnoreCase))) continue;
                    league = cache.League;
                    if (best == null || cache.LastFetchUtc > best.LastFetchUtc) best = cache;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
            }
            return best;
        }

        private (double Value, bool Tradeable) Amount(string label)
        {
            if (amounts.TryGetValue(label, out var cached)) return cached;
            if (label.StartsWith("+") || label.StartsWith("-") || label == "Very Rare Unique")
                return amounts[label] = (0, false);
            int count = 1;
            var name = label;
            var suffix = label.LastIndexOf(" x", StringComparison.Ordinal);
            if (suffix > 0 && int.TryParse(label.Substring(suffix + 2), out var quantity))
            {
                count = quantity;
                name = label.Substring(0, suffix);
            }
            name = name.Replace("Omen: ", "Omen of ").Replace("Orbs", "Orb");
            var key = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            double chaos = 0;
            if (current != null)
            {
                if (key == "chaosorb") chaos = 1;
                else if (key == "divineorb" && current.ChaosPerDivine > 0) chaos = current.ChaosPerDivine;
                else current.FlatPricesChaos.TryGetValue(key, out chaos);
            }
            return amounts[label] = (Math.Max(0, chaos) * count, true);
        }

        public (double Chaos, int Unknown, int Effects) Sum(List<string> first, List<string> second)
        {
            double total = 0;
            int unknown = 0, effects = 0;
            void Add(string label)
            {
                if (string.IsNullOrEmpty(label)) return;
                var (value, tradeable) = Amount(label);
                if (!tradeable) effects++;
                else if (value <= 0) unknown++;
                else total += value;
            }
            for (int i = 0; i < first.Count; i++) { Add(first[i]); Add(second[i]); }
            return (total, unknown, effects);
        }

        public string Format((double Chaos, int Unknown, int Effects) sum, Func<string,string,string> t)
        {
            string price = "—";
            if (sum.Chaos > 0 && current?.ChaosPerDivine > 0 && sum.Chaos >= current.ChaosPerDivine)
                price = (sum.Chaos / current.ChaosPerDivine).ToString("0.##", CultureInfo.InvariantCulture) + " D";
            else if (sum.Chaos > 0)
                price = sum.Chaos.ToString("0.###", CultureInfo.InvariantCulture) + " C";
            if (sum.Unknown > 0) price += " · " + sum.Unknown + t("atlas.price_missing", " unpriced");
            if (sum.Effects > 0) price += " · " + sum.Effects + t("atlas.price_effect", " excluded");
            return t("atlas.price_total", "Est. total ") + price;
        }
    }
}

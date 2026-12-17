namespace RitualPlanner
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using GameHelper.Prices;

    // English short labels are persisted as filter/weight keys. Only translate at display time.
    internal sealed class RewardPrices
    {
        private readonly Dictionary<string, (double Value, bool Tradeable)> amounts = new();
        private DateTime updated;
        private string league = string.Empty;

        public string League => MarketPrices.League.Length > 0 ? MarketPrices.League : null;
        public DateTime Updated => MarketPrices.LastFetchUtc;

        /// <summary>Returns true when the shared prices changed since the last call.</summary>
        public bool Refresh()
        {
            PriceService.Need(PriceData.Market);
            if (updated == Updated && league == MarketPrices.League) return false;
            updated = Updated;
            league = MarketPrices.League;
            amounts.Clear();
            return true;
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
            var chaos = name == "Chaos Orb" ? 1 : MarketPrices.GetChaosPrice(name);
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
            var perDivine = MarketPrices.GetChaosPerDivine();
            if (sum.Chaos > 0 && perDivine > 0 && sum.Chaos >= perDivine)
                price = (sum.Chaos / perDivine).ToString("0.##", CultureInfo.InvariantCulture) + " D";
            else if (sum.Chaos > 0)
                price = sum.Chaos.ToString("0.###", CultureInfo.InvariantCulture) + " C";
            if (sum.Unknown > 0) price += " · " + sum.Unknown + t("atlas.price_missing", " unpriced");
            if (sum.Effects > 0) price += " · " + sum.Effects + t("atlas.price_effect", " excluded");
            return t("atlas.price_total", "Est. total ") + price;
        }
    }
}

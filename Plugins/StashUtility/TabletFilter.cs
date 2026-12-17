namespace StashUtility
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using StashUtility.Models;

    public sealed class TabletFilter
    {
        public bool Enabled;
        public string Type = "";
        public int RarityIndex;
        public int MinMods;
        public int MinimumWanted = 1;
        public bool RequireAll;
        public Dictionary<string, int> Wanted = new();
        public HashSet<string> Required = new();
        public HashSet<string> Excluded = new();

        internal static string Identify(string name, string path, string internalName)
        {
            foreach (var type in StashUtilitySettings.TabletTypes)
            {
                var key = type.Split(' ')[0];
                if (name?.Contains(key, StringComparison.OrdinalIgnoreCase) == true ||
                    path.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                    internalName?.Contains(key, StringComparison.OrdinalIgnoreCase) == true)
                    return type;
            }

            if (path.Contains("MapBoss", StringComparison.OrdinalIgnoreCase)) return "Overseer Tablet";
            if (path.Contains("Incursion", StringComparison.OrdinalIgnoreCase)) return "Temple Tablet";
            if (path.Contains("GenericAugment", StringComparison.OrdinalIgnoreCase)) return "Irradiated Tablet";
            return "";
        }

        private static readonly TabletMod[] Definitions = Data.ModDatabase.AllTabletMods
            .OrderByDescending(d => d.Id.Length).ToArray();

        internal static TabletMod Resolve(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return Definitions.FirstOrDefault(d => name.Contains(d.Id, StringComparison.OrdinalIgnoreCase)
                || (d.Id.StartsWith("Tower", StringComparison.Ordinal) &&
                    name.AsSpan().Contains(d.Id.AsSpan(5), StringComparison.OrdinalIgnoreCase)));
        }

        internal bool Matches(string type, int rarity, List<(string name, (float first, float second) values)> mods)
        {
            if ((Type.Length != 0 && Type != type) || (RarityIndex != 0 && rarity + 1 != RarityIndex)
                || mods.Count < MinMods) return false;
            if (Wanted.Count == 0 && Excluded.Count == 0)
                return Type.Length != 0 || RarityIndex != 0 || MinMods > 0;

            var hits = new HashSet<string>();
            foreach (var (name, (first, second)) in mods)
            {
                var def = Resolve(name);
                if (def == null) continue;
                if (Excluded.Contains(def.Id)) return false;
                if (!Wanted.TryGetValue(def.Id, out var min)) continue;
                var value = float.IsFinite(first) && first != 0 ? first : second;
                if (min == 0 || (float.IsFinite(value) && Math.Abs(value) >= min))
                    hits.Add(def.Id);
            }

            if (!Required.IsSubsetOf(hits)) return false;
            int optional = Wanted.Count - Required.Count;
            return hits.Count - Required.Count >= (RequireAll ? optional : Math.Min(optional, Math.Max(1, MinimumWanted)));
        }
    }
}

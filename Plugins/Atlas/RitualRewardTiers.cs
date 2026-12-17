namespace RitualPlanner
{
    using System.Collections.Generic;

    // Reward rows that grant the same currency in tiers (json/ritualmods.json): the pool lists each
    // tier as its own row with weights 1 : 0.5 : 0.2, the same ratio as Divine Orbs 1/2/5, and the
    // game shows the larger tiers as "x2"/"x5" (seen live: Greater Chaos Orbs x2). The json names
    // those rows "2 ..."/"5 ...", so they rank under "<name> x2"/"<name> x5" labels. Shared by Atlas
    // and Atlas2 (linked file).
    internal static class RitualRewardTiers
    {
        private static readonly (string Name, int[] Counts)[] Tiers =
        {
            ("Greater Chaos Orbs", new[] { 2, 5 }),
            ("Greater Regal Orbs", new[] { 2, 5 }),
            ("Greater Exalted Orbs", new[] { 2, 5 }),
            ("Orbs of Annulment", new[] { 2 }),
            ("Orbs of Chance", new[] { 2 }),
            ("Perfect Orbs of Transmutation", new[] { 2 }),
            ("Perfect Orbs of Augmentation", new[] { 2 }),
        };

        // Weights are values, so a missing tier starts at the single-orb weight times its count.
        // Only the x2 weight set (the old "2 Greater Exalted Orbs" label): the single one is half.
        public static void SeedWeights(Dictionary<string, int> weights)
        {
            if (weights == null)
                return;

            foreach (var (name, counts) in Tiers)
            {
                if (!weights.TryGetValue(name, out var single) && weights.TryGetValue(name + " x2", out var two))
                {
                    single = two / 2;
                    weights[name] = single;
                }

                if (single <= 0)
                    continue;

                foreach (var n in counts)
                    weights.TryAdd($"{name} x{n}", single * n);
            }
        }
    }
}

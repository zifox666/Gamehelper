// <copyright file="PriceSettings.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Prices
{
    /// <summary>Price source settings shared by every plugin.</summary>
    internal sealed class PriceSettings
    {
        /// <summary>League name as used by the price sites.</summary>
        public string League = "Conquerors of Wraeclast";

        /// <summary>The league was typed by hand: keep it even if the sites do not list it.</summary>
        public bool UseCustomLeague = false;

        /// <summary>Source of <see cref="MarketPrices"/>.</summary>
        public int PriceSource = MarketPrices.SourcePoe2Scout;

        /// <summary>Minutes between automatic refreshes.</summary>
        public int RefreshIntervalMin = 30;
    }
}

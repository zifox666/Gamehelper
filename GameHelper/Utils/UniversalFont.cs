// <copyright file="UniversalFont.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Utils
{
    /// <summary>
    ///     Applies the font settings. The fonts themselves are built by <see cref="Ui.UiFonts"/>;
    ///     <see cref="GameHelper.Settings.State.UniversalFont"/> adds GNU Unifont as the last fallback.
    /// </summary>
    internal static class UniversalFont
    {
        /// <summary>
        ///     Rebuilds the overlay fonts. Safe to call before the overlay exists.
        /// </summary>
        public static void ApplyFromSettings() => Ui.UiFonts.Rebuild();
    }
}

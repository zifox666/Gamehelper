// <copyright file="UiFonts.cs" company="None">
// Copyright (c) None. All rights reserved.
// </copyright>

namespace GameHelper.Ui
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Numerics;
    using System.Runtime.InteropServices;
    using GameHelper.Localization;
    using GameHelper.Utils;
    using ImGuiNET;

    /// <summary>
    ///     Text roles. Every role is a separately rasterized size, so nothing is a stretched bitmap.
    /// </summary>
    public enum UiFont
    {
        /// <summary>Captions, badges and dense tables.</summary>
        Detail,

        /// <summary>Default UI text; its size is the user's font size setting.</summary>
        Body,

        /// <summary>Section titles.</summary>
        Header,

        /// <summary>Page titles.</summary>
        Headline,

        /// <summary>Large numbers and scaled-up overlay labels.</summary>
        Display,

        /// <summary>Fixed-width digits; ASCII only, anything else falls back to body text.</summary>
        Mono,
    }

    /// <summary>
    ///     Builds and hands out the overlay's fonts. Latin text and digits come from Barlow, CJK from
    ///     the configured font (Microsoft YaHei by default). All faces are sized to the same em, so
    ///     mixed Chinese/English lines share one baseline, weight and optical size.
    /// </summary>
    public static class UiFonts
    {
        // EVE type scale: 12 / 14 / 16 / 19 / 24 px, expressed relative to the body size.
        private static readonly float[] RoleScale = { 12f / 14f, 1f, 16f / 14f, 19f / 14f, 24f / 14f, 13f / 14f };
        private static readonly ImFontPtr[] Loaded = new ImFontPtr[RoleScale.Length];
        private static readonly HashSet<char>[] Missing = new HashSet<char>[RoleScale.Length];
        private static int builtGeneration = -1;

        // ImGui keeps range pointers until the atlas is built, so they stay pinned for the process.
        private static readonly IntPtr LatinRange = Pin(0x0020, 0x024F, 0x1E00, 0x1EFF, 0x20A0, 0x20BF);
        private static readonly IntPtr AsciiRange = Pin(0x0020, 0x007E);
        private static readonly IntPtr WesternRange = Pin(0x0020, 0x052F, 0x1E00, 0x2BFF);
        private static readonly IntPtr HangulRange = Pin(0x1100, 0x11FF, 0x3130, 0x318F, 0xAC00, 0xD7A3);
        private static readonly IntPtr ThaiRange = Pin(0x0E00, 0x0E7F);
        private static readonly IntPtr BmpRange = Pin(0x0020, 0xFFFF);

        // No Latin block here: Barlow owns it.
        private static readonly IntPtr CjkRange = Pin(
            0x2000, 0x206F, 0x2100, 0x27BF, 0x3000, 0x30FF, 0x3130, 0x318F, 0x31F0, 0x31FF,
            0x4E00, 0x9FFF, 0xAC00, 0xD7A3, 0xF900, 0xFAFF, 0xFF00, 0xFFEF);

        // False before the first build and after anything else replaced the atlas behind our back.
        private static bool Ready => Core.Overlay != null && builtGeneration == Core.Overlay.FontGeneration;

        /// <summary>Gets the height, in pixels, of body text.</summary>
        public static float BodySize => Ready ? Loaded[(int)UiFont.Body].FontSize : ImGui.GetFontSize();

        /// <summary>Gets the font of a role.</summary>
        /// <param name="role">text role.</param>
        /// <returns>the font, or the current font while the atlas is not built yet.</returns>
        public static ImFontPtr Get(UiFont role) => Ready ? Loaded[(int)role] : ImGui.GetFont();

        /// <summary>Makes a role the current font. Always pair with <see cref="Pop"/>.</summary>
        /// <param name="role">text role.</param>
        public static void Push(UiFont role) => ImGui.PushFont(Get(role));

        /// <summary>Restores the font that was current before <see cref="Push"/>.</summary>
        public static void Pop() => ImGui.PopFont();

        /// <summary>
        ///     Makes body text <paramref name="scale"/> times larger for the widgets that follow, using
        ///     the closest rasterized size. Call right after Begin and pair with <see cref="PopScale"/>.
        /// </summary>
        /// <param name="scale">multiplier on the body size.</param>
        public static void PushScale(float scale)
        {
            var target = BodySize * scale;
            var font = Nearest(target, true);
            ImGui.PushFont(font);
            ImGui.SetWindowFontScale(target / font.FontSize);
        }

        /// <summary>Undoes <see cref="PushScale"/>.</summary>
        public static void PopScale()
        {
            ImGui.SetWindowFontScale(1f);
            ImGui.PopFont();
        }

        /// <summary>
        ///     Scales all text drawn or measured until the returned scope is disposed, switching to the
        ///     closest rasterized size. Scopes may be nested.
        /// </summary>
        /// <param name="scale">multiplier on the current text size.</param>
        /// <returns>scope that restores the previous size.</returns>
        public static ScaleScope Scaled(float scale) => new(scale);

        /// <summary>
        ///     Picks the rasterized size that displays best at <paramref name="pixels"/>.
        /// </summary>
        /// <param name="pixels">wanted text height.</param>
        /// <param name="allGlyphs">only consider sizes that carry the full character set.</param>
        /// <returns>the font to draw with.</returns>
        public static ImFontPtr Nearest(float pixels, bool allGlyphs = false)
        {
            if (!Ready)
            {
                return ImGui.GetFont();
            }

            var best = Loaded[(int)UiFont.Detail];
            var last = allGlyphs ? UiFont.Header : UiFont.Display;
            for (var role = UiFont.Body; role <= last && best.FontSize < pixels * 0.97f; role++)
            {
                best = Loaded[(int)role];
            }

            return best;
        }

        /// <summary>
        ///     Same as <see cref="Nearest(float, bool)"/>, but skips sizes that lack a character of
        ///     <paramref name="text"/> (the two largest sizes only carry common Chinese).
        /// </summary>
        /// <param name="pixels">wanted text height.</param>
        /// <param name="text">text that will be drawn.</param>
        /// <returns>the font to draw with.</returns>
        public static ImFontPtr Nearest(float pixels, string text)
        {
            var font = Nearest(pixels);
            return Ready && font.FontSize > Loaded[(int)UiFont.Header].FontSize && !HasAll(font, text)
                ? Nearest(pixels, true)
                : font;
        }

        /// <summary>Draws a number in fixed-width digits, or in body text if it is not plain ASCII.</summary>
        /// <param name="text">text to draw.</param>
        public static void TextMono(string text)
        {
            foreach (var c in text)
            {
                if (c > 0x7E)
                {
                    ImGui.TextUnformatted(text);
                    return;
                }
            }

            Push(UiFont.Mono);
            ImGui.TextUnformatted(text);
            Pop();
        }

        /// <summary>
        ///     Rebuilds every font from the current settings. The atlas is swapped between two frames.
        /// </summary>
        public static unsafe void Rebuild()
        {
            if (Core.Overlay == null)
            {
                return;
            }

            var settings = Core.GHSettings;
            var bodySize = (float)Math.Clamp(settings.FontSize, 13, 40);
            var mainPath = settings.FontPathName;
            var fullCoverage = settings.UniversalFont;
            var language = settings.UiLanguage;
            var mainRange = MiscHelper.TryConvertStringToImGuiGlyphRanges(settings.FontCustomGlyphRange, out var custom)
                ? Pin(custom)
                : CjkRange;

            Core.Overlay.ReplaceFont(cfgRaw =>
            {
                builtGeneration = -1;
                var fonts = ImGui.GetIO().Fonts;
                var cfg = new ImFontConfigPtr(cfgRaw);
                var files = new Dictionary<string, FontFile?>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    // Large body sizes get fewer full-CJK sizes, keeping the texture under D3D11's limit.
                    var compact = bodySize > 24f;
                    Build(fonts, cfg, files, bodySize, mainPath, mainRange, language, fullCoverage, compact);
                    if (fonts.TexHeight > 16384)
                    {
                        Build(fonts, cfg, files, bodySize, mainPath, mainRange, language, false, true);
                    }

                    fonts.ClearInputData(); // drops the pointers into the files released below
                    foreach (var set in Missing)
                    {
                        set?.Clear();
                    }

                    builtGeneration = Core.Overlay.FontGeneration;
                }
                finally
                {
                    foreach (var file in files.Values)
                    {
                        file?.Dispose();
                    }
                }
            });
        }

        private static void Build(
            ImFontAtlasPtr fonts,
            ImFontConfigPtr cfg,
            Dictionary<string, FontFile?> files,
            float bodySize,
            string mainPath,
            IntPtr mainRange,
            OverlayLanguage language,
            bool fullCoverage,
            bool compact)
        {
            fonts.Clear();
            fonts.TexDesiredWidth = 8192;
            fonts.Flags |= ImFontAtlasFlags.NoPowerOfTwoHeight;
            cfg.FontDataOwnedByAtlas = false;

            var bundled = Path.Combine(AppContext.BaseDirectory, "fonts");
            var system = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            FontFile? Load(string path)
            {
                if (!files.TryGetValue(path, out var file))
                {
                    files[path] = file = FontFile.TryOpen(path);
                }

                return file;
            }

            var barlow = Load(Path.Combine(bundled, "Barlow-Medium.ttf"));
            var mono = Load(Path.Combine(bundled, "JetBrainsMono-Regular.ttf"));
            var main = Load(mainPath) ?? Load(Path.Combine(system, "msyh.ttc"));
            var western = Load(Path.Combine(system, "segoeui.ttf"));
            var symbols = Load(Path.Combine(system, "seguisym.ttf"));
            var dejaVu = Load(Path.Combine(bundled, "DejaVuSans.ttf"));
            var korean = language == OverlayLanguage.Korean ? Load(Path.Combine(system, "malgun.ttf")) : null;
            var thai = language == OverlayLanguage.Thai ? Load(Path.Combine(system, "leelawui.ttf")) : null;
            var unifont = fullCoverage ? Load(Path.Combine(bundled, "unifont.ttf")) : null;

            for (var role = UiFont.Detail; role <= UiFont.Mono; role++)
            {
                var size = MathF.Round(bodySize * RoleScale[(int)role] * 2f) / 2f;
                var allGlyphs = role == UiFont.Body || (!compact && role is UiFont.Detail or UiFont.Header);
                var isFirst = true;

                // The first face defines the line box; every other one is sized to the same em.
                var em = size / (main ?? barlow ?? dejaVu)?.LineHeight ?? size;
                void Add(FontFile? file, IntPtr range, int oversample)
                {
                    if (file == null)
                    {
                        return;
                    }

                    cfg.MergeMode = !isFirst;
                    cfg.OversampleH = oversample;
                    cfg.OversampleV = 1;
                    var font = fonts.AddFontFromMemoryTTF(
                        file.Data, file.Length, isFirst ? size : em * file.LineHeight, cfg, range);
                    if (isFirst)
                    {
                        Loaded[(int)role] = font;
                        isFirst = false;
                    }
                }

                if (role == UiFont.Mono)
                {
                    // A lone CJK space from the main font keeps the line box equal to the other roles.
                    Add(main, SpaceOnly, 1);
                    Add(mono, AsciiRange, 2);
                    Add(barlow, LatinRange, 2);
                }
                else
                {
                    var range = allGlyphs || mainRange != CjkRange
                        ? mainRange
                        : CommonCjkRange(fonts);
                    Add(main, range, role == UiFont.Header ? 1 : 2);
                    Add(barlow, LatinRange, 2);
                    Add(korean, HangulRange, 1);
                    Add(thai, ThaiRange, 2);
                    Add(western, WesternRange, 2);
                    if (role <= UiFont.Header)
                    {
                        Add(symbols, WesternRange, 1);
                    }

                    Add(dejaVu, WesternRange, 1);
                    if (role == UiFont.Body)
                    {
                        Add(unifont, BmpRange, 1);
                    }
                }

                if (isFirst)
                {
                    Loaded[(int)role] = fonts.AddFontDefault();
                }
            }

            cfg.MergeMode = false;
            unsafe
            {
                ImGuiNative.igGetIO()->FontDefault = Loaded[(int)UiFont.Body].NativePtr;
            }

            fonts.Build();
        }

        private static IntPtr commonCjk;

        // Simplified Chinese common set plus every character the UI translations use, minus Latin.
        private static IntPtr CommonCjkRange(ImFontAtlasPtr fonts)
        {
            if (commonCjk != IntPtr.Zero)
            {
                return commonCjk;
            }

            var wanted = new SortedSet<ushort>();
            unsafe
            {
                for (var p = (ushort*)fonts.GetGlyphRangesChineseSimplifiedCommon(); *p != 0; p += 2)
                {
                    for (int c = p[0]; c <= p[1]; c++)
                    {
                        wanted.Add((ushort)c);
                    }
                }
            }

            foreach (var root in new[] { "Localization", "Plugins" })
            {
                var dir = Path.Combine(AppContext.BaseDirectory, root);
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(dir, "zh-*.json", SearchOption.AllDirectories))
                {
                    foreach (var c in File.ReadAllText(file))
                    {
                        wanted.Add(c);
                    }
                }
            }

            wanted.RemoveWhere(c => c < 0x2000);
            var ranges = new List<ushort>();
            foreach (var c in wanted)
            {
                if (ranges.Count > 0 && ranges[^1] == c - 1)
                {
                    ranges[^1] = c;
                }
                else
                {
                    ranges.Add(c);
                    ranges.Add(c);
                }
            }

            return commonCjk = Pin(ranges.ToArray());
        }

        private static readonly IntPtr SpaceOnly = Pin(0x3000, 0x3000);

        private static unsafe bool HasAll(ImFontPtr font, string text)
        {
            var role = Array.FindIndex(Loaded, f => f.NativePtr == font.NativePtr);
            var missing = Missing[role] ??= new HashSet<char>();
            foreach (var c in text)
            {
                if (c < 0x250)
                {
                    continue;
                }

                if (missing.Contains(c))
                {
                    return false;
                }

                if (font.FindGlyphNoFallback(c).NativePtr == null)
                {
                    missing.Add(c);
                    return false;
                }
            }

            return true;
        }

        private static IntPtr Pin(params ushort[] ranges)
        {
            if (ranges.Length == 0 || ranges[^1] != 0)
            {
                Array.Resize(ref ranges, ranges.Length + 1);
            }

            return GCHandle.Alloc(ranges, GCHandleType.Pinned).AddrOfPinnedObject();
        }

        /// <summary>Restores the previous text size when disposed. See <see cref="Scaled"/>.</summary>
        public readonly struct ScaleScope : IDisposable
        {
            private readonly ImFontPtr font;
            private readonly float previous;

            internal ScaleScope(float scale)
            {
                var target = ImGui.GetFontSize() * scale;
                this.font = Nearest(target, true);
                this.previous = this.font.Scale;
                this.font.Scale = target / this.font.FontSize;
                ImGui.PushFont(this.font);
            }

            /// <inheritdoc />
            public void Dispose()
            {
                // PopFont recomputes the previous font's size from its Scale, so restore that first.
                this.font.Scale = this.previous;
                ImGui.PopFont();
            }
        }

        /// <summary>A font file in unmanaged memory, shared by every size built from it.</summary>
        private sealed unsafe class FontFile : IDisposable
        {
            private FontFile(byte[] bytes, float lineHeight)
            {
                this.Data = Marshal.AllocHGlobal(bytes.Length);
                Marshal.Copy(bytes, 0, this.Data, bytes.Length);
                this.Length = bytes.Length;
                this.LineHeight = lineHeight;
            }

            public IntPtr Data { get; }

            public int Length { get; }

            /// <summary>Gets ascent minus descent in em; ImGui's pixel size refers to this height.</summary>
            public float LineHeight { get; }

            public static FontFile? TryOpen(string path)
            {
                try
                {
                    if (!File.Exists(path))
                    {
                        return null;
                    }

                    var bytes = File.ReadAllBytes(path);
                    return TryReadLineHeight(bytes, out var lineHeight) ? new FontFile(bytes, lineHeight) : null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Console.WriteLine($"[UiFonts] Failed to load {path}: {ex.Message}");
                    return null;
                }
            }

            public void Dispose() => Marshal.FreeHGlobal(this.Data);

            private static bool TryReadLineHeight(ReadOnlySpan<byte> data, out float lineHeight)
            {
                lineHeight = 0f;
                var font = data[..4].SequenceEqual("ttcf"u8)
                    ? (int)BinaryPrimitives.ReadUInt32BigEndian(data[12..])
                    : 0;
                int head = 0, hhea = 0;
                int tables = BinaryPrimitives.ReadUInt16BigEndian(data[(font + 4)..]);
                for (var i = 0; i < tables; i++)
                {
                    var record = data.Slice(font + 12 + (i * 16), 16);
                    var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
                    if (record[..4].SequenceEqual("head"u8))
                    {
                        head = offset;
                    }
                    else if (record[..4].SequenceEqual("hhea"u8))
                    {
                        hhea = offset;
                    }
                }

                if (head == 0 || hhea == 0)
                {
                    return false;
                }

                float unitsPerEm = BinaryPrimitives.ReadUInt16BigEndian(data[(head + 18)..]);
                lineHeight = (BinaryPrimitives.ReadInt16BigEndian(data[(hhea + 4)..]) -
                              BinaryPrimitives.ReadInt16BigEndian(data[(hhea + 6)..])) / unitsPerEm;
                return lineHeight > 0f;
            }
        }
    }
}

namespace RitualPlanner
{
    using System;

    // Where the ritual-line fields sit on the atlas panel. Shared by Atlas and Atlas2 (linked file).
    //
    // The panel's fields move with almost every game patch (0.5.5: -0x18, 1.0: +0x58, 2026-12-15: +0x8,
    // 2026-12-17: +0x8), and a stale offset fails silently: line mode reads 0, so the planner and the
    // Rite-mod predictions never show. The candidate table can be recognised by its content, and the
    // other four fields have kept the same distance from it through every one of those patches, so
    // the table is validated each frame and, when it fails, re-found by scanning the panel.
    internal sealed class RitualPanelLayout
    {
        // Distances from the candidate table's begin pointer (live 2026-12-17: table at panel+0x5E0,
        // line mode +0x687, line id +0x690, pending +0x698, committed +0x6B0; edge vector +0x5F8).
        private const int LineModeDelta = 0xA7;     // u8 bool: ritual line mode (page mode 6) active
        private const int LineIdDelta = 0xB0;       // u32 line id / TinyMT seed word 0
        private const int PendingDelta = 0xB8;      // std::vector<(i32,i32)> candidate grids
        private const int CommittedDelta = 0xD0;    // std::vector<(i32,i32)> committed line grids
        public const int EdgeVectorDelta = 0x18;    // the panel's connection-edge vector follows the table

        private const int EntryStride = 0x44;       // 17 int32: node (x,y) + 5 x (x,y,extra)
        private const int MaxCandidates = 5;
        private const int SampleEntries = 16;
        private const int ProbeStart = 0x400;
        private const int ProbeEnd = 0x900;
        private const long ProbeIntervalMs = 2000;

        private readonly Func<IntPtr, byte[], bool> readBytes;
        private int candOffset;
        private long nextProbe;
        private IntPtr validPanel, validBegin, validEnd;

        public RitualPanelLayout(Func<IntPtr, byte[], bool> readBytes, int defaultCandOffset)
        {
            this.readBytes = readBytes;
            this.candOffset = defaultCandOffset;
        }

        public int CandTableBegin => this.candOffset;
        public int CandTableEnd => this.candOffset + 8;
        public int LineMode => this.candOffset + LineModeDelta;
        public int LineId => this.candOffset + LineIdDelta;
        public int PendingVec => this.candOffset + PendingDelta;
        public int CommittedVec => this.candOffset + CommittedDelta;

        // Call once per frame before reading any ritual field. Cheap when the layout still holds:
        // a 16-byte read, plus a 16-entry sample only when the table's backing storage changed.
        // edgeOffsetHint: the caller's calibrated edge-vector offset, tried first when re-probing.
        public void Calibrate(IntPtr panel, int edgeOffsetHint = -1)
        {
            if (panel == IntPtr.Zero)
                return;

            switch (this.Check(panel, this.candOffset))
            {
                case Verdict.Valid:
                case Verdict.Empty:     // atlas still loading: nothing to judge the offset by
                    return;
            }

            long now = Environment.TickCount64;
            if (now < this.nextProbe)
                return;
            this.nextProbe = now + ProbeIntervalMs;

            if (edgeOffsetHint > EdgeVectorDelta
                && this.Check(panel, edgeOffsetHint - EdgeVectorDelta) == Verdict.Valid)
            {
                this.candOffset = edgeOffsetHint - EdgeVectorDelta;
                return;
            }

            for (int off = ProbeStart; off <= ProbeEnd; off += 8)
            {
                if (off != this.candOffset && this.Check(panel, off) == Verdict.Valid)
                {
                    this.candOffset = off;
                    return;
                }
            }
        }

        private enum Verdict { Invalid, Empty, Valid }

        private Verdict Check(IntPtr panel, int offset)
        {
            var head = new byte[16];
            if (!this.readBytes(IntPtr.Add(panel, offset), head))
                return Verdict.Invalid;
            var begin = (IntPtr)BitConverter.ToInt64(head, 0);
            var end = (IntPtr)BitConverter.ToInt64(head, 8);
            if (begin == IntPtr.Zero && end == IntPtr.Zero)
                return Verdict.Empty;
            if (panel == this.validPanel && begin == this.validBegin && end == this.validEnd)
                return Verdict.Valid;

            long bytes = end.ToInt64() - begin.ToInt64();
            if (begin.ToInt64() < 0x10000 || bytes <= 0 || bytes % EntryStride != 0
                || bytes > EntryStride * 65536L)
                return Verdict.Invalid;
            long count = bytes / EntryStride;
            if (count < 8)
                return Verdict.Invalid;

            int sample = (int)Math.Min(count, SampleEntries);
            var buf = new byte[sample * EntryStride];
            if (!this.readBytes(begin, buf))
                return Verdict.Invalid;

            // The game binary-searches the table, so it is strictly sorted by (x,y); each listed
            // candidate is a neighbouring node. A load frame can leave the entries zero-filled.
            int near = 0, far = 0;
            bool allZero = true;
            for (int e = 0; e < sample; e++)
            {
                int o = e * EntryStride;
                int x = BitConverter.ToInt32(buf, o), y = BitConverter.ToInt32(buf, o + 4);
                if (x != 0 || y != 0) allZero = false;
                if (e > 0)
                {
                    int px = BitConverter.ToInt32(buf, o - EntryStride), py = BitConverter.ToInt32(buf, o - EntryStride + 4);
                    if (x < px || (x == px && y <= py))
                        return allZero && IsZero(buf) ? Verdict.Empty : Verdict.Invalid;
                }

                for (int c = 0; c < MaxCandidates; c++)
                {
                    int co = o + 8 + c * 12;
                    long cx = BitConverter.ToInt32(buf, co), cy = BitConverter.ToInt32(buf, co + 4);
                    if (cx == 0 && cy == 0) continue;
                    if (Math.Abs(cx - x) < 64 && Math.Abs(cy - y) < 64) near++; else far++;
                }
            }

            if (near < sample / 2 || far * 10 > near)
                return Verdict.Invalid;

            this.validPanel = panel;
            this.validBegin = begin;
            this.validEnd = end;
            return Verdict.Valid;
        }

        private static bool IsZero(byte[] buf)
        {
            foreach (byte b in buf)
                if (b != 0) return false;
            return true;
        }
    }
}

namespace GameHelper.Plugin
{
    using System;
    using System.Collections.Generic;
    using System.Numerics;
    using GameOffsets.Objects.UiElement;
    using GameHelper.RemoteObjects.States.InGameStateObjects;

    /// <summary>One short-lived snapshot for stash pricing and modifier filters.</summary>
    public static class VisibleStashSlots
    {
        public sealed record Slot(IntPtr Element, IntPtr Address, string Path, Vector2 Position, Vector2 Size, bool Inventory)
        {
            // Stagger checks for in-place crafting/stack changes across several refreshes.
            internal long RefreshAt { get; init; }
            internal Vector2 Relative { get; init; }
            internal IntPtr Parent { get; init; }
            private Item? item;
            public Item? ReadItem()
            {
                if (item != null) return item;
                if (Core.Process.Handle.ReadMemory<IntPtr>(Element + 0x4E0) != Address) return null;
                var current = new Item(Address);
                return current.Path == Path ? item = current : null;
            }
        }

        private static (IntPtr Root, IntPtr Area, string Hash, bool Controller, IntPtr Left, IntPtr Right) key;
        private static long refreshAt;
        private static IReadOnlyList<Slot> slots = Array.Empty<Slot>();

        public static IReadOnlyList<Slot> Read()
        {
            var state = Core.States.InGameStateObject;
            var ui = state.GameUi;
            var root = ui.Address;
            if (root == IntPtr.Zero) return Array.Empty<Slot>();
            bool controller = Core.GHSettings.EnableControllerMode;
            var area = state.CurrentAreaInstance;
            var current = (root, area.Address, area.AreaHash, controller, ui.LeftPanel.Address, ui.RightPanel.Address);
            long now = Environment.TickCount64;
            if (key == current && now < refreshAt) return slots;

            var previous = new Dictionary<IntPtr, Slot>(slots.Count);
            if (key == current)
                foreach (var slot in slots) previous[slot.Element] = slot;
            var result = new List<Slot>(slots.Count);
            var visited = new HashSet<IntPtr>();
            var items = new HashSet<IntPtr>();
            if (controller)
            {
                // A controller HUD can shift index on zone change. Its two columns swap
                // when opening a stash versus a vendor. Only inspect the first page.
                foreach (var hud in Children(root))
                {
                    var sections = Children(hud);
                    if (sections.Length < 3 || sections.Length > 12) continue;
                    var columns = Children(sections[2]);
                    if (columns.Length < 2) continue;
                    for (int i = 0; i < 2; i++)
                    {
                        var column = Children(columns[i]);
                        if (column.Length == 0) continue;
                        var page = column[0];
                        var parts = Children(page);
                        if (parts.Length == 0) continue;
                        var content = Children(parts[0]);
                        if (content.Length == 0 || !Visible(content[0], out var body)) continue;
                        // Both containers have two children. The wide 12x5 inventory
                        // swaps sides, while the taller stash owns the tab selector.
                        var branches = Children(content[0]);
                        if (branches.Length != 2 || body.UnscaledSize.Y <= 0) continue;
                        if (body.UnscaledSize.X > body.UnscaledSize.Y * 1.5f &&
                            Children(branches[0]).Length >= 3)
                            Scan(branches[0], true);
                        else if (body.UnscaledSize.X < body.UnscaledSize.Y && Children(branches[1]).Length > 0)
                            Scan(branches[1], false);
                    }
                }
            }
            else
            {
                Scan(ui.LeftPanel.Address, false);
                // The bag grid moved from child 36 to 39. Ignore equipment slots.
                foreach (var section in Children(ui.RightPanel.Address))
                foreach (var grid in Children(section))
                {
                    if (!Visible(grid, out var body)) continue;
                    var size = body.UnscaledSize;
                    if (size.Y > 0 && Math.Abs(size.X / size.Y - 12f / 5f) < 0.05f)
                        Scan(grid, true);
                }
            }

            key = current;
            refreshAt = now + (result.Count == 0 ? 100 : 135);
            slots = result;
            return slots;

            void Scan(IntPtr panel, bool inventory)
            {
                var queue = new Queue<IntPtr>();
                queue.Enqueue(panel);
                while (queue.TryDequeue(out var el) && visited.Count < 8000)
                {
                    if (el == IntPtr.Zero || !visited.Add(el) || !Visible(el, out var data)) continue;
                    foreach (var child in Core.Process.Handle.ReadStdVector<IntPtr>(data.ChildrensPtr))
                        queue.Enqueue(child);
                    if (data.UnscaledSize.X <= 0 || data.UnscaledSize.Y <= 0) continue;
                    var ptr = Core.Process.Handle.ReadMemory<IntPtr>(el + 0x4E0);
                    if (ptr == IntPtr.Zero || items.Contains(ptr)) continue;
                    var relative = new Vector2(data.RelativePosition.X, data.RelativePosition.Y);
                    if (previous.TryGetValue(el, out var old) && old.Address == ptr &&
                        old.Inventory == inventory && old.Relative == relative &&
                        old.Parent == data.ParentPtr && now < old.RefreshAt)
                    {
                        items.Add(ptr);
                        result.Add(old);
                        continue;
                    }
                    if (!PluginUiElementReflection.TryValidateItemAddress(ptr, out var path, out _) ||
                        !PluginUiElementReflection.TryGetAbsoluteRect(el, out var pos, out var size)) continue;
                    items.Add(ptr);
                    // Spread the first refresh over five ticks, then keep the cadence.
                    var delay = old?.Address == ptr ? 675 : 135 * (1 + result.Count % 5);
                    result.Add(new Slot(el, ptr, path, pos, size, inventory)
                    {
                        RefreshAt = now + delay, Relative = relative, Parent = data.ParentPtr,
                    });
                }
            }
        }

        private static bool Visible(IntPtr address, out UiElementBaseOffset data) =>
            Core.Process.Handle.TryReadMemory(address, out data) && data.Self == address &&
            UiElementBaseFuncs.IsVisibleChecker(data.Flags);

        private static IntPtr[] Children(IntPtr address) =>
            address != IntPtr.Zero && Visible(address, out var data)
                ? Core.Process.Handle.ReadStdVector<IntPtr>(data.ChildrensPtr)
                : Array.Empty<IntPtr>();
    }
}

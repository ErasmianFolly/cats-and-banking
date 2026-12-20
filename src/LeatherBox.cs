// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Fcs;
using Meitou.Data.Ui;
using Meitou.Game.Host.Input;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Items;

public sealed partial class InventoryCats : IModDataPhase
{
    private const string LeatherBox = "100-Cats and Banking.mod";
    private const int BoxColumns = 5, BoxRows = 4, BoxStackLimit = 1000;
    private const int BoxSlotCount = BoxColumns * BoxRows, BoxMaxCats = BoxSlotCount * BoxStackLimit;
    private const string BoxCoinSection = "backpack_content";
    private static readonly ConditionalWeakTable<Inventory, object> BoxGrids = new();
    private static readonly ConditionalWeakTable<object, BoxPanel> BoxPanels = new();
    private static readonly ConditionalWeakTable<World, BoxState> BoxStates = new();
    private static readonly ConditionalWeakTable<Inventory, object> Restacked = new();
    private static FieldInfo? boxViewportWidth, boxViewportHeight;
    [ThreadStatic] private static bool bypassBoxes;
    private sealed record BoxCommand(CharacterId Owner, string Section, int X, int Y, int Amount = 0,
        bool Withdraw = false, bool Close = false) : SimCommand, IPausedCommand;
    private sealed record BoxSendCommand(CharacterId Owner, ItemInstance Box, BoxStack Stack, CharacterId Recipient)
        : SimCommand, IPausedCommand;
    private readonly record struct BoxStack(ItemInstance? Item, int Quantity);
    private sealed record BoxView(CharacterId Owner, ItemInstance Box, BoxStack[] Slots, int Loose, int Total);
    private sealed class BoxState
    {
        public CharacterId Owner;
        public ItemInstance? Item;
        public BoxView? View;
    }
    private sealed class BoxPanel
    {
        public const int Width = 310, Height = 324;
        public CharacterId Owner;
        public InventoryItemView? Item;
        public Vector2 Position = new(380, 160);
        public Vector2? DragOffset;
        public UiRect Bounds => new(Position.X, Position.Y, Width, Height);
        public UiRect Title => new(Position.X + 12, Position.Y + 7, 258, 25);
        public UiRect Slot(int index) => new(Position.X + 14 + index % BoxColumns * 56, Position.Y + 55 + index / BoxColumns * 46, 54, 44);
    }

    public void EditData(ModDataContext context)
    {
        context.Edit(Cats).Ints["stackable"] = 100;
        var tied = context.Edit(CatString);
        tied.Ints["inventory footprint width"] = 2;
        tied.Ints["inventory footprint height"] = 1;
        tied.Ints["stackable"] = StringStackLimit;
        tied.Ints["item function"] = 0;
        tied.Ints["value"] = CatsPerString;
        tied.Floats["weight kg"] = 1f;
        tied.Strings["description"] = "One hundred Cats threaded on a string. Spend it directly, deposit it into a Catbox, or right-click it to untie it.";
        var box = context.Add(LeatherBox, FcsRecordType.Item, "Leather Cats Box");
        box.Ints["inventory footprint width"] = 2;
        box.Ints["inventory footprint height"] = 2;
        box.Ints["stackable"] = 1;
        box.Ints["slot"] = 7;
        box.Ints["value"] = 500;
        box.Floats["weight kg"] = .5f;
        box.Bools["auto icon image"] = false;
        box.Filenames["icon"] = @".\icons\LeatherCatsBox.png";
        box.Filenames["mesh"] = @".\cats\CatsLeatherBox.mesh";
        box.Filenames["ground mesh"] = @".\cats\CatsLeatherBox.mesh";
        box.Strings["description"] = "A reinforced leather box for Cats. Holds twenty stacks of 1,000 Cats with 70% reduced coin weight. Carry it in your inventory and right-click to open. Stored Cats remain available for spending. Right-click loose Cats in your inventory and choose Craft Catbox to make one from 5 Leather.";
    }

    public void EditLateData(ModDataContext context)
    {
        // Sell alongside existing backpacks: preserve every shop's other stock and quantities.
        foreach (var record in context.Data.Records.Values.Where(r => r.Type.ToString() == "VendorList" &&
            (r.Name.StartsWith("item vendor", StringComparison.OrdinalIgnoreCase) ||
             r.Name.StartsWith("adventure shop", StringComparison.OrdinalIgnoreCase) ||
             r.Name == "medical and travel supplies")))
            foreach (string category in record.ReferenceLists)
                if (record.GetReferences(category).Any(r => context.Data.Find(r.TargetStringId)?.Type == FcsRecordType.Container))
                    context.Edit(record.StringId).References[category] = [new(LeatherBox, 100, 1, 2)];
    }

    private static void InstallBoxes(ModContext context)
    {
        void Patch(Type type, string method, string name, bool prefix = false) =>
            context.Harmony.Patch(AccessTools.Method(type, method),
                prefix: prefix ? new HarmonyMethod(typeof(InventoryCats), name) : null,
                postfix: prefix ? null : new HarmonyMethod(typeof(InventoryCats), name));
        Patch(typeof(ItemFactory), "Make", nameof(MakeBox));
        Patch(typeof(ItemInstance), "Copied", nameof(CopyBox));
        Patch(typeof(ItemInstance), "WeightOf", nameof(BoxWeight));
        Patch(typeof(Inventory), "LimitOf", nameof(CatsLimit));
        Patch(typeof(Inventory), "Add", nameof(AddBoxCats), true);
        context.Harmony.Patch(AccessTools.Method(typeof(Inventory), "AddTo"),
            prefix: new HarmonyMethod(typeof(InventoryCats), nameof(BoxOnlyCats)),
            postfix: new HarmonyMethod(typeof(InventoryCats), nameof(PackAfterBoxDeposit)));
        Patch(typeof(Inventory), "Room", nameof(BoxRoom), true);
        Patch(typeof(Inventory), "Place", nameof(BoxPlace), true);
        Patch(typeof(InventoryCommands), "FitsInBag", nameof(BoxInBag));
        var player = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        boxViewportWidth = AccessTools.Field(player, "Width");
        boxViewportHeight = AccessTools.Field(player, "Height");
        Patch(player, "MouseDown", nameof(BoxDown), true);
        Patch(player, "MouseMove", nameof(BoxMove), true);
        Patch(player, "MouseUp", nameof(BoxUp), true);
        Patch(player, "ArrangeUi", nameof(DrawBox));
        InstallBoxDrop(context, player);
    }

    private static void MakeBox(ItemInstance? __result)
    {
        if (__result is not { Record: LeatherBox } box) return;
        if (box.Contents is null)
            AccessTools.PropertySetter(typeof(ItemInstance), nameof(ItemInstance.Contents))
                .Invoke(box, new object[] { new Inventory(BoxColumns, BoxRows) });
        BoxGrids.GetOrCreateValue(box.Contents!);
    }
    private static void CopyBox(ItemInstance __result)
    {
        if (__result.Record == LeatherBox && __result.Contents is { } contents)
            BoxGrids.GetOrCreateValue(contents);
    }
    private static bool IsBox(Inventory inventory) => BoxGrids.TryGetValue(inventory, out _);
    private static void CatsLimit(Inventory __instance, ItemInstance __0, ref int __result)
    {
        if (__0.Record == Cats) __result = IsBox(__instance) ? BoxStackLimit : 100;
        else if (__0.Record == CatString) __result = StringStackLimit;
    }
    private static void BoxWeight(ItemInstance __instance, bool __0, ref float __result)
    {
        if (__instance.Record == LeatherBox)
            __result = __instance.UnitWeight * __instance.Quantity +
                (__instance.Contents?.ContentWeight(__0) ?? 0) * .3f;
    }
    private static void BoxInBag(ItemInstance __0, ref bool __result)
    {
        if (__0.Record == LeatherBox) __result = false;
    }
    private static bool BoxOnlyCats(Inventory __instance, string __0, ItemInstance __1, ref bool __result)
    {
        if (IsBox(__instance))
        {
            if (__1.Record == Cats)
            {
                PackBox(__instance);
                return true;
            }
            __result = false;
            return false;
        }
        if (!bypassBoxes && __0 == "main" && __1.Record == Cats)
            foreach (var box in BoxesIn(__instance))
                if (box.Contents!.Add(__1)) { __result = true; return false; }
        return true;
    }
    private static bool BoxPlace(Inventory __0, ItemInstance __2, ref bool __result)
    {
        if (!IsBox(__0) || __2.Record == Cats) return true;
        __result = false;
        return false;
    }
    private static bool BoxRoom(Inventory __0, ItemInstance __2, ref bool __result)
    {
        if (IsBox(__0) && __2.Record != Cats) { __result = false; return false; }
        if (!IsBox(__0) && !bypassBoxes && __2.Record == Cats &&
            BoxesIn(__0).Any(b => BoxCapacity(b.Contents!) > 0))
        { __result = true; return false; }
        return true;
    }
    private static IEnumerable<ItemInstance> BoxesIn(Inventory root) =>
        root.All().Where(i => i.Record == LeatherBox && i.Contents is not null);
    private static int BoxCapacity(Inventory contents) =>
        Math.Max(0, BoxMaxCats - contents.Items.Sum(i => i.Quantity));
    private static bool AddBoxCats(Inventory __instance, ItemInstance __0, ref bool __result)
    {
        if (IsBox(__instance))
        {
            __result = __0.Record == Cats && __instance.AddTo(BoxCoinSection, __0);
            return false;
        }
        if (bypassBoxes || __0.Record != Cats) return true;
        foreach (var box in BoxesIn(__instance))
            if (box.Contents!.Add(__0)) { __result = true; return false; }
        return true;
    }

    private static void PackAfterBoxDeposit(Inventory __instance, ItemInstance __1)
    {
        if (__1.Record == Cats && IsBox(__instance)) PackBox(__instance);
    }

    private static void PackBox(Inventory contents)
    {
        var items = contents.Items;
        if (items.Count == 0 || items.Count > BoxSlotCount ||
            items.Any(i => !PhysicalCats(i) || i.Width != 1 || i.Height != 1 || i.Quantity > BoxStackLimit))
            return;

        bool packed = true;
        for (int i = 0; i < items.Count; i++)
        {
            var stack = items[i];
            if (stack.Section == BoxCoinSection && stack.X == i % BoxColumns && stack.Y == i / BoxColumns &&
                (stack.Quantity == BoxStackLimit || i == items.Count - 1)) continue;
            packed = false;
            break;
        }
        if (packed) return;

        // Merge only compatible stacks so tags and ownership marks survive packing old saves.
        items.Sort((a, b) => (a.Y * BoxColumns + a.X).CompareTo(b.Y * BoxColumns + b.X));
        for (int i = 0; i < items.Count; i++)
        {
            var stack = items[i];
            for (int j = i + 1; j < items.Count && stack.Quantity < BoxStackLimit;)
            {
                var next = items[j];
                if (InventoryCommands.Stackable(stack, next))
                    InventoryCommands.Merge(stack, next, Math.Min(BoxStackLimit - stack.Quantity, next.Quantity));
                if (next.Quantity == 0) items.RemoveAt(j);
                else j++;
            }
        }
        var ordered = items.OrderByDescending(i => i.Quantity == BoxStackLimit).ToArray();
        items.Clear();
        for (int i = 0; i < ordered.Length; i++)
        {
            var stack = ordered[i];
            stack.Section = BoxCoinSection;
            stack.X = i % BoxColumns;
            stack.Y = i / BoxColumns;
            items.Add(stack);
        }
    }

    // Commands run at the same simulation boundary as the existing paused banking/split operations.
    private static void ApplyBox(World world, BoxCommand request, ItemFactory factory)
    {
        var state = BoxStates.GetOrCreateValue(world);
        if (request.Close) { state.Item = null; state.View = null; return; }
        if (!world.Characters.TryResolveNext(request.Owner, out int slot) ||
            world.Characters.Cold(slot) is not { IsPlayer: true, Inventory: { } root } owner) return;
        var box = request.Amount > 0 && state.Owner == request.Owner && state.Item is { } opened && root.All().Contains(opened)
            ? opened : root.Shown().Select(p => p.Item).FirstOrDefault(i => i.Record == LeatherBox &&
                i.Section == request.Section && i.X == request.X && i.Y == request.Y);
        if (box?.Contents is not { } contents) return;
        state.Owner = request.Owner;
        state.Item = box;
        PackBox(contents);
        int remaining = Math.Max(0, request.Amount);
        var sources = request.Withdraw
            ? contents.Items.AsEnumerable().Reverse().Where(PhysicalCats).Select(i => (Grid: contents, Coins: i)).ToArray()
            : CoinGrids(root).Where(g => !IsBox(g))
                .SelectMany(g => g.Items.Where(PhysicalCurrency).Select(i => (Grid: g, Coins: i)))
                .OrderBy(p => p.Coins.Record == CatString).ToArray();
        foreach (var (grid, coins) in sources)
        {
            if (remaining == 0) break;
            if (coins.Record == CatString)
            {
                remaining -= DepositStringValue(factory, contents, coins, remaining, out var change);
                if (coins.Quantity == 0) grid.Items.Remove(coins);
                if (change is not null) DeliverLooseCats(world, slot, root, change);
                continue;
            }
            int quantity = Math.Min(remaining, coins.Quantity);
            var moved = coins.WithQuantity(quantity);
            bool previous = bypassBoxes;
            bool placed;
            try
            {
                bypassBoxes = request.Withdraw;
                placed = request.Withdraw ? root.Add(moved, InventoryCommands.MainClosed(owner)) : contents.Add(moved);
            }
            finally { bypassBoxes = previous; }
            int transferred = placed ? quantity : quantity - moved.Quantity;
            coins.Quantity -= transferred;
            remaining -= transferred;
            if (coins.Quantity == 0) grid.Items.Remove(coins);
            if (request.Withdraw && transferred < quantity) break;
        }
        if (remaining > 0) world.Post($"Moved {request.Amount - remaining:N0} Cats. There is not enough room for the remainder.");
        RefreshBox(world);
    }
    private static void RefreshBox(World world)
    {
        if (!BoxStates.TryGetValue(world, out var state) || state.Item is not { Contents: { } contents } item) return;
        if (!world.Characters.TryResolveNext(state.Owner, out int slot) ||
            world.Characters.Cold(slot) is not { IsPlayer: true, Inventory: { } root } || !root.All().Contains(item))
        { state.Item = null; state.View = null; return; }
        var slots = new BoxStack[BoxSlotCount];
        foreach (var coins in contents.Items.Where(PhysicalCats))
            if (coins.X >= 0 && coins.X < BoxColumns && coins.Y >= 0 && coins.Y < BoxRows)
                slots[coins.Y * BoxColumns + coins.X] = new(coins, coins.Quantity);
        long loose = 0;
        foreach (var grid in CoinGrids(root))
            if (!IsBox(grid))
                foreach (var coins in grid.Items)
                    if (PhysicalCurrency(coins)) loose += (long)coins.Quantity * Denomination(coins.Record);
        state.View = new(state.Owner, item, slots, (int)Math.Min(int.MaxValue, loose), slots.Sum(s => s.Quantity));
    }

    private static void SendFromBox(World world, BoxSendCommand request)
    {
        var seat = world.Player.Seat;
        if (request.Seat != seat.Id || !world.Characters.TryResolveNext(request.Owner, out int slot) ||
            world.Characters.Cold(slot) is not { IsPlayer: true, Medical.Dead: not true, Inventory: { } inventory } owner ||
            !seat.Faction.Includes(owner) || !inventory.All().Contains(request.Box) ||
            request.Box.Contents is not { } contents || request.Stack.Item is not { } coins ||
            !contents.Items.Contains(coins) || !PhysicalCats(coins) || coins.Quantity != request.Stack.Quantity)
        {
            world.Post("The Cats stack has changed. Select it again to send it.");
            return;
        }
        SendCatStack(world, request.Owner, request.Recipient, contents, coins);
    }

    private static void RestackCats(World world)
    {
        foreach (var owner in Purse.Owners(world))
        {
            var root = owner.Inventory;
            if (Restacked.TryGetValue(root, out _)) continue;
            Restacked.Add(root, new());
            var loose = CoinGrids(root).Where(g => !IsBox(g))
                .SelectMany(grid => grid.Items.Where(PhysicalCats).Select(coins => (Grid: grid, Coins: coins))).ToArray();
            // An oversized loose stack identifies an inventory affected by the old limit.
            // Successful migrations remove that condition, so reloads cannot grant more boxes.
            if (!loose.Any(p => p.Coins.Quantity > 100)) continue;
            MigrateCatsToBoxes(world, owner.Slot, root, loose);
        }
    }

    private static void MigrateCatsToBoxes(World world, int slot, Inventory root,
        (Inventory Grid, ItemInstance Coins)[] loose)
    {
        if (!Purses.TryGetValue(world.Player, out var purse)) return;
        var boxes = BoxesIn(root).ToArray();
        var plans = new List<(Inventory Actual, Inventory Draft)>();
        var added = new List<ItemInstance>();
        bool committed = false;
        // Temporarily free the old coin cells. Everything is restored unchanged on failure.
        foreach (var pair in loose) pair.Grid.Items.Remove(pair.Coins);
        try
        {
            foreach (var box in boxes)
                plans.Add((box.Contents!, box.Copy().Contents!));
            foreach (var pair in loose)
            {
                var remaining = pair.Coins.WithQuantity(pair.Coins.Quantity);
                bool placed = false;
                foreach (var plan in plans)
                    if (plan.Draft.Add(remaining)) { placed = true; break; }
                while (!placed)
                {
                    if (purse.MigrationBox() is not { Contents: { } contents } box ||
                        !root.Add(box)) return;
                    added.Add(box);
                    var draft = box.Copy().Contents!;
                    plans.Add((contents, draft));
                    int before = remaining.Quantity;
                    placed = draft.Add(remaining);
                    if (!placed && remaining.Quantity >= before) return;
                }
            }
            foreach (var plan in plans)
            {
                plan.Actual.Items.Clear();
                plan.Actual.Items.AddRange(plan.Draft.Items);
            }
            committed = true;
        }
        finally
        {
            if (!committed)
            {
                foreach (var box in added) root.Items.Remove(box);
                foreach (var pair in loose) pair.Grid.Items.Add(pair.Coins);
                world.Post("There is not enough room for the free Cats boxes. Your existing Cats stacks were kept intact; nothing was dropped.");
            }
        }
        string name = world.Characters.Cold(slot)?.Name ?? "Character";
        if (added.Count > 0) purse.QueueCatboxNotice();
        world.Post($"{name}: existing Cats were safely packed into leather boxes ({added.Count} free boxes added).");
    }
    private static void QueueBox(World world, CharacterId owner, InventoryItemView item, int amount = 0, bool withdraw = false, bool close = false) =>
        world.Commands.Enqueue(new BoxCommand(owner, item.Section, item.X, item.Y,
            amount, withdraw, close) { Tick = world.Tick });

    private static Vector2 ClampBoxPosition(object player, Vector2 position) =>
        ClampCatsWindow(player, position, BoxPanel.Width, BoxPanel.Height);

    private static Vector2 ClampCatsWindow(object player, Vector2 position, int windowWidth, int windowHeight)
    {
        int width = (int?)boxViewportWidth?.GetValue(player) ?? int.MaxValue;
        int height = (int?)boxViewportHeight?.GetValue(player) ?? int.MaxValue;
        return new(Math.Clamp(position.X, 0, Math.Max(0, width - windowWidth)),
            Math.Clamp(position.Y, 0, Math.Max(0, height - windowHeight)));
    }

    private static void OpenBoxSendMenu(object player, BoxPanel panel, BoxView view, Vector2 point)
    {
        if (view.Owner != panel.Owner || panel.Item is not { } shown ||
            view.Box.Section != shown.Section || view.Box.X != shown.X || view.Box.Y != shown.Y) return;
        if (boxInventoryWindows?.GetValue(player) is { } windows && boxHeldView?.GetValue(windows) is HeldItemView) return;
        for (int i = 0; i < BoxSlotCount; i++)
        {
            var stack = view.Slots[i];
            if (stack.Quantity <= 0 || !Contains(panel.Slot(i), point)) continue;
            PlaceStackMenu(player, new SplitMenu
            {
                Owner = view.Owner, SendOnly = true,
                SendTo = (world, recipient) => world.Commands.Enqueue(new BoxSendCommand(view.Owner, view.Box, stack, recipient)
                    { Tick = world.Tick, Seat = world.Player.Seat.Id })
            }, point);
            return;
        }
    }

    private static void BoxMove(object __instance, Vector2 __0)
    {
        if (BoxPanels.TryGetValue(__instance, out var panel) && panel.DragOffset is { } offset)
            panel.Position = ClampBoxPosition(__instance, __0 - offset);
    }

    private static bool BoxUp(object __instance, MouseButton __0, Vector2 __1)
    {
        if (__0 != MouseButton.Left || !BoxPanels.TryGetValue(__instance, out var panel) ||
            panel.DragOffset is not { } offset) return true;
        panel.Position = ClampBoxPosition(__instance, __1 - offset);
        panel.DragOffset = null;
        return false;
    }

    private static bool BoxDown(object __instance, MouseButton __0, Vector2 __1, bool __2, ref bool __result)
    {
        if (__0 == MouseButton.Right && __2) return true;
        var world = WorldOf(__instance);
        if (world is null) return true;
        if (BoxPanels.TryGetValue(__instance, out var panel) && panel.Item is { } opened &&
            BoxStates.TryGetValue(world, out var state) && state.View is { } view && Contains(panel.Bounds, __1))
        {
            if (__0 != MouseButton.Left)
            {
                if (__0 == MouseButton.Right) OpenBoxSendMenu(__instance, panel, view, __1);
                __result = true;
                return false;
            }
            if (TryPlaceHeldOnOpenBox(__instance, __1)) { __result = true; return false; }
            var p = panel.Position;
            var ownerId = panel.Owner;
            if (Contains(new(p.X + 278, p.Y + 5, 25, 25), __1))
            {
                QueueBox(world, ownerId, opened, close: true);
                panel.Item = null;
                panel.DragOffset = null;
            }
            else if (Contains(panel.Title, __1))
            {
                panel.DragOffset = __1 - p;
            }
            else
            {
                bool withdraw = Contains(new(p.X + 160, p.Y + 257, 138, 27), __1);
                bool deposit = Contains(new(p.X + 12, p.Y + 257, 138, 27), __1);
                if (withdraw || deposit)
                {
                    int maximum = withdraw ? view.Total : Math.Min(view.Loose, BoxMaxCats - view.Total);
                    if (maximum > 0)
                    {
                        Menus.Remove(__instance);
                        Menus.Add(__instance, new SplitMenu { Maximum = maximum, Amount = maximum,
                            Slider = true, Verb = withdraw ? "Withdraw" : "Deposit", Position = p + new Vector2(20, 110),
                            Accept = amount => QueueBox(world, ownerId, opened, amount, withdraw) });
                    }
                }
                else for (int i = 0; i < BoxSlotCount; i++)
                    if (Contains(panel.Slot(i), __1) && view.Slots[i].Quantity > 0)
                        QueueBox(world, ownerId, opened, view.Slots[i].Quantity, true);
            }
            __result = true;
            return false;
        }
        if (__0 != MouseButton.Right || arrangeUi.Invoke(__instance, null) is not IReadOnlyList<UiControl> controls ||
            PlayerSession(__instance) is not { } session ||
            currentSnapshot.Invoke(session, null) is not WorldSnapshot { Held: null } snapshot) return true;
        if (FindBoxItem(BoxControlAt(controls, __1), snapshot) is not { } box) return true;
        panel ??= BoxPanels.GetOrCreateValue(__instance);
        panel.Owner = box.Owner;
        panel.Item = box.Item;
        panel.DragOffset = null;
        QueueBox(world, box.Owner, box.Item);
        __result = true;
        return false;
    }

    private static UiControl? BoxControlAt(IReadOnlyList<UiControl> controls, Vector2 position) =>
        controls.LastOrDefault(c => c.Pickable != false && Contains(c.Bounds, position) &&
            (c.Clip is not { } clip || Contains(clip, position)));

    private static (CharacterId Owner, InventoryItemView Item)? FindBoxItem(UiControl? cell, WorldSnapshot snapshot)
    {
        if (cell is null || !cell.Properties.TryGetValue("InventoryItem", out var text) ||
            !int.TryParse(text, out int index)) return null;
        foreach (var owner in snapshot.Characters)
            if (owner.IsPlayer && cell.Name == $"inventory-item-{owner.Id}-{index}" &&
                owner.ItemGrid?.Items.FirstOrDefault(i => i.Index == index && i.Record == LeatherBox) is { } item)
                return (owner.Id, item);
        return null;
    }

    private static void DrawBox(object __instance, ref IReadOnlyList<UiControl> __result)
    {
        if (!BoxPanels.TryGetValue(__instance, out var panel) || panel.Item is null || WorldOf(__instance) is not { } world ||
            !BoxStates.TryGetValue(world, out var state) || state.View is not { } view) return;
        var list = new List<UiControl>(__result);
        var p = panel.Position = ClampBoxPosition(__instance, panel.Position);
        bool modern = UseCatsChrome(__instance);
        Add("panel", panel.Bounds, "", new(.16f, .14f, .11f, 1), "frame");
        Add("title", panel.Title, "LEATHER CATS BOX", new(.25f, .21f, .16f, 1), "header");
        Add("close", new(p.X + 278, p.Y + 5, 25, 25), "X", new(.3f, .22f, .15f, 1), "button");
        Add("total", new(p.X + 10, p.Y + 31, 290, 23), $"{view.Total:N0} / {BoxMaxCats:N0} Cats", Vector4.Zero);
        for (int i = 0; i < BoxSlotCount; i++)
            Add("slot-" + i, panel.Slot(i),
                view.Slots[i].Quantity == 0 ? "" : view.Slots[i].Quantity.ToString("N0"), new(.29f, .25f, .19f, 1),
                view.Slots[i].Quantity == 0 ? "well" : "button");
        Add("hint", new(p.X + 9, p.Y + 240, 292, 17), "Withdrawals start at the last stack", Vector4.Zero);
        Add("deposit", new(p.X + 12, p.Y + 257, 138, 27), "Deposit Cats", new(.28f, .24f, .17f, 1), "button");
        Add("withdraw", new(p.X + 160, p.Y + 257, 138, 27), "Withdraw Cats", new(.28f, .24f, .17f, 1), "button");
        Add("weight", new(p.X + 9, p.Y + 289, 292, 23), "Coin weight reduced by 70%", Vector4.Zero);
        // Keep the amount slider and recipient list above the box.
        var menuControls = list.Where(c => c.Name.StartsWith("inventory-cats-", StringComparison.Ordinal)).ToArray();
        foreach (var c in menuControls) list.Remove(c);
        list.AddRange(menuControls);
        __result = list;
        void Add(string id, UiRect bounds, string caption, Vector4 background, string role = "text") =>
            list.Add(CatsControl(modern, "cats-box-" + id, bounds, caption, background, role, pickable: true));
    }
}

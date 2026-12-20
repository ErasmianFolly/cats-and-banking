// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Host.Input;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;
using Meitou.Simulation.Trading;

public sealed partial class InventoryCats
{
    private const string FitCaption = "InventoryCatsFitCaption";
    private static readonly ConditionalWeakTable<object, SplitMenu> Menus = new();
    private static MethodInfo arrangeUi = null!, currentSnapshot = null!, sessionWorld = null!;
    private static MethodInfo hudViewer = null!;
    private static PropertyInfo? playerSessionProperty;
    private static FieldInfo? playerSessionField;
    private static readonly ConditionalWeakTable<World, ConcurrentQueue<SplitRequest>> SplitRequests = new();

    private sealed record SplitRequest(CharacterId Owner, InventoryItemView Item, int Amount, CharacterId? Recipient = null);
    private sealed class SplitMenu
    {
        public int Maximum;
        public CharacterId Owner;
        public (CharacterId Id, string Name)[]? Recipients;
        public Action<World, CharacterId>? SendTo;
        public Action<World>? Convert;
        public string? ConversionCaption;
        public bool SendOnly;
        public bool CanCraftCatbox;
        public bool CanBundleLooseCats;
        public int MenuWidth => CanCraftCatbox || CanBundleLooseCats ? 216 : Convert is null ? 112 : 166;
        public int MenuHeight => (SendOnly ? 26 : 52) + (Convert is null ? 0 : 26) +
            (CanBundleLooseCats ? 26 : 0) + (CanCraftCatbox ? 26 : 0);
        public UiRect Send => new(Position.X, Position.Y + (SendOnly ? 0 : 26), MenuWidth, 26);
        public UiRect Conversion => new(Position.X, Send.Y + 26, MenuWidth, 26);
        public UiRect BundleAll => new(Position.X, Conversion.Y + (Convert is null ? 0 : 26), MenuWidth, 26);
        public UiRect Craft => new(Position.X, Position.Y + MenuHeight - 26, MenuWidth, 26);
        public UiRect RecipientRow(int index) => new(Position.X, Position.Y + index * 23, 180, 23);
        public Action<int>? Accept;
        public string Verb = "Split";
        public Vector2 Position;
        public bool Centered;
        public bool Slider;
        public bool Dragging;
        public int Amount;
        public UiRect Menu => new(Position.X, Position.Y, MenuWidth, 26);
        public UiRect Track => new(Position.X + 12, Position.Y + 34, 194, 20);
        public UiRect Confirm => new(Position.X + 12, Position.Y + 61, 94, 24);
        public UiRect Cancel => new(Position.X + 112, Position.Y + 61, 94, 24);
    }

    private static void InstallSplit(ModContext context)
    {
        var player = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        playerSessionProperty = AccessTools.Property(player, "Session");
        playerSessionField = playerSessionProperty is null ? AccessTools.Field(player, "Session") : null;
        var sessionType = playerSessionProperty?.PropertyType ?? playerSessionField!.FieldType;
        currentSnapshot = AccessTools.PropertyGetter(sessionType, "CurrentSnapshot");
        sessionWorld = AccessTools.PropertyGetter(AccessTools.TypeByName("Meitou.Game.Host.WorldSession"), "World");
        arrangeUi = AccessTools.Method(player, "ArrangeUi");
        Patch(arrangeUi, nameof(DrawSplit), false);
        Patch(AccessTools.Method(player, "MouseDown"), nameof(SplitDown), true);
        Patch(AccessTools.Method(player, "MouseUp"), nameof(SplitUp), true);
        Patch(AccessTools.Method(player, "MouseMove"), nameof(SplitMove), true);
        var painter = AccessTools.TypeByName("Meitou.Game.Rendering.Ui.UiPainter");
        if (AccessTools.Method(painter, "SizeCaptionFont") is { } size)
            Patch(size, nameof(AllowSmallCaption), true);
        var dock = AccessTools.TypeByName("Meitou.Game.Ui.Hud.CommandDock");
        if (AccessTools.Method(dock, "DrawCatsClockCard") is { } clock && AccessTools.PropertyGetter(player, "Viewer") is { } viewer)
        {
            hudViewer = viewer;
            context.Harmony.Patch(clock, transpiler: new HarmonyMethod(typeof(InventoryCats), nameof(RouteHudMoney)));
        }

        void Patch(MethodBase method, string name, bool prefix)
        {
            var patch = new HarmonyMethod(typeof(InventoryCats), name);
            context.Harmony.Patch(method, prefix: prefix ? patch : null, postfix: prefix ? null : patch);
        }
    }

    private static IEnumerable<CodeInstruction> RouteHudMoney(IEnumerable<CodeInstruction> instructions) =>
        instructions.MethodReplacer(hudViewer, AccessTools.Method(typeof(InventoryCats), nameof(CollectiveViewer)));

    private static SeatView CollectiveViewer(object player)
    {
        var view = (SeatView)hudViewer.Invoke(player, null)!;
        return WorldOf(player) is { } world && Purses.TryGetValue(world.Player, out var purse) && view.Money != purse.Collective
            ? view with { Money = purse.Collective } : view;
    }

    private static void AllowSmallCaption(UiControl __0, ref float __3)
    {
        if (__0.Properties.ContainsKey(FitCaption)) __3 = 0;
    }

    private static bool Contains(UiRect rectangle, Vector2 point) =>
        point.X >= rectangle.X && point.X < rectangle.X + rectangle.Width &&
        point.Y >= rectangle.Y && point.Y < rectangle.Y + rectangle.Height;

    private static bool SplitDown(object __instance, MouseButton __0, Vector2 __1, bool __2, ref bool __result)
    {
        // Leave Shift–right-click to the native inventory transfer handler.
        if (__0 == MouseButton.Right && __2)
        {
            Menus.Remove(__instance);
            return true;
        }

        if (Menus.TryGetValue(__instance, out var open))
        {
            if (open.Recipients is { } recipients && __0 == MouseButton.Left)
            {
                if (open.SendTo is { } send && WorldOf(__instance) is { } world)
                    for (int i = 0; i < recipients.Length; i++)
                        if (Contains(open.RecipientRow(i), __1))
                        {
                            send(world, recipients[i].Id);
                            break;
                        }
                Menus.Remove(__instance);
                __result = true;
                return false;
            }
            if (!open.Slider && open.Recipients is null && __0 == MouseButton.Left &&
                ActivateStackMenu(__instance, open, __1))
            {
                __result = true;
                return false;
            }
            if (open.Slider && __0 == MouseButton.Left)
            {
                if (Contains(open.Track, __1))
                {
                    open.Dragging = true;
                    SetAmount(open, __1.X);
                }
                else
                {
                    if (Contains(open.Confirm, __1))
                        open.Accept?.Invoke(open.Amount);
                    Menus.Remove(__instance);
                }
                __result = true;
                return false;
            }
            Menus.Remove(__instance);
        }

        if (__0 != MouseButton.Right || arrangeUi.Invoke(__instance, null) is not IReadOnlyList<UiControl> controls ||
            PlayerSession(__instance) is not { } session ||
            currentSnapshot.Invoke(session, null) is not WorldSnapshot { Held: null } snapshot) return true;

        var cell = controls.LastOrDefault(control => control.Pickable != false && Contains(control.Bounds, __1) &&
            (control.Clip is not { } clip || Contains(clip, __1)));
        if (cell is null ||
            !cell.Properties.TryGetValue("InventoryItem", out string? itemIndex) ||
            !int.TryParse(itemIndex, out int index)) return true;

        foreach (var owner in snapshot.Characters)
        {
            if (!owner.IsPlayer || owner.Body is { Dead: true } ||
                cell.Name != $"inventory-item-{owner.Id}-{index}" ||
                owner.ItemGrid?.Items.FirstOrDefault(i => i.Index == index && CurrencyRecord(i.Record) && i.Quantity > 0) is not { } item)
                continue;
            bool tied = item.Record == CatString;
            var menu = new SplitMenu
            {
                Owner = owner.Id,
                SendTo = (world, recipient) => QueueSplit(world, new(owner.Id, item, 0, recipient)),
                SendOnly = tied,
                CanBundleLooseCats = !tied,
                CanCraftCatbox = !tied && owner is { Animal: false, CanOpenInventory: true,
                    Body: { Dead: false, Unconscious: false, Coma: false } },
                Maximum = item.Quantity - 1, Amount = Math.Max(1, item.Quantity / 2),
                Accept = amount =>
                {
                    if (WorldOf(__instance) is { } world)
                        QueueSplit(world, new(owner.Id, item, amount));
                }
            };
            if (tied || item.Quantity == CatsPerString)
            {
                menu.ConversionCaption = tied ? "Untie String" : "String Cats Together";
                menu.Convert = world => world.Commands.Enqueue(new ConvertCats(owner.Id, item)
                    { Tick = world.Tick, Seat = world.Player.Seat.Id });
            }
            PlaceStackMenu(__instance, menu, __1);
            __result = true;
            return false;
        }
        return true;
    }

    private static object? PlayerSession(object player) =>
        playerSessionProperty?.GetValue(player) ?? playerSessionField?.GetValue(player);

    private static World? WorldOf(object player) => PlayerSession(player) is { } session &&
        sessionWorld.DeclaringType!.IsInstanceOfType(session)
        ? sessionWorld.Invoke(session, null) as World : null;

    private static void SplitMove(object __instance, Vector2 __0)
    {
        if (Menus.TryGetValue(__instance, out var menu) && menu.Dragging) SetAmount(menu, __0.X);
    }

    private static void SetAmount(SplitMenu menu, float x)
    {
        float fraction = Math.Clamp((x - menu.Track.X) / menu.Track.Width, 0f, 1f);
        menu.Amount = 1 + (int)Math.Round((double)fraction * (menu.Maximum - 1));
    }

    private static bool SplitUp(object __instance, MouseButton __0, Vector2 __1)
    {
        if (!Menus.TryGetValue(__instance, out var menu)) return true;
        if (__0 == MouseButton.Right && !menu.Slider && menu.Recipients is null)
        {
            if (!ActivateStackMenu(__instance, menu, __1) && !menu.CanBundleLooseCats && !menu.SendOnly && menu.Convert is null)
                Menus.Remove(__instance);
            return false;
        }
        if (__0 != MouseButton.Left || !menu.Dragging) return true;
        menu.Dragging = false;
        return false;
    }

    private static void PlaceStackMenu(object player, SplitMenu menu, Vector2 point)
    {
        var anchor = ClampCatsWindow(player, point + new Vector2(9, -13), menu.MenuWidth, menu.MenuHeight);
        if (anchor.X <= point.X) anchor.X = Math.Max(0, point.X - menu.MenuWidth - 9);
        menu.Position = anchor;
        Menus.Remove(player);
        Menus.Add(player, menu);
    }

    private static bool ActivateStackMenu(object player, SplitMenu menu, Vector2 point)
    {
        if (Contains(menu.Send, point)) return ShowSendRecipients(player, menu);
        if (menu.CanBundleLooseCats && Contains(menu.BundleAll, point) && WorldOf(player) is { } bundleWorld)
        {
            Menus.Remove(player);
            bundleWorld.Commands.Enqueue(new StringAllCats(menu.Owner) { Tick = bundleWorld.Tick, Seat = bundleWorld.Player.Seat.Id });
            return true;
        }
        if (menu.CanCraftCatbox && Contains(menu.Craft, point))
        {
            if (WorldOf(player) is { } craftingWorld && HasCatboxLeather(craftingWorld, menu.Owner))
            {
                Menus.Remove(player);
                QueueCatboxCraft(craftingWorld, menu.Owner);
            }
            return true;
        }
        if (menu.Convert is { } convert && Contains(menu.Conversion, point) && WorldOf(player) is { } world)
        {
            Menus.Remove(player);
            convert(world);
            return true;
        }
        if (menu.SendOnly || menu.Maximum <= 0 || !Contains(menu.Menu, point)) return false;
        menu.Slider = true;
        return true;
    }

    private static bool ShowSendRecipients(object player, SplitMenu menu)
    {
        if (WorldOf(player) is not { } world || PlayerSession(player) is not { } session ||
            currentSnapshot.Invoke(session, null) is not WorldSnapshot snapshot) return false;
        menu.Recipients = snapshot.Characters
            .Where(c => CanSendCats(world, menu.Owner, c.Id, out _))
            .Select(c => (c.Id, c.Name)).ToArray();
        menu.Position = ClampCatsWindow(player, menu.Position, 180, 23 * Math.Max(1, menu.Recipients.Length));
        return true;
    }

    private static void DrawSplit(object __instance, ref IReadOnlyList<UiControl> __result)
    {
        bool open = Menus.TryGetValue(__instance, out var menu);
        Purse? purse = null;
        var world = WorldOf(__instance);
        if (world is not null) Purses.TryGetValue(world.Player, out purse);
        if (!open && purse is null) return;
        if (!open && purse is not null && !__result.Any(control =>
            control.Name == "MoneyAmountText" && control.Caption != purse.CollectiveCaption)) return;
        var controls = new List<UiControl>(__result);
        if (purse is not null)
        {
            int i = controls.FindIndex(control => control.Name == "MoneyAmountText");
            if (i >= 0)
                controls[i] = controls[i] with { Caption = purse.CollectiveCaption };
        }
        if (menu is null)
        {
            __result = controls;
            return;
        }
        if (menu.Centered && controls.FirstOrDefault(c => c.Name == "MoneyAmountText") is { } money)
            menu.Position = new(Math.Max(0, money.Bounds.X - 218), Math.Max(0, money.Bounds.Y - 100));
        bool modern = UseCatsChrome(__instance);
        if (menu.Recipients is { } recipients)
        {
            if (recipients.Length == 0)
                Add("no-recipients", menu.RecipientRow(0), "No squadmates in range", new(.2f, .15f, .1f, 1), "frame");
            for (int i = 0; i < recipients.Length; i++)
                Add("recipient-" + i, menu.RecipientRow(i), recipients[i].Name, new(.2f, .15f, .1f, 1));
        }
        else if (!menu.Slider)
        {
            if (!menu.SendOnly) Add("option", menu.Menu, "Split stack", new(.2f, .15f, .1f, 1));
            Add("send", menu.Send, "Send to…", new(.26f, .20f, .13f, 1));
            if (menu.ConversionCaption is { } caption)
                Add("convert", menu.Conversion, caption, new(.26f, .20f, .13f, 1));
            if (menu.CanBundleLooseCats)
                Add("bundle-all", menu.BundleAll, "String All Loose Cats Together", new(.26f, .20f, .13f, 1));
            if (menu.CanCraftCatbox)
                Add("craft", menu.Craft, CatboxCraftCaption, new(.26f, .20f, .13f, 1),
                    enabled: world is not null && HasCatboxLeather(world, menu.Owner));
        }
        else
        {
            Add("panel", new(menu.Position.X, menu.Position.Y, 218, 96), "", new(.12f, .095f, .075f, 1), "frame");
            Add("amount", new(menu.Position.X + 8, menu.Position.Y + 7, 202, 24),
                $"{menu.Amount:N0} / {menu.Maximum:N0} Cats", Vector4.Zero, "well");
            float fraction = (menu.Amount - 1f) / Math.Max(1, menu.Maximum - 1);
            Add("track", menu.Track, "", new(.27f, .22f, .15f, 1), "track", fraction);
            Add("thumb", new(menu.Track.X + fraction * (menu.Track.Width - 8), menu.Track.Y, 8, menu.Track.Height),
                "", new(.76f, .63f, .4f, 1), "thumb");
            Add("confirm", menu.Confirm, menu.Verb, new(.26f, .20f, .13f, 1));
            Add("cancel", menu.Cancel, "Cancel", new(.26f, .20f, .13f, 1));
        }
        __result = controls;

        void Add(string id, UiRect area, string text, Vector4 colour, string role = "button", float? fraction = null,
            bool enabled = true) =>
            controls.Add(CatsControl(modern, "inventory-cats-" + id, area, text, colour, role, pickable: false, fraction, enabled));
    }

    private static bool CanSendCats(World world, CharacterId owner, CharacterId target, out CharacterCold recipient)
    {
        recipient = null!;
        if (owner == target || !world.Characters.TryResolveNext(owner, out int source) ||
            !world.Characters.TryResolveNext(target, out int destination) ||
            world.Characters.Cold(source) is not { IsPlayer: true, Medical.Dead: not true } sender ||
            world.Characters.Cold(destination) is not { IsPlayer: true, Medical.Dead: not true, Inventory: not null } receiver ||
            sender.SquadId != receiver.SquadId ||
            world.Systems.OfType<TradeSystem>().FirstOrDefault() is not { } trade)
            return false;

        var delta = world.Characters.Next[source].Position - world.Characters.Next[destination].Position;
        if (delta.X * delta.X + delta.Z * delta.Z > trade.Settings.PassRange * trade.Settings.PassRange) return false;
        recipient = receiver;
        return true;
    }

    private static void SendCatStack(World world, CharacterId owner, CharacterId target, Inventory grid, ItemInstance item)
    {
        if (!CanSendCats(world, owner, target, out var recipient))
        {
            world.Post("That squadmate is no longer in trading range.");
            return;
        }
        int original = item.Quantity;
        var moved = item.WithQuantity(original);
        int transferred = recipient.Inventory!.Add(moved, InventoryCommands.MainClosed(recipient))
            ? original : original - moved.Quantity;
        item.Quantity -= transferred;
        if (item.Quantity == 0) grid.Items.Remove(item);
        if (transferred > 0 && IsBox(grid)) PackBox(grid);
        long value = (long)transferred * Denomination(item.Record);
        world.Post(transferred > 0 ? $"Sent {value:N0} Cats to {recipient.Name}."
            : $"{recipient.Name} has no room for the Cats.");
    }

    private static (Inventory Grid, ItemInstance Item)? FindCarriedCurrency(Inventory inventory, InventoryItemView shown)
    {
        var grid = shown.Section == "backpack_content" ? inventory.Backpack?.Contents : inventory;
        var item = grid?.Items.FirstOrDefault(i => PhysicalCurrency(i) && i.Record == shown.Record &&
            i.Section == shown.Section && i.X == shown.X && i.Y == shown.Y && i.Quantity == shown.Quantity);
        return grid is not null && item is not null ? (grid, item) : null;
    }

    private static void ApplySplits(World world)
    {
        if (!SplitRequests.TryGetValue(world, out var queue)) return;
        while (queue.TryDequeue(out var request))
        {
            if (!world.Characters.TryResolveNext(request.Owner, out int slot) ||
                world.Characters.Cold(slot) is not { IsPlayer: true, Medical.Dead: not true, Inventory: { } inventory })
                continue;
            if (FindCarriedCurrency(inventory, request.Item) is not { } source) continue;
            var (grid, item) = source;
            if (request.Recipient is { } target)
            {
                SendCatStack(world, request.Owner, target, grid, item);
                continue;
            }
            if (item.Record != Cats || request.Amount <= 0 || request.Amount >= item.Quantity) continue;

            var section = item.Section;
            if (!grid.FindCell(section, item.Width, item.Height, out int x, out int y))
            {
                grid = ReferenceEquals(grid, inventory) ? inventory.Backpack?.Contents : inventory;
                section = ReferenceEquals(grid, inventory) ? "main" : "backpack_content";
                if (grid is null || !grid.FindCell(section, item.Width, item.Height, out x, out y))
                {
                    world.Post("No room for a second Cats stack.");
                    continue;
                }
            }

            var split = item.WithQuantity(request.Amount);
            split.Section = section;
            split.X = x;
            split.Y = y;
            item.Quantity -= request.Amount;
            grid.Items.Add(split);
        }
    }
}

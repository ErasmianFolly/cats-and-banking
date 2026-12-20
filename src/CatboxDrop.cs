// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Host;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;

public sealed partial class InventoryCats
{
    private const string BoxDropSection = "inventory-cats-box/";
    private static PropertyInfo? boxInventoryWindows;
    private static FieldInfo? boxHeldView, boxInventoryPlayer;
    private static MethodInfo? boxPlaceHeldAt, boxSayHeld, boxReturnHeldUi, boxReturnHeld, boxCharactersNear;
    private static ItemFactory boxItemFactory = null!;

    private static void InstallBoxDrop(ModContext context, Type player)
    {
        boxItemFactory = context.Population.Items;
        boxInventoryWindows = AccessTools.Property(player, "InventoryWindows");
        var inventory = boxInventoryWindows?.PropertyType;
        var held = AccessTools.TypeByName("Meitou.Simulation.Player.HeldItems");
        boxHeldView = inventory is null ? null : AccessTools.Field(inventory, "Held");
        boxInventoryPlayer = inventory is null ? null :
            AccessTools.Field(inventory, "<player>P") ?? AccessTools.Field(inventory, "player");
        boxPlaceHeldAt = inventory is null ? null : AccessTools.Method(inventory, "PlaceHeldAt", [typeof(Vector2)]);
        boxSayHeld = inventory is null ? null : AccessTools.Method(inventory, "SayHeld", [typeof(HeldCommand)]);
        boxReturnHeldUi = inventory is null ? null : AccessTools.Method(inventory, "ReturnHeldItem", Type.EmptyTypes);
        var place = held is null ? null : AccessTools.Method(held, "Place", [typeof(World), typeof(PlayerSeat), typeof(PlaceHeld)]);
        boxReturnHeld = held is null ? null : AccessTools.Method(held, "ReturnHeldItem", [typeof(World), typeof(PlayerSeat)]);
        boxCharactersNear = held is null ? null : AccessTools.Method(held, "CharactersNear", [typeof(World), typeof(ItemOwner), typeof(ItemOwner)]);
        if (boxHeldView is null || boxInventoryPlayer is null || boxPlaceHeldAt is null || boxSayHeld is null || boxReturnHeldUi is null ||
            place is null || boxReturnHeld is null || boxCharactersNear is null)
        {
            boxPlaceHeldAt = null;
            context.Log("Catbox drop targets could not be installed on this Meitou build.");
            return;
        }
        context.Harmony.Patch(place, prefix: new HarmonyMethod(typeof(InventoryCats), nameof(PlaceCatsInBox)));
        context.Harmony.Patch(boxPlaceHeldAt, prefix: new HarmonyMethod(typeof(InventoryCats), nameof(DropCatsOnBox)));
    }

    private static bool TryPlaceHeldOnOpenBox(object player, Vector2 point)
    {
        if (boxPlaceHeldAt is null || boxInventoryWindows?.GetValue(player) is not { } inventory ||
            boxHeldView!.GetValue(inventory) is not HeldItemView) return false;
        boxPlaceHeldAt.Invoke(inventory, [point]);
        return true;
    }

    private static bool DropCatsOnBox(object __instance, Vector2 __0, ref HeldItemView? ___Held)
    {
        if (___Held is not { } held || boxInventoryPlayer!.GetValue(__instance) is not { } player ||
            PlayerSession(player) is not ClientSession session ||
            arrangeUi.Invoke(player, null) is not IReadOnlyList<UiControl> controls) return true;
        var hit = BoxControlAt(controls, __0);
        if (hit is null) return true;

        (CharacterId Owner, InventoryItemView Item)? target = null;
        bool carriedCats = CurrencyRecord(held.Record) && held.From.Holder == ItemHolder.Character;
        if (hit.Name.StartsWith("cats-box-", StringComparison.Ordinal))
        {
            if (carriedCats && hit.Name.StartsWith("cats-box-slot-", StringComparison.Ordinal) &&
                BoxPanels.TryGetValue(player, out var panel) && panel.Item is { } box)
                target = (panel.Owner, box);
            if (target is null)
            {
                boxReturnHeldUi!.Invoke(__instance, null);
                return false;
            }
        }
        else if (carriedCats)
            target = FindBoxItem(hit, session.CurrentSnapshot);

        if (target is not { } drop) return true;
        // The native held-item command keeps lift and deposit ordered, including while paused.
        string section = BoxDropSection + drop.Item.Section;
        boxSayHeld!.Invoke(__instance,
            [new PlaceHeld(ItemOwner.Of(drop.Owner), section, drop.Item.X, drop.Item.Y) { Tick = session.CommandTick }]);
        ___Held = null;
        return false;
    }

    private static bool PlaceCatsInBox(object __instance, World __0, PlayerSeat __1, PlaceHeld __2)
    {
        if (!__2.Section.StartsWith(BoxDropSection, StringComparison.Ordinal)) return true;
        if (__1.Held is not { } held) return false;
        string section = __2.Section[BoxDropSection.Length..];
        if (!PhysicalCurrency(held.Item) || __2.Into.Holder != ItemHolder.Character ||
            section is not ("main" or "backpack_content") ||
            BoxDropOwner(__0, __1, held.From) is not { Inventory: { } origin } ||
            BoxDropOwner(__0, __1, __2.Into) is not { Inventory: { } root } ||
            boxCharactersNear!.Invoke(__instance, [__0, held.From, __2.Into]) is not true)
        {
            ReturnBoxDrop(__instance, __0, __1);
            return false;
        }
        var grid = section == "main" ? root : root.Backpack?.Contents;
        var box = grid?.Items.FirstOrDefault(i => i.Record == LeatherBox &&
            i.Section == section && i.X == __2.X && i.Y == __2.Y);
        if (box?.Contents is not { } contents)
        {
            ReturnBoxDrop(__instance, __0, __1);
            return false;
        }

        var coins = held.Item;
        long original = (long)coins.Quantity * Denomination(coins.Record);
        ItemInstance? change = null;
        long deposited = coins.Record == CatString
            ? DepositStringValue(boxItemFactory, contents, coins, BoxMaxCats, out change)
            : contents.Add(coins) ? original : original - coins.Quantity;
        // A partially used final string has been fully consumed and its difference is loose change.
        if (deposited == original || (coins.Record == CatString && coins.Quantity == 0))
            __1.Held = null;
        else
            ReturnBoxDrop(__instance, __0, __1);
        if (change is not null) DeliverLooseCats(__0, held.From.Character.Slot, origin, change);
        if (deposited < original)
            __0.Post(__1.Faction, deposited == 0 ? "There is no room for the Cats here." :
                $"Deposited {deposited:N0} Cats. The rest were returned.");
        return false;
    }

    private static CharacterCold? BoxDropOwner(World world, PlayerSeat seat, ItemOwner owner) =>
        owner.Holder == ItemHolder.Character &&
        world.Characters.TryResolveNext(owner.Character, out int slot) &&
        world.Characters.Cold(slot) is { IsPlayer: true, Medical.Dead: not true } actor &&
        seat.Faction.Includes(actor) ? actor : null;

    private static void ReturnBoxDrop(object handler, World world, PlayerSeat seat)
    {
        bool previous = bypassBoxes;
        bypassBoxes = true;
        try { boxReturnHeld!.Invoke(handler, [world, seat]); }
        finally { bypassBoxes = previous; }
    }
}

// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using Meitou.Simulation;
using Meitou.Simulation.Items;

public sealed partial class InventoryCats
{
    private const string Leather = "2292-gamedata.base";
    private const int CatboxMaterialCost = 5;
    private const string CatboxCraftCaption = "Craft Catbox (5 Leather)";
    private sealed record CraftCatboxCommand(CharacterId Crafter) : SimCommand, IPausedCommand;

    private static void QueueCatboxCraft(World world, CharacterId crafter) =>
        world.Commands.Enqueue(new CraftCatboxCommand(crafter) { Tick = world.Tick, Seat = world.Player.Seat.Id });

    private static CharacterCold? CatboxCrafter(World world, CharacterId id) =>
        world.Characters.TryResolveNext(id, out int slot) &&
        world.Characters.Cold(slot) is { IsPlayer: true, Animal: null,
            Medical: { Dead: false, Incapacitated: false }, Inventory: not null } crafter &&
        crafter.Faction == world.Player.Faction && !InventoryCommands.MainClosed(crafter) ? crafter : null;

    private static IEnumerable<(Inventory Grid, ItemInstance Item, int Index)> CatboxLeather(Inventory root)
    {
        foreach (var grid in CoinGrids(root))
        {
            if (IsBox(grid)) continue;
            for (int index = grid.Items.Count - 1; index >= 0; index--)
                if (grid.Items[index] is { Record: Leather, Quantity: > 0 } item)
                    yield return (grid, item, index);
        }
    }

    private static bool HasCatboxLeather(World world, CharacterId id)
    {
        if (CatboxCrafter(world, id)?.Inventory is not { } root) return false;
        int remaining = CatboxMaterialCost;
        try
        {
            foreach (var (_, item, _) in CatboxLeather(root))
            {
                remaining -= item.Quantity;
                if (remaining <= 0) return true;
            }
        }
        // The simulation can update a backpack while its menu is drawn. Retry on the next frame.
        catch (InvalidOperationException) { }
        catch (ArgumentOutOfRangeException) { }
        return false;
    }

    private sealed partial class Purse
    {
        private void CraftCatbox(World current, CraftCatboxCommand request)
        {
            if (request.Seat != current.Player.Seat.Id ||
                CatboxCrafter(current, request.Crafter) is not { Inventory: { } root } crafter) return;

            int remaining = CatboxMaterialCost;
            var ingredients = new List<(Inventory Grid, ItemInstance Item, int Index, int Amount)>();
            foreach (var (grid, item, index) in CatboxLeather(root))
            {
                int amount = Math.Min(item.Quantity, remaining);
                ingredients.Add((grid, item, index, amount));
                remaining -= amount;
                if (remaining == 0) break;
            }

            if (remaining > 0)
            {
                current.Post("Crafting a Catbox requires 5 Leather.");
                return;
            }
            if (factory.Create(LeatherBox) is not { Contents: not null } box) return;

            // Let fully consumed material stacks free up inventory space for the finished box.
            foreach (var (grid, item, index, amount) in ingredients)
            {
                item.Quantity -= amount;
                if (item.Quantity == 0) grid.Items.RemoveAt(index);
            }
            bool delivered = false;
            try
            {
                delivered = root.AddTo("main", box);
            }
            finally
            {
                if (!delivered)
                    for (int i = ingredients.Count - 1; i >= 0; i--)
                    {
                        var (grid, item, index, amount) = ingredients[i];
                        if (item.Quantity == 0) grid.Items.Insert(index, item);
                        item.Quantity += amount;
                    }
            }
            current.Post(delivered
                ? $"{crafter.Name} crafted a Leather Cats Box."
                : $"{crafter.Name} needs a free 2×2 space to craft a Catbox.");
        }
    }
}

// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;

public sealed partial class InventoryCats
{
    private static void InstallRobbery(ModContext context)
    {
        context.Harmony.Patch(AccessTools.Method(typeof(CarrySystem), "Take"),
            prefix: new HarmonyMethod(typeof(InventoryCats), nameof(IncludeVictimsCats)));
        context.Harmony.Patch(AccessTools.Method(typeof(FixtureRegistry), nameof(FixtureRegistry.Enslave)),
            prefix: new HarmonyMethod(typeof(InventoryCats), nameof(ConfiscateCats)));
    }

    private static void IncludeVictimsCats(CharacterCold __0, CharacterCold __1, List<ItemInstance> __2)
    {
        if (__0.IsPlayer || __0.Fighter is { IsAnimal: true } || __0.Inventory is null ||
            !__1.IsPlayer || __1.Inventory is not { } source)
            return;

        foreach (var grid in CoinGrids(source))
            foreach (var item in grid.Items)
                if (PhysicalCurrency(item) && !__2.Contains(item))
                    __2.Add(item);
    }
    private static void ConfiscateCats(World __0, CharacterCold __1, int __2, int __3)
    {
        if (!Purses.TryGetValue(__0.Player, out _) || !__1.IsPlayer || __2 < 0 ||
            __2 == __0.Player.Faction || __1.SlaveState == 1 && __1.SlaveOwner == __2 ||
            __1.Inventory is not { } source)
            return;

        var squad = __0.Squads.Find(__3);
        CharacterCold? captor = null;
        if (squad is not null && __0.Characters.TryResolveNext(squad.Leader, out int leader))
            captor = __0.Characters.Cold(leader);

        long seized = 0;
        foreach (var grid in CoinGrids(source))
            foreach (var item in grid.Items.ToArray())
            {
                if (!PhysicalCurrency(item)) continue;
                int denomination = Denomination(item.Record);
                long original = (long)item.Quantity * denomination;
                if (captor is { IsPlayer: false, Inventory: { } destination })
                    InventoryCommands.MoveInto(grid, item, 0, destination, bagFirst: false, out _, captor);
                if (grid.Items.Remove(item) && squad is not null)
                    squad.Money += (long)item.Quantity * denomination;
                seized += original;
            }
        if (seized > 0) __0.Post($"{__1.Name}'s captors seized {seized:N0} Cats.");
    }

    private static IEnumerable<Inventory> CoinGrids(Inventory root)
    {
        yield return root;
        foreach (var item in root.Items)
            if (item.Contents is { } bag)
                foreach (var grid in CoinGrids(bag)) yield return grid;
    }

    private static bool PhysicalCats(ItemInstance item) =>
        item.Record == Cats && item.ItemFunction == 0 && item.Quantity > 0;
}

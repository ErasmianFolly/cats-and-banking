// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using Meitou.Simulation;
using Meitou.Simulation.Items;

public sealed partial class InventoryCats
{
    private const string CatString = "54549-Newwworld.mod";
    private const int CatsPerString = 100, StringStackLimit = 10;
    private sealed record ConvertCats(CharacterId Owner, InventoryItemView Item) : SimCommand, IPausedCommand;
    private sealed record StringAllCats(CharacterId Owner) : SimCommand, IPausedCommand;

    private static bool CurrencyRecord(string record) => record is Cats or CatString;

    private static bool PhysicalCurrency(ItemInstance item) =>
        CurrencyRecord(item.Record) && item.ItemFunction == 0 && item.Quantity > 0;

    private static int Denomination(string record) => record == CatString ? CatsPerString : 1;

    private static ItemInstance? MakeChange(ItemFactory factory, ItemInstance source, int amount)
    {
        if (factory.Create(Cats, amount) is not { } change) return null;
        change.Mark = source.Mark;
        change.Death = source.Death;
        return change;
    }

    private static int DepositStringValue(ItemFactory factory, Inventory box, ItemInstance source, int requested,
        out ItemInstance? change)
    {
        change = null;
        int amount = (int)Math.Min((long)source.Quantity * CatsPerString, Math.Min(BoxMaxCats, requested));
        if (amount <= 0 || MakeChange(factory, source, amount) is not { } coins) return 0;
        int deposited = box.Add(coins) ? amount : amount - coins.Quantity;
        int used = (deposited + CatsPerString - 1) / CatsPerString;
        source.Quantity -= used;
        int remainder = used * CatsPerString - deposited;
        if (remainder > 0) change = coins.WithQuantity(remainder);
        return deposited;
    }

    private static void DeliverLooseCats(World world, int slot, Inventory? inventory, ItemInstance coins)
    {
        if (inventory is not null)
        {
            bool previous = bypassBoxes;
            bypassBoxes = true;
            try
            {
                if (inventory.Add(coins, InventoryCommands.MainClosed(world.Characters.Cold(slot)))) return;
            }
            finally { bypassBoxes = previous; }
            foreach (var box in BoxesIn(inventory))
                if (box.Contents!.Add(coins)) return;
        }
        int dropped = coins.Quantity;
        var at = slot >= 0 ? world.Characters.Next[slot].Position : default;
        world.GroundItems.Drop(coins, at, 0);
        world.Post($"{dropped:N0} Cats dropped at your feet. Your inventory has no room for them.");
    }

    private sealed partial class Purse
    {
        private void ConvertCatStack(World current, ConvertCats request)
        {
            var seat = current.Player.Seat;
            if (request.Seat != seat.Id || !current.Characters.TryResolveNext(request.Owner, out int slot) ||
                current.Characters.Cold(slot) is not { IsPlayer: true, Medical.Dead: not true, Inventory: { } inventory } actor ||
                !seat.Faction.Includes(actor) || FindCarriedCurrency(inventory, request.Item) is not { } source)
                return;

            var (grid, item) = source;
            if (item.Record == CatString)
            {
                if (MakeChange(factory, item, CatsPerString) is not { } coins) return;
                if (--item.Quantity == 0) grid.Items.Remove(item);
                DeliverLooseCats(current, slot, inventory, coins);
                return;
            }

            if (item.Quantity != CatsPerString || factory.Create(CatString, 1) is not { } tied) return;
            tied.Mark = item.Mark;
            tied.Death = item.Death;
            int index = grid.Items.IndexOf(item);
            grid.Items.RemoveAt(index);
            if (inventory.Add(tied, InventoryCommands.MainClosed(actor))) return;
            grid.Items.Insert(index, item);
            current.Post("Leave two adjacent inventory squares or room in an existing String of Cats stack.");
        }

        private void BundleLooseCats(World current, StringAllCats request)
        {
            var seat = current.Player.Seat;
            if (request.Seat != seat.Id || !current.Characters.TryResolveNext(request.Owner, out int slot) ||
                current.Characters.Cold(slot) is not { IsPlayer: true, Medical.Dead: not true, Inventory: { } inventory } actor ||
                !seat.Faction.Includes(actor)) return;

            var groups = CoinGrids(inventory).Where(grid => !IsBox(grid))
                .SelectMany(grid => grid.Items.Where(PhysicalCats).Select(coins => (Grid: grid, Coins: coins)))
                .GroupBy(source => (source.Coins.Mark, source.Coins.Death, source.Coins.MaterialId, source.Coins.CompanyId, source.Coins.Tags))
                .ToArray();
            long possible = 0, bundled = 0;
            foreach (var group in groups)
            {
                var sources = group.OrderBy(source => source.Coins.Quantity).ToArray();
                int count = (int)Math.Min(int.MaxValue, sources.Sum(source => (long)source.Coins.Quantity) / CatsPerString);
                if (count == 0) continue;
                possible += count;
                bundled += BundleStacks(inventory, InventoryCommands.MainClosed(actor), sources, count);
            }
            if (possible == 0) current.Post("At least 100 loose Cats of the same kind are needed to make a string.");
            else if (bundled == 0) current.Post("Leave two adjacent inventory squares or room in an existing String of Cats stack.");
            else if (bundled < possible) current.Post($"Strung {bundled * CatsPerString:N0} Cats together. Inventory space limited the rest.");
            else current.Post($"Strung {bundled * CatsPerString:N0} Cats together.");
        }

        private int BundleStacks(Inventory inventory, bool mainClosed, (Inventory Grid, ItemInstance Coins)[] sources, int count)
        {
            var destinations = new[] { inventory, inventory.Backpack?.Contents }.OfType<Inventory>().ToArray();
            var previousStrings = destinations.SelectMany(grid => grid.Items).Where(item => item.Record == CatString)
                .ToDictionary(item => item, item => item.Quantity);
            while (count > 0)
            {
                if (factory.Create(CatString, count) is not { } tied) return 0;
                tied.Mark = sources[0].Coins.Mark;
                tied.Death = sources[0].Coins.Death;
                var debits = new List<(Inventory Grid, ItemInstance Coins, int Index, int Amount)>();
                long remaining = (long)count * CatsPerString;
                bool delivered = false;
                try
                {
                    // Remove the coins first so the strings can use slots the batch frees.
                    foreach (var (grid, coins) in sources)
                    {
                        int take = (int)Math.Min(remaining, coins.Quantity);
                        int index = grid.Items.IndexOf(coins);
                        debits.Add((grid, coins, index, take));
                        coins.Quantity -= take;
                        if (coins.Quantity == 0) grid.Items.RemoveAt(index);
                        remaining -= take;
                        if (remaining == 0) break;
                    }
                    delivered = inventory.Add(tied, mainClosed);
                    if (delivered) return count;
                }
                finally
                {
                    if (!delivered)
                    {
                        foreach (var grid in destinations)
                            grid.Items.RemoveAll(item => item.Record == CatString && !previousStrings.ContainsKey(item));
                        foreach (var (item, quantity) in previousStrings) item.Quantity = quantity;
                        for (int i = debits.Count - 1; i >= 0; i--)
                        {
                            var (grid, coins, index, take) = debits[i];
                            if (coins.Quantity == 0) grid.Items.Insert(index, coins);
                            coins.Quantity += take;
                        }
                    }
                }
                count = Math.Min(count - 1, count - tied.Quantity);
            }
            return 0;
        }

        private void Spend(Inventory inventory, int slot, ref long amount)
        {
            foreach (var grid in CoinGrids(inventory))
            {
                if (IsBox(grid)) PackBox(grid);
                for (int i = grid.Items.Count - 1; i >= 0 && amount > 0; i--)
                {
                    var coins = grid.Items[i];
                    if (!PhysicalCats(coins)) continue;
                    int used = (int)Math.Min(amount, coins.Quantity);
                    amount -= used;
                    coins.Quantity -= used;
                    if (coins.Quantity == 0) grid.Items.RemoveAt(i);
                }
                if (amount == 0) return;
            }

            foreach (var grid in CoinGrids(inventory))
            {
                for (int i = grid.Items.Count - 1; i >= 0 && amount > 0; i--)
                {
                    var tied = grid.Items[i];
                    if (tied.Record != CatString || !PhysicalCurrency(tied)) continue;
                    int used = (int)Math.Min(tied.Quantity, 1 + (amount - 1) / CatsPerString);
                    long value = (long)used * CatsPerString;
                    int remainder = (int)Math.Max(0, value - amount);
                    ItemInstance? change = remainder > 0 ? MakeChange(factory, tied, remainder) : null;
                    if (remainder > 0 && change is null) return;
                    tied.Quantity -= used;
                    amount = Math.Max(0, amount - value);
                    if (tied.Quantity == 0) grid.Items.RemoveAt(i);
                    if (change is not null && world is { } current) DeliverLooseCats(current, slot, inventory, change);
                }
                if (amount == 0) return;
            }
        }
    }
}

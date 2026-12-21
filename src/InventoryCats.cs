// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using Meitou.Data.Save;
using Meitou.Simulation.Saving;
using Meitou.Data.Ui;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;
using Meitou.Simulation.Trading;

public sealed partial class InventoryCats : IMod
{
    private const string Cats = "54546-Newwworld.mod";
    private static readonly ConditionalWeakTable<PlayerState, Purse> Purses = new();
    private static readonly ConditionalWeakTable<PlayerFaction, Purse> FactionPurses = new();

    [ThreadStatic] private static (PlayerState Player, int Slot)? saleRecipient;

    public void Initialize(ModContext context)
    {
        var cells = AccessTools.TypeByName("Meitou.Game.Ui.ItemCells");
        context.Harmony.Patch(AccessTools.Method(cells, "AddItemCell"),
            postfix: new HarmonyMethod(typeof(InventoryCats), nameof(ShortenStack)));
        InstallSplit(context);
        InstallCatStackDrag(context);
        InstallCatsChrome(context);
        InstallCatboxNotice(context);
        InstallBoxes(context);
        InstallRobbery(context);
        InstallBank(context);
        InstallCollectors(context);
        InstallPayments(context);
        context.Harmony.Patch(AccessTools.Method(typeof(World), nameof(World.Post), [typeof(string)]),
            prefix: new HarmonyMethod(typeof(InventoryCats), nameof(ReplaceAffordabilityMessage)));
        context.Harmony.Patch(AccessTools.Method(typeof(World), nameof(World.Post), [typeof(PlayerFaction), typeof(string)]),
            prefix: new HarmonyMethod(typeof(InventoryCats), nameof(ReplaceFactionAffordabilityMessage)));
        context.Harmony.Patch(AccessTools.Method(typeof(SaveCapture), "WriteCamera"),
            postfix: new HarmonyMethod(typeof(InventoryCats), nameof(SaveCollectiveBalance)));
        context.AddSystem("InventoryCats", _ => new Purse(context.Population.Items), SystemAnchor.End);
        context.Harmony.Patch(AccessTools.PropertyGetter(typeof(PlayerState), nameof(PlayerState.Money)),
            prefix: new HarmonyMethod(typeof(InventoryCats), nameof(ReadMoney)));
        context.Harmony.Patch(AccessTools.PropertySetter(typeof(PlayerState), nameof(PlayerState.Money)),
            prefix: new HarmonyMethod(typeof(InventoryCats), nameof(WriteMoney)));
    }

    private static bool BeginShopSale(World __0, SellItem __1, CharacterId ____customer,
        out (PlayerState Player, int Slot)? __state)
    {
        __state = saleRecipient;
        if (!Purses.TryGetValue(__0.Player, out _)) return true;
        if (CurrencyRecord(__1.Item.Record))
        {
            __0.Post("Cats are currency and cannot be sold.");
            return false;
        }

        if (__0.Characters.TryResolveNext(____customer, out int slot))
            saleRecipient = (__0.Player, slot);
        return true;
    }

    private static IEnumerable<CodeInstruction> RouteShopPayment(IEnumerable<CodeInstruction> instructions) =>
        instructions.MethodReplacer(
            AccessTools.PropertyGetter(typeof(PlayerState), nameof(PlayerState.Money)),
            AccessTools.Method(typeof(InventoryCats), nameof(ReadShopMoney)))
        .MethodReplacer(
            AccessTools.PropertySetter(typeof(PlayerState), nameof(PlayerState.Money)),
            AccessTools.Method(typeof(InventoryCats), nameof(WriteShopMoney)))
        .MethodReplacer(
            AccessTools.PropertyGetter(typeof(PlayerFaction), nameof(PlayerFaction.Money)),
            AccessTools.Method(typeof(InventoryCats), nameof(ReadFactionMoney)))
        .MethodReplacer(
            AccessTools.PropertySetter(typeof(PlayerFaction), nameof(PlayerFaction.Money)),
            AccessTools.Method(typeof(InventoryCats), nameof(WriteFactionMoney)));

    private static long ReadFactionMoney(PlayerFaction faction) =>
        FactionPurses.TryGetValue(faction, out var purse) ? purse.ReadTransaction() : faction.Money;

    private static void WriteFactionMoney(PlayerFaction faction, long amount)
    {
        if (FactionPurses.TryGetValue(faction, out var purse)) purse.Set(amount);
        else faction.Money = amount;
    }

    private static long ReadShopMoney(PlayerState player) =>
        Purses.TryGetValue(player, out var purse) ? purse.ReadTransaction() : player.Money;

    private static void WriteShopMoney(PlayerState player, long amount)
    {
        if (Purses.TryGetValue(player, out var purse)) purse.Set(amount);
        else player.Money = amount;
    }

    private static void EndShopSale((PlayerState Player, int Slot)? __state) => saleRecipient = __state;

    private static void ReplaceAffordabilityMessage(World __instance, ref string __0)
    {
        if (__0 == "You can't afford that." && Purses.TryGetValue(__instance.Player, out _))
            __0 = "Selected character does not have the funds";
    }

    private static void ReplaceFactionAffordabilityMessage(PlayerFaction __0, ref string __1)
    {
        if (__1 == "You can't afford that." && FactionPurses.TryGetValue(__0, out _))
            __1 = "Selected character does not have the funds";
    }

    private static void ShortenStack(List<UiControl> __0, string __1, string __3, int __6)
    {
        if (__3 != Cats || __6 < 2 || __0.Count == 0) return;
        var cell = __0[^1];
        string exact = __6.ToString(CultureInfo.InvariantCulture);
        if (cell.Name != __1 || !cell.Caption.EndsWith(exact, StringComparison.Ordinal)) return;
        string count = __6 < 1000 ? exact :
            Math.Round(__6 / 1000m, 1, MidpointRounding.AwayFromZero)
                .ToString("0.#", CultureInfo.InvariantCulture) + "K";
        string caption = cell.Caption[..^exact.Length] + count;
        // Faithful UI uses the resource's fixed font size unless a pixel size is supplied.
        float available = Math.Max(1f, cell.Bounds.Width - (count.Length >= 4 ? 8f : 4f));
        int normalPixels = Math.Max(8, (int)MathF.Round(16f * (cell.TextScale ?? 1f)));
        int fitPixels = (int)MathF.Floor(available / ((count.Length >= 4 ? .88f : .75f) * caption.Length));
        var properties = new Dictionary<string, string>(cell.Properties)
        {
            [FitCaption] = "true",
            ["WordWrap"] = "false",
            ["FontPixels"] = Math.Clamp(fitPixels, 8, normalPixels).ToString(CultureInfo.InvariantCulture)
        };
        __0[^1] = cell with { Caption = caption, Properties = properties };
    }
    private static void SaveCollectiveBalance(SaveGame __0, World __1)
    {
        if (Purses.TryGetValue(__1.Player, out var purse))
            __0.Camera.PlayerMoney = (int)Math.Min(int.MaxValue, purse.Total());
    }

    private static bool ReadMoney(PlayerState __instance, ref long __result)
    {
        if (!Purses.TryGetValue(__instance, out var purse)) return true;
        __result = purse.Read();
        return false;
    }

    private static bool WriteMoney(PlayerState __instance, long __0)
    {
        if (!Purses.TryGetValue(__instance, out var purse)) return true;
        purse.Set(__0);
        return false;
    }

    private sealed partial class Purse(ItemFactory factory) : IPausedCommandHandler
    {
        internal ItemInstance? MigrationBox() => factory.Create(LeatherBox);
        private World? world;
        private int tickThread;
        private long balance, collective;
        private long nextCollectiveRefresh;
        private bool migratedStacks;
        private string collectiveCaption = "c.0";
        public long Collective => Interlocked.Read(ref collective);
        public string CollectiveCaption => Volatile.Read(ref collectiveCaption);

        public void Inputs(World current, IReadOnlyList<SimCommand> commands)
        {
            Volatile.Write(ref tickThread, Environment.CurrentManagedThreadId);
            foreach (var command in commands)
            {
                if (command is CatsSplit split) SplitRequests.GetOrCreateValue(current).Enqueue(split.Request);
                else if (command is CatsBank bank) BankRequests.Enqueue(bank.Request);
                else if (command is BoxCommand box) ApplyBox(current, box, factory);
                else if (command is BoxSendCommand send) SendFromBox(current, send);
                else if (command is CraftCatboxCommand craft) CraftCatbox(current, craft);
                else if (command is ConvertCats conversion) ConvertCatStack(current, conversion);
                else if (command is StringAllCats bundle) BundleLooseCats(current, bundle);
            }
            ApplySplits(current);
            if (world is null)
            {
                if (!Owners(current).Any() || factory.Create(Cats) is not { ItemFunction: 0 }) return;
                long legacy = current.Player.Money;
                world = current;
                Purses.Add(current.Player, this);
                FactionPurses.Add(current.Player.Seat.Faction, this);
                if (Total() == 0 && legacy > 0) Deposit(legacy);
            }
            int guildRate = TickBank(current);
            if (!migratedStacks) { RestackCats(current); migratedStacks = true; }
            foreach (var reply in commands.OfType<CollectorReply>()) ReplyToCollectors(current, reply);
            CatsAndBanking.BankingApi.Publish(current, savings, loan, loanDue, defaulted, guildRate, interestDue);
            if (commands.Count > 0) nextCollectiveRefresh = 0;
            Publish();
            RefreshBox(current);
        }

        public void SlowWorld(World current)
        {
            if (world is null) return;
            Publish();
            Volatile.Write(ref tickThread, 0);
        }

        private int? SaleSlot => saleRecipient is { } sale && ReferenceEquals(sale.Player, world?.Player)
            ? sale.Slot : null;

        public long Read() => SaleSlot is int slot ? Count(world!.Characters.Cold(slot)?.Inventory)
            : Volatile.Read(ref tickThread) == Environment.CurrentManagedThreadId
                ? Count(SelectedInventory()) : Interlocked.Read(ref balance);

        // Native transactions run at a simulation boundary, including the paused command path.
        // Never combine a previously selected character's cached read with the new payer's write.
        public long ReadTransaction() => Count(SaleSlot is int slot
            ? world!.Characters.Cold(slot)?.Inventory : SelectedInventory());

        public void Set(long target)
        {
            if (world is null) return;
            int? seller = SaleSlot ?? SelectedSlot();
            var payer = seller is int slot ? world.Characters.Cold(slot)?.Inventory : null;
            long delta = Math.Max(0, target) - Count(payer);
            if (delta > 0) Deposit(delta, seller);
            else if (delta < 0 && payer is not null)
            {
                long amount = -delta;
                Spend(payer, seller ?? -1, ref amount);
            }
            nextCollectiveRefresh = 0;
            Publish();
        }

        private void Publish()
        {
            if (world is null) return;
            var now = Environment.TickCount64;
            if (now >= nextCollectiveRefresh)
            {
                long total = Total();
                Interlocked.Exchange(ref collective, total);
                Volatile.Write(ref collectiveCaption, "c." + total.ToString("N0", CultureInfo.InvariantCulture));
                nextCollectiveRefresh = now + 250;
            }
            long available = Count(SelectedInventory());
            Interlocked.Exchange(ref balance, available);
            world.Player.Seat.Faction.Money = available;
        }

        private int? SelectedSlot()
        {
            if (world is not { } current) return null;
            foreach (var id in current.Player.Selection)
                if (current.Characters.TryResolveNext(id, out int slot) &&
                    current.Characters.Cold(slot) is { IsPlayer: true, Medical.Dead: not true, Inventory: not null })
                    return slot;
            return null;
        }

        private Inventory? SelectedInventory() =>
            SelectedSlot() is int slot ? world!.Characters.Cold(slot)?.Inventory : null;

        private static long Count(Inventory? inventory)
        {
            if (inventory is null) return 0;
            long total = 0;
            foreach (var item in inventory.Items)
            {
                if (PhysicalCurrency(item)) total += (long)item.Quantity * Denomination(item.Record);
                if (item.Contents is { } contents) total += Count(contents);
            }
            return total;
        }

        public long Total() => world is null ? 0 : Owners(world).Sum(owner => Count(owner.Inventory));
        internal static IEnumerable<(int Slot, Inventory Inventory)> Owners(World current)
        {
            var table = current.Characters;
            for (int slot = 0; slot < table.HighWater; slot++)
                if (table.Next[slot].Alive &&
                    table.Cold(slot) is { IsPlayer: true, Medical.Dead: not true, Inventory: { } inventory })
                    yield return (slot, inventory);
        }

        private void Deposit(long amount, int? seller = null)
        {
            if (world is not { } current) return;
            seller ??= SelectedSlot();
            var recipient = seller is int slot
                ? (Slot: slot, Inventory: current.Characters.Cold(slot)?.Inventory)
                : Owners(current).FirstOrDefault();

            while (amount > 0)
            {
                int quantity = (int)Math.Min(amount, int.MaxValue);
                if (factory.Create(Cats, quantity) is not { } coins)
                    throw new InvalidOperationException("Cats inventory item is unavailable.");
                int dropSlot = seller ?? (recipient.Inventory is not null ? recipient.Slot : -1);
                DeliverLooseCats(current, dropSlot, recipient.Inventory, coins);
                amount -= quantity;
            }
        }
    }
}

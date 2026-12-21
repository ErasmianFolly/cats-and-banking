// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Collections.Concurrent;
using System.IO;
using System.Numerics;
using System.Threading;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

public sealed partial class InventoryCats
{
    private const string BankSquad = "56132-rebirth.mod";
    private const string DebtRaid = "10-Cats in Inventory.mod";
    private const double Week = 168;
    private static int uc, tradersGuild;

    private enum BankAction { Status, Deposit, Withdraw, Borrow, Repay }
    private readonly record struct BankRequest(CharacterId Banker, CharacterId Customer, BankAction Action, object Player, int Amount = 0);

    private static void InstallBank(ModContext context)
    {
        uc = context.Population.FactionIndex("defaultEmpireFactionSID");
        tradersGuild = context.Population.FactionIndex("1088-gamedata.base");
        var menu = AccessTools.TypeByName("Meitou.Game.Ui.ContextMenuWindow");
        context.Harmony.Patch(AccessTools.Method(menu, "Verbs", [typeof(CharacterSnapshot)]),
            postfix: new HarmonyMethod(typeof(InventoryCats), nameof(BankVerbs)));
    }

    private static void BankVerbs(object __instance, CharacterSnapshot __0, List<(string Caption, Action Give)> __result)
    {
        var player = AccessTools.Field(__instance.GetType(), "<player>P")?.GetValue(__instance);
        if (player is null || __0.Body is { Dead: true } or { Unconscious: true } or { Coma: true } || WorldOf(player) is not { } world ||
            world.Squads.Find(__0.SquadId)?.TemplateId != BankSquad ||
            !Purses.TryGetValue(world.Player, out var purse) ||
            AccessTools.Method(player.GetType(), "SelectedIds")?.Invoke(player, null)
                is not IReadOnlyList<CharacterId> { Count: > 0 } selected) return;

        var banker = __0.Id;
        var customer = selected[0];
        if (!world.Characters.TryResolveNext(customer, out int slot) ||
            Vector3.DistanceSquared(world.Characters.Previous[slot].Position, __0.Position) > 65f * 65f)
            return;

        Add("Bank account", BankAction.Status);
        Add("Deposit carried Cats", BankAction.Deposit);
        Add("Withdraw savings", BankAction.Withdraw);
        Add("Take a seven-day loan", BankAction.Borrow);
        Add("Repay loan", BankAction.Repay);

        void Add(string caption, BankAction action) =>
            __result.Add((caption, () => QueueBank(world, new(banker, customer, action, player))));
    }

    private sealed partial class Purse : IModSaveData
    {
        public readonly ConcurrentQueue<BankRequest> BankRequests = new();
        private decimal savings;
        private double interestDue, loanDue, nextRaidAttempt;
        private int loan;
        private bool defaulted, raidQueued;
        private string borrowerRecord = "", borrowerName = "";

        private int TickBank(World current)
        {
            if (tradersGuild < 0 || current.Systems.OfType<CrimeSystem>().FirstOrDefault() is not { } crime ||
                !crime.Relations.Contains(tradersGuild) || !crime.Relations.Contains(current.Player.Faction)) return -1;
            double now = current.GameHours;
            int GuildRate() => (int)(Math.Clamp(crime.Relations.Get(current.Player.Faction, tradersGuild), 0f, 100f) / 20);
            int percent = GuildRate();
            // Savings settle a due loan before applying penalties or scheduling collectors.
            if (loan > 0 && (defaulted || now >= loanDue)) CollectOverdueSavings(current, due: true);
            if (loan > 0 && !defaulted && now >= loanDue)
            {
                var owners = Owners(current).Select(owner => current.Characters.Cold(owner.Slot)).ToArray();
                var debtor = owners.FirstOrDefault(c => c?.RecordId == borrowerRecord && c.Name == borrowerName) ??
                    owners.FirstOrDefault();
                if (debtor is not null)
                {
                    var bounty = (debtor.Bounties ??= new BountyLedger()).Get(tradersGuild, "Traders Guild");
                    bounty.Amount = (int)Math.Min(int.MaxValue, (long)(bounty.Claimed ? 0 : bounty.Amount) + Math.Max(10000, loan));
                    bounty.Claimed = false;
                    bounty.RaisedTick = current.Tick;
                    PlayerRelations.Add(current, crime.Relations, current.Player.Faction, tradersGuild, -20, new RelationCause(RelationCauseType.Trade));
                    defaulted = true;
                    SupplyLinesBank.Report(current.Systems, 0, overdue: loan);
                    current.Post("Bank loan overdue. The Traders Guild put a bounty on the borrower.");
                }
            }

            if (loan > 0 && defaulted && !raidQueued && now >= nextRaidAttempt)
            {
                nextRaidAttempt = now + 1;
                TryQueueDebtRaid(current);
            }

            if (defaulted)
            {
                CollectOverdueSavings(current);
                if (defaulted) percent = 0;
            }

            if (savings > 0 && interestDue > 0 && now >= interestDue)
            {
                long weeks = 1 + (long)((now - interestDue) / Week);
                for (long i = 0; i < weeks && percent > 0 && savings < int.MaxValue; i++)
                    savings = Math.Min(int.MaxValue, savings * (1m + percent / 100m));
                interestDue += weeks * Week;
            }

            while (BankRequests.TryDequeue(out var request))
            {
                if (!current.Characters.TryResolveNext(request.Banker, out int bankSlot) ||
                    current.Characters.Cold(bankSlot) is not { Medical.Incapacitated: not true } banker ||
                    current.Squads.Find(banker.SquadId)?.TemplateId != BankSquad ||
                    !current.Characters.TryResolveNext(request.Customer, out int slot) ||
                    current.Characters.Cold(slot) is not { IsPlayer: true, Medical.Incapacitated: not true, Inventory: { } inventory } customer ||
                    Vector3.DistanceSquared(current.Characters.Next[slot].Position, current.Characters.Next[bankSlot].Position) > 65f * 65f)
                    continue;
                long carried = Count(inventory);

                int limit = 0;
                if (request.Action == BankAction.Borrow)
                {
                    if (defaulted || loan > 0)
                    {
                        current.Post(defaulted ? "Repay your overdue loan before borrowing again."
                            : "Repay your outstanding loan first.");
                        continue;
                    }
                    limit = (int)(Math.Clamp(crime.Relations.Get(current.Player.Faction, tradersGuild), 0f, 100f) * 500);
                    limit = SupplyLinesBank.Credit(current.Systems, limit);
                    if (limit == 0)
                    {
                        current.Post("The bank requires positive Traders Guild relations to lend.");
                        continue;
                    }
                }

                if (request.Amount == 0 && request.Action is BankAction.Deposit or BankAction.Withdraw or BankAction.Borrow)
                {
                    string verb = request.Action.ToString();
                    int maximum = request.Action switch
                    {
                        BankAction.Deposit => (int)Math.Min(carried, (long)decimal.Floor(int.MaxValue - savings)),
                        BankAction.Withdraw => (int)decimal.Floor(savings),
                        _ => limit
                    };
                    if (maximum <= 0)
                    {
                        current.Post(request.Action == BankAction.Deposit ? "No Cats available to deposit." : "No savings available to withdraw.");
                        continue;
                    }
                    Menus.Remove(request.Player);
                    Menus.Add(request.Player, new SplitMenu
                    {
                        Slider = true, Centered = true, Position = new Vector2(24, 100),
                        Amount = 1, Maximum = maximum, Verb = verb,
                        Accept = amount => QueueBank(current, request with { Amount = amount })
                    });
                    continue;
                }

                switch (request.Action)
                {
                    case BankAction.Status:
                        string debt = loan == 0 ? "No outstanding loan." : defaulted ? $"{loan:N0} Cats overdue." :
                            $"{loan:N0} Cats due in {Math.Max(0, loanDue - now):0.#} hours.";
                        current.Post($"Bank balance: {decimal.Floor(savings):N0} Cats. Weekly interest: {percent}%. {debt}");
                        break;
                    case BankAction.Deposit:
                        long deposit = Math.Min(request.Amount, Math.Min(carried, (long)decimal.Floor(int.MaxValue - savings)));
                        if (deposit == 0) { current.Post("No Cats could be deposited."); break; }
                        if (savings == 0) interestDue = now + Week;
                        long remove = deposit;
                        Spend(inventory, slot, ref remove);
                        savings += deposit - remove;
                        SupplyLinesBank.Report(current.Systems, deposit - remove);
                        CollectOverdueSavings(current);
                        current.Post($"Deposited {deposit - remove:N0} Cats.");
                        break;
                    case BankAction.Withdraw:
                        long withdrawal = GiveBankCash(current, slot, inventory, Math.Min(request.Amount, (int)decimal.Floor(savings)));
                        savings -= withdrawal;
                        SupplyLinesBank.Report(current.Systems, -withdrawal);
                        if (savings < 1) { savings = 0; interestDue = 0; }
                        current.Post(withdrawal > 0 ? $"Withdrew {withdrawal:N0} Cats." :
                            "No Cats could be withdrawn. Check your balance.");
                        break;
                    case BankAction.Borrow:
                        loan = GiveBankCash(current, slot, inventory, Math.Min(request.Amount, limit));
                        if (loan == 0) { current.Post("The bank could not issue that loan."); break; }
                        loanDue = now + Week;
                        defaulted = false;
                        raidQueued = false;
                        nextRaidAttempt = 0;
                        borrowerRecord = customer.RecordId;
                        borrowerName = customer.Name;
                        SupplyLinesBank.Report(current.Systems, -loan);
                        current.Post($"Borrowed {loan:N0} Cats. Repayment is due in seven days.");
                        break;
                    case BankAction.Repay:
                        if (loan == 0) { current.Post("There is no outstanding bank loan."); break; }
                        long payment = Math.Min(loan, carried);
                        long remaining = payment;
                        Spend(inventory, slot, ref remaining);
                        loan -= (int)(payment - remaining);
                        SupplyLinesBank.Report(current.Systems, payment - remaining);
                        if (loan == 0 && defaulted)
                        {
                            defaulted = false;
                            interestDue = savings > 0 ? now + Week : 0;
                        }
                        if (loan == 0) CancelPendingDebtRaid(current);
                        current.Post(payment == 0 ? "Selected character does not have the funds" :
                            $"Repaid {payment - remaining:N0} Cats. Remaining debt: {loan:N0} Cats.");
                        break;
                }
            }
            // Default can change relations during this tick. Collectors may still clear the debt.
            return GuildRate();
        }

        private void CollectOverdueSavings(World current, bool due = false)
        {
            if (!defaulted && !due) return;
            bool wasDefaulted = defaulted;
            if (wasDefaulted) interestDue = 0;
            int payment = (int)Math.Min(loan, decimal.Floor(savings));
            savings -= payment;
            loan -= payment;
            if (payment > 0)
                current.Post($"The bank took {payment:N0} Cats from savings. Remaining debt: {loan:N0} Cats.");
            if (loan != 0) return;
            defaulted = false;
            if (savings > 0 && (wasDefaulted || interestDue <= 0)) interestDue = current.GameHours + Week;
            CancelPendingDebtRaid(current);
        }

        private static void CancelPendingDebtRaid(World current)
        {
            if (current.Systems.OfType<PopulationSystem>().FirstOrDefault() is { } population)
                foreach (var war in population.Wars)
                    war.Requests.RemoveAll(r => r.CampaignId == DebtRaid && r.Enemy == current.Player.Faction);
        }

        private void TryQueueDebtRaid(World current)
        {
            if (current.Systems.OfType<PopulationSystem>().FirstOrDefault() is not { } population ||
                population.CampaignOf(DebtRaid) is null ||
                population.Wars.FirstOrDefault(manager => manager.Faction == uc) is not { } war)
                return;

            var owners = Owners(current).ToArray();
            if (owners.Length == 0) return;
            int anchor = owners[0].Slot;
            foreach (var owner in owners)
                if (current.Characters.Cold(owner.Slot) is { } debtor &&
                    debtor.RecordId == borrowerRecord && debtor.Name == borrowerName)
                {
                    anchor = owner.Slot;
                    break;
                }
            var position = current.Characters.Next[anchor].Position;
            var town = current.Buildings.Towns.Where(t => t.Owner == current.Player.Faction)
                .OrderBy(t => Vector3.DistanceSquared(t.Position, position)).FirstOrDefault();
            if (town is null) return;
            var target = CampaignTown.OfPlayer(town.Number);
            if (!war.Requests.Any(r => r.CampaignId == DebtRaid && r.Target == target) &&
                !war.Actives.Any(r => r.CampaignId == DebtRaid && r.Target == target))
            {
                war.Know(DebtRaid);
                war.Requests.Add(new CampaignRequest
                {
                    CampaignId = DebtRaid, Enemy = current.Player.Faction, Target = target,
                    Home = CampaignTown.None, Due = current.GameHours + 6
                });
                current.Post("The Traders Guild sold your debt to the United Cities. Their enforcers are on their way to your settlement.");
            }
            raidQueued = true;
        }

        private int GiveBankCash(World current, int slot, Meitou.Simulation.Items.Inventory inventory, int amount)
        {
            if (amount <= 0 || factory.Create(Cats, amount) is not { } coins) return 0;
            DeliverLooseCats(current, slot, inventory, coins);
            return amount;
        }

        public void Write(Stream stream)
        {
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
            writer.Write(3);
            writer.Write(savings);
            writer.Write(interestDue);
            writer.Write(loan);
            writer.Write(loanDue);
            writer.Write(defaulted);
            writer.Write(borrowerRecord);
            writer.Write(borrowerName);
            writer.Write(raidQueued);
            WriteDemands(writer);
            // Optional trailer keeps existing bank saves readable by older builds.
            int notice = Volatile.Read(ref catboxNotice);
            if (notice != 0) writer.Write((byte)notice);
        }

        public void Read(Stream stream)
        {
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
            int version = reader.ReadInt32();
            if (version is not (1 or 2 or 3)) return;
            savings = reader.ReadDecimal();
            interestDue = reader.ReadDouble();
            loan = reader.ReadInt32();
            loanDue = reader.ReadDouble();
            defaulted = reader.ReadBoolean();
            borrowerRecord = reader.ReadString();
            borrowerName = reader.ReadString();
            raidQueued = version >= 2 && reader.ReadBoolean();
            ReadDemands(reader, version);
            int notice = version == 3 ? reader.BaseStream.ReadByte() : -1;
            Volatile.Write(ref catboxNotice, notice is NoticePending or NoticeAcknowledged ? notice : 0);
        }
    }
}

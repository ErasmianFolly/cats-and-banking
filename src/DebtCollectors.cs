// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.IO;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;
using Meitou.Simulation.Factions;

public sealed partial class InventoryCats
{
    private sealed record CollectorReply(int Faction, int Campaign, CharacterId Collector, CharacterId Customer, bool Pay)
        : SimCommand, IPausedCommand;
    private sealed record DebtDemand(double Deadline);
    private static MethodInfo campaignCentre = null!, campaignRadius = null!;

    private static void InstallCollectors(ModContext context)
    {
        campaignCentre = AccessTools.Method(typeof(PopulationSystem), "CentreOf");
        campaignRadius = AccessTools.Method(typeof(PopulationSystem), "RadiusOf");
        context.Harmony.Patch(AccessTools.Method(typeof(PopulationSystem), "UpdateArrival"),
            prefix: new HarmonyMethod(typeof(InventoryCats), nameof(CollectorArrival)));
        context.Harmony.Patch(AccessTools.Method(AccessTools.TypeByName("Meitou.Game.Ui.ContextMenuWindow"), "Verbs", [typeof(CharacterSnapshot)]),
            postfix: new HarmonyMethod(typeof(InventoryCats), nameof(CollectorVerbs)));
    }

    private static bool CollectorArrival(PopulationSystem __instance, World __0, CampaignInstance __3, Platoon __4, double __5)
    {
        if (__3.CampaignId != DebtRaid || !Purses.TryGetValue(__0.Player, out var purse)) return true;
        if (purse.OutstandingDebt <= 0 || !purse.DebtInDefault) { Retreat(__0, __3); return false; }
        float radius = .8f * (float)campaignRadius.Invoke(__instance, [__0, __3.Target])!;
        var centre = (Vector2)campaignCentre.Invoke(__instance, [__0, __3.Target])!;
        if (Vector2.DistanceSquared(__4.Position, centre) >= radius * radius) return true;
        purse.DemandDebt(__0, __3, __5);
        return false;
    }

    private static void Retreat(World world, CampaignInstance raid)
    {
        raid.Phase = 2;
        raid.PhaseStart = world.GameHours;
        raid.FightStart = -1;
    }

    private static CampaignInstance? CollectorRaid(World world, int squad) =>
        world.Platoons.All.FirstOrDefault(p => p.SquadId == squad && p.Campaign?.CampaignId == DebtRaid)?.Campaign;

    private static void CollectorVerbs(object __instance, CharacterSnapshot __0, List<(string Caption, Action Give)> __result)
    {
        var ui = AccessTools.Field(__instance.GetType(), "<player>P")?.GetValue(__instance);
        if (ui is null || __0.Body is { Dead: true } or { Unconscious: true } || WorldOf(ui) is not { } world ||
            !Purses.TryGetValue(world.Player, out var purse) || CollectorRaid(world, __0.SquadId) is not { Phase: 0 } raid ||
            !purse.HasDemand(raid) || purse.OutstandingDebt <= 0 ||
            AccessTools.Method(ui.GetType(), "SelectedIds")?.Invoke(ui, null) is not IReadOnlyList<CharacterId> { Count: > 0 } selected)
            return;
        var payer = selected[0];
        if (!world.Characters.TryResolveNext(payer, out int slot) ||
            Vector3.DistanceSquared(world.Characters.Next[slot].Position, __0.Position) > 65 * 65) return;
        __result.Add(($"Pay bank debt ({purse.OutstandingDebt:N0} Cats)", () => Reply(true)));
        __result.Add(("Refuse to pay bank debt", () => Reply(false)));
        void Reply(bool pay) => world.Commands.Enqueue(new CollectorReply(raid.Faction, raid.Id, __0.Id, payer, pay) { Tick = world.Tick });
    }

    private sealed partial class Purse
    {
        private readonly Dictionary<(int Faction, int Id), DebtDemand> demands = new();
        public int OutstandingDebt => loan;
        public bool DebtInDefault => defaulted;
        public bool HasDemand(CampaignInstance raid) => demands.ContainsKey((raid.Faction, raid.Id));

        public void DemandDebt(World current, CampaignInstance raid, double now)
        {
            if (!demands.TryGetValue((raid.Faction, raid.Id), out var demand))
            {
                var active = current.Systems.OfType<PopulationSystem>().First().Wars
                    .SelectMany(w => w.Actives).Select(r => (r.Faction, r.Id)).ToHashSet();
                foreach (var key in demands.Keys.Where(k => !active.Contains(k)).ToArray()) demands.Remove(key);
                demand = new(now + 1);
                demands[(raid.Faction, raid.Id)] = demand;
                raid.ArrivedAt = now;
                current.Post($"The debt collectors have arrived. One last chance: pay {loan:N0} Cats within one game hour. Right-click a collector to pay or refuse.");
                var squad = current.Squads.Find(current.Platoons.Find(raid.Leader)?.SquadId ?? -1);
                if (squad is not null) current.Bark(squad.Leader, $"The Guild wants its {loan:N0} Cats. Pay now, or we collect by force.");
            }
            if (raid.FoughtPlayer || now >= demand.Deadline) Assault(current, raid);
        }

        private static void Assault(World current, CampaignInstance raid)
        {
            raid.Phase = 1;
            raid.PhaseStart = current.GameHours;
            raid.FightStart = -1;
            current.Post("The debt collectors' final offer is over. They are attacking.");
        }

        private void ReplyToCollectors(World current, CollectorReply reply)
        {
            var raid = current.Systems.OfType<PopulationSystem>().FirstOrDefault()?.Wars
                .FirstOrDefault(w => w.Faction == reply.Faction)?.Actives
                .FirstOrDefault(r => r.Id == reply.Campaign && r.CampaignId == DebtRaid);
            if (raid is not { Phase: 0 } || !demands.TryGetValue((raid.Faction, raid.Id), out var demand)) return;
            if (loan <= 0 || !defaulted) { Retreat(current, raid); return; }
            if (current.GameHours >= demand.Deadline || raid.FoughtPlayer) { Assault(current, raid); return; }
            if (!current.Characters.TryResolveNext(reply.Collector, out int collector) ||
                current.Characters.Cold(collector) is not { Medical.Incapacitated: false } officer ||
                !ReferenceEquals(CollectorRaid(current, officer.SquadId), raid) ||
                !current.Characters.TryResolveNext(reply.Customer, out int customer) ||
                current.Characters.Cold(customer) is not { IsPlayer: true, Medical.Incapacitated: false, Inventory: { } inventory } ||
                Vector3.DistanceSquared(current.Characters.Next[customer].Position, current.Characters.Next[collector].Position) > 65 * 65)
                return;
            if (!reply.Pay) { Assault(current, raid); return; }
            if (Count(inventory) < loan) { current.Post("Selected character does not have the funds"); return; }
            long payment = loan;
            Spend(inventory, customer, ref payment);
            if (payment != 0) throw new InvalidOperationException("Debt payment inventory changed during collection.");
            int paid = loan;
            loan = 0;
            SupplyLinesBank.Report(current.Systems, paid);
            defaulted = false;
            interestDue = savings > 0 ? current.GameHours + Week : 0;
            CancelPendingDebtRaid(current);
            Retreat(current, raid);
            current.Post($"Paid {paid:N0} Cats. Your bank debt is settled. The collectors are leaving.");
        }

        private void WriteDemands(BinaryWriter writer)
        {
            writer.Write(demands.Count);
            foreach (var pair in demands.OrderBy(p => p.Key.Faction).ThenBy(p => p.Key.Id))
            {
                writer.Write(pair.Key.Faction); writer.Write(pair.Key.Id); writer.Write(pair.Value.Deadline);
            }
        }

        private void ReadDemands(BinaryReader reader, int version)
        {
            demands.Clear();
            if (version < 3) return;
            int count = reader.ReadInt32();
            if (count < 0 || count > 10000) throw new InvalidDataException("Invalid debt demand count.");
            for (int i = 0; i < count; i++) demands[(reader.ReadInt32(), reader.ReadInt32())] = new(reader.ReadDouble());
        }
    }
}

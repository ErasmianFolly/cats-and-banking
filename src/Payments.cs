// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Reflection;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;
using Meitou.Simulation.Trading;

public sealed partial class InventoryCats
{
    private static readonly Dictionary<MethodBase, Func<World, object?, object[], int?>> PaymentOwners = new();

    private static void InstallPayments(ModContext context)
    {
        // Replace only existing money accesses in currency systems. Accessor prefixes alone can
        // be bypassed by inlining, and do not carry the transaction's actual participant.
        string[] names = ["Trading.TradeSystem", "Trading.NpcTrade", "Locks.BedSystem",
            "Locks.FixtureRegistry", "Dialogue.DialogueSystem", "Dialogue.CharacterTrading",
            "Crime.ArrestSystem", "Editing.CharacterEditing", "Player.PlayerSystem",
            "Factions.SquadManagement", "DebugCheats"];
        var get = AccessTools.PropertyGetter(typeof(PlayerState), nameof(PlayerState.Money));
        var set = AccessTools.PropertySetter(typeof(PlayerState), nameof(PlayerState.Money));
        var getFaction = AccessTools.PropertyGetter(typeof(PlayerFaction), nameof(PlayerFaction.Money));
        var setFaction = AccessTools.PropertySetter(typeof(PlayerFaction), nameof(PlayerFaction.Money));
        foreach (string name in names)
        {
            var type = typeof(World).Assembly.GetType("Meitou.Simulation." + name)!;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.GetMethodBody() is null) continue;
                var code = PatchProcessor.GetOriginalInstructions(method);
                if (!code.Any(i => i.Calls(get) || i.Calls(set) || i.Calls(getFaction) || i.Calls(setFaction))) continue;
                PaymentOwners[method] = OwnerResolver(type, method);
                context.Harmony.Patch(method,
                    prefix: new HarmonyMethod(typeof(InventoryCats), nameof(BeginPayment)),
                    transpiler: new HarmonyMethod(typeof(InventoryCats), nameof(RouteShopPayment)),
                    finalizer: new HarmonyMethod(typeof(InventoryCats), nameof(EndShopSale)));
            }
        }
    }

    private static Func<World, object?, object[], int?> OwnerResolver(Type type, MethodInfo method)
    {
        var parameters = method.GetParameters();
        int participant = Array.FindIndex(parameters, p => p.Name is "payer" or "carrier" or "buyer");
        if (participant < 0 && type.Name == "BedSystem")
            participant = Array.FindIndex(parameters, p => p.Name == "slot");
        int person = Array.FindIndex(parameters, p => p.ParameterType == typeof(CharacterCold));
        int window = Array.FindIndex(parameters, p => p.ParameterType.Name == "TradeWindow");
        int seat = Array.FindIndex(parameters, p => p.ParameterType == typeof(PlayerSeat));
        var tradeWindowOf = type == typeof(TradeSystem) && window < 0 && seat >= 0
            ? AccessTools.Method(type, "WindowOf", [typeof(World), typeof(PlayerSeat)]) : null;
        var windowType = window >= 0 ? parameters[window].ParameterType : tradeWindowOf?.ReturnType;
        var customer = windowType is null ? null : AccessTools.PropertyGetter(windowType, "Customer");
        var open = type.Name == "DialogueSystem" ? AccessTools.Field(type, "_open") :
            type.Name == "CharacterTrading" ? AccessTools.Field(type, "_characterTrade") : null;
        int trade = Array.FindIndex(parameters, p => p.ParameterType.Name == "CharacterTrade");
        var tradePlayer = trade >= 0 ? PlayerMember(parameters[trade].ParameterType) : null;
        var openPlayer = open is null ? null : PlayerMember(open.FieldType);
        return (world, instance, args) =>
        {
            object? shop = window >= 0 ? args[window] : tradeWindowOf?.Invoke(instance, [world, args[seat]]);
            if (shop is not null && customer?.Invoke(shop, null) is CharacterId id) return PlayerSlot(world, id);
            if (participant >= 0)
            {
                if (args[participant] is CharacterId actor) return PlayerSlot(world, actor);
                if (args[participant] is int slot && world.Characters.Cold(slot)?.IsPlayer == true) return slot;
            }
            if (person >= 0 && args[person] is CharacterCold { IsPlayer: true } cold)
                for (int slot = 0; slot < world.Characters.HighWater; slot++)
                    if (ReferenceEquals(world.Characters.Cold(slot), cold)) return slot;
            object? conversation = instance is null ? null : open?.GetValue(instance);
            if (conversation is not null && openPlayer?.Invoke(conversation) is CharacterId talking)
                return PlayerSlot(world, talking);
            if (trade >= 0 && tradePlayer?.Invoke(args[trade]) is CharacterId buying)
                return PlayerSlot(world, buying);
            return null;
        };
    }

    private static Func<object, object?>? PlayerMember(Type type)
    {
        if (AccessTools.Field(type, "Player") is { } field) return field.GetValue;
        if (AccessTools.Property(type, "Player") is { } property) return obj => property.GetValue(obj);
        return null;
    }

    private static int? PlayerSlot(World world, CharacterId id) =>
        world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot)?.IsPlayer == true ? slot : null;

    private static bool BeginPayment(object? __instance, MethodBase __originalMethod, object[] __args,
        out (PlayerState Player, int Slot)? __state)
    {
        __state = saleRecipient;
        var world = __args.OfType<World>().FirstOrDefault();
        if (world is null || !Purses.TryGetValue(world.Player, out _)) return true;
        if (__originalMethod.DeclaringType == typeof(TradeSystem))
        {
            bool blocked = __args.OfType<SellItem>().Any(s => CurrencyRecord(s.Item.Record));
            if (__originalMethod.Name is "AffordHeld" or "PayHeld" &&
                __args.OfType<ItemInstance>().FirstOrDefault() is { } item && CurrencyRecord(item.Record) &&
                __args.LastOrDefault() is true)
                blocked = true;
            if (blocked) { world.Post("Cats are currency and cannot be sold."); return false; }
        }
        if (PaymentOwners[__originalMethod](world, __instance, __args) is int slot)
            saleRecipient = (world.Player, slot);
        return true;
    }
}

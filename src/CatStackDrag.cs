// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Modding;
using Meitou.Simulation.Items;

public sealed partial class InventoryCats
{
    private static MethodInfo? liftedItemView;

    private static void InstallCatStackDrag(ModContext context)
    {
        var inventory = AccessTools.TypeByName("Meitou.Game.Ui.InventoryWindows");
        var lift = inventory is null ? null : AccessTools.Inner(inventory, "Lift");
        var liftUnits = lift is null ? null : AccessTools.Method(inventory, "LiftUnits",
            [lift, typeof(int), typeof(UiRect), typeof(Vector2), typeof(bool)]);
        liftedItemView = lift is null ? null : AccessTools.PropertyGetter(lift, "View");
        if (liftUnits is null || liftedItemView is null || AccessTools.Field(inventory, "PressShift") is null)
        {
            context.Log("Cat stack drag controls could not be installed on this Meitou build.");
            return;
        }
        context.Harmony.Patch(liftUnits, prefix: new HarmonyMethod(typeof(InventoryCats), nameof(SetCatLiftQuantity)));
    }

    // Explicit amounts from the native split dialog are passed with held=false.
    private static void SetCatLiftQuantity(object __0, ref int __1, bool __4, bool ___PressShift)
    {
        if (__4 && liftedItemView!.Invoke(__0, null) is HeldItemView item && CurrencyRecord(item.Record))
            __1 = ___PressShift ? 1 : item.Quantity;
    }
}

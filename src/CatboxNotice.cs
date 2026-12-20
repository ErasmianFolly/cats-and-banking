// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Meitou.Modding;

public sealed partial class InventoryCats
{
    private const string CatboxUpdate =
        "A Leather Cats Box (Catbox) was added to the inventory of each character who needed extra space for their existing Cats. " +
        "Right-click the box in their inventory to open it, then use Deposit Cats or Withdraw Cats to move coins.\n\n" +
        "Loose Cats now stack to 100. Each Catbox holds up to 20,000 Cats and reduces their weight by 70%. " +
        "Cats in the box still count toward your squad total and can be spent by the character carrying it.";

    private static PropertyInfo? catboxTitleOpen, catboxUiVisible, catboxModalOpen;
    private static MethodInfo? catboxMessageBox, catboxUpdatePause;

    private static void InstallCatboxNotice(ModContext context)
    {
        var player = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
        catboxMessageBox = AccessTools.Method(player, "MessageBox",
            [typeof(string), typeof(string), typeof(Action), typeof(bool), typeof(string)]);
        catboxUpdatePause = AccessTools.Method(player, "UpdateMenuPause", Type.EmptyTypes);
        catboxTitleOpen = AccessTools.Property(player, "TitleOpen");
        catboxUiVisible = AccessTools.Property(player, "UiVisible");
        catboxModalOpen = AccessTools.Property(player, "ModalOpen");
        var poll = AccessTools.Method(player, "PollFrame", [typeof(int), typeof(int)]);
        if (catboxMessageBox is null || catboxUpdatePause is null || catboxTitleOpen is null ||
            catboxUiVisible is null || catboxModalOpen is null || poll is null)
        {
            context.Log("Catbox update dialog is unavailable on this Meitou build.");
            return;
        }
        context.Harmony.Patch(poll, postfix: new HarmonyMethod(typeof(InventoryCats), nameof(ShowCatboxNotice)));
    }

    private static void ShowCatboxNotice(object __instance)
    {
        if (WorldOf(__instance) is not { } world || !Purses.TryGetValue(world.Player, out var purse) ||
            !purse.HasCatboxNotice || catboxTitleOpen!.GetValue(__instance) is true ||
            catboxUiVisible!.GetValue(__instance) is not true || catboxModalOpen!.GetValue(__instance) is true)
            return;

        catboxMessageBox!.Invoke(__instance, ["Cats and Banking Update", CatboxUpdate,
            (Action)purse.AcknowledgeCatboxNotice, true, "OK"]);
        catboxUpdatePause!.Invoke(__instance, null);
    }

    private sealed partial class Purse
    {
        private const int NoticePending = 1, NoticeAcknowledged = 2;
        private int catboxNotice;

        internal bool HasCatboxNotice => Volatile.Read(ref catboxNotice) == NoticePending;
        internal void QueueCatboxNotice() => Interlocked.CompareExchange(ref catboxNotice, NoticePending, 0);
        internal void AcknowledgeCatboxNotice() => Volatile.Write(ref catboxNotice, NoticeAcknowledged);
    }
}

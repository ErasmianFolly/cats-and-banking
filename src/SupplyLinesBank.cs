// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Reflection;

public sealed partial class InventoryCats
{
    // Resolve from the active world's system, including mods in separate load contexts.
    // Only called for bank actions. Never retain a settlement across save loads.
    private static class SupplyLinesBank
    {
        private const string Prefix = "PZA.SupplyLines.Meitou.";

        private static (Type Api, string Node)? Resolve(IEnumerable<object> systems)
        {
            var system = systems.FirstOrDefault(x => x.GetType().FullName == Prefix + "SupplyLinesSystem");
            if (system == null) return null;
            var type = system.GetType();
            var api = type.Assembly.GetType(Prefix + "EconomyApi");
            if (api?.GetField("Version")?.GetRawConstantValue() is not int version || version < 4 ||
                api.GetProperty("Active")?.GetValue(null) is not true) return null;

            // v4 can remain attached while ticks are disabled by settings or the admin switch.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var settings = type.GetField("<settings>P", flags)?.GetValue(system);
            var admin = type.GetField("<admin>P", flags)?.GetValue(system);
            if (settings?.GetType().GetProperty("Enabled")?.GetValue(settings) is false ||
                admin?.GetType().GetProperty("Off")?.GetValue(admin) is true) return null;

            var find = api.GetMethod("FindNodeByName", [typeof(string)]);
            var node = find?.Invoke(null, ["Trader's Edge"]) as string
                ?? find?.Invoke(null, ["Traders Edge"]) as string
                ?? find?.Invoke(null, ["Trader’s Edge"]) as string;
            return string.IsNullOrWhiteSpace(node) ? null : (api, node);
        }

        public static int Credit(IEnumerable<object> systems, int limit)
        {
            try
            {
                if (limit > 0 && Resolve(systems) is { } link &&
                    link.Api.GetMethod("ShopPurseMultiplier", [typeof(string)])?.Invoke(null, [link.Node])
                        is double multiplier && double.IsFinite(multiplier) && multiplier > 0)
                    return Math.Max(1, (int)Math.Round(limit * Math.Clamp(multiplier, 0.4, 1.8)));
            }
            catch (Exception) { /* Optional API unavailable. Keep the normal credit limit. */ }
            return limit;
        }

        // Only external cash changes move treasury funds. Applying existing savings
        // to a loan is internal. Town caps never take away a player's savings.
        public static void Report(IEnumerable<object> systems, long delta, int overdue = 0)
        {
            if (delta == 0 && overdue <= 0) return;
            try
            {
                if (Resolve(systems) is not { } link) return;
                if (delta != 0)
                    link.Api.GetMethod("AddTreasury", [typeof(string), typeof(double)])
                        ?.Invoke(null, [link.Node, (double)delta]);
                if (overdue > 0)
                    link.Api.GetMethod("RecordEvent", [typeof(string), typeof(string), typeof(string),
                        typeof(string), typeof(string), typeof(double)])
                        ?.Invoke(null, ["bank_default", link.Node, "", "Traders Guild", "cats", (double)overdue]);
            }
            catch (Exception) { /* Never replay or undo a completed payment on an API failure. */ }
        }
    }
}

# Supply Lines integration guide

For [issue #1](https://github.com/ErasmianFolly/cats-and-banking/issues/1). The two mods can run independently. The bridge calls Supply Lines for economic effects. Supply Lines can separately query the player's bank account through [BankingApi v1](#cats-and-banking-api-v1).

## What Cats and Banking calls

[SupplyLinesBank.cs](src/SupplyLinesBank.cs) finds the current world's `PZA.SupplyLines.Meitou.SupplyLinesSystem` and resolves `PZA.SupplyLines.Meitou.EconomyApi` from its assembly. [Bank.cs](src/Bank.cs) and [DebtCollectors.cs](src/DebtCollectors.cs) trigger these calls.

| EconomyApi member | How the preview uses it |
|---|---|
| `Version`, `Active` | Requires API version 4 or later and an active economy. |
| `FindNodeByName(name)` | Resolves Trader's Edge at the time of the action. Tries straight, omitted and curly apostrophes. |
| `ShopPurseMultiplier(node)` | Multiplies the Guild credit limit when opening and confirming a loan. Clamps valid positive multipliers to 0.4–1.8. At 50 relations, 25,000 Cats becomes 10,000–45,000. Existing debt and weekly interest stay unchanged. |
| `AddTreasury(node, delta)` | Sends the signed amount of physical Cats actually exchanged, as detailed below. |
| `RecordEvent("bank_default", node, "", "Traders Guild", "cats", amount)` | Reports the unpaid balance once when default starts, after savings are applied. Supply Lines can format this key in its ledger. No routine loan or deposit headlines are emitted. |

### Treasury accounting

| Action | Requested change at Trader's Edge |
|---|---|
| Cash deposit | + amount received |
| Cash withdrawal | − amount delivered |
| Loan disbursement | − principal delivered |
| Partial or full cash repayment at the bank | + amount paid |
| Final payment to UC collectors | + amount paid |
| Savings applied to debt, interest accrual or declaration of default | Zero |

A deposit that immediately pays overdue debt counts once. Ordinary shop trades are already observed by Supply Lines. Do not credit the treasury again from snapshot differences.

Supply Lines can apply a smaller change at a treasury cap or floor. The preview treats this as an economic effect and leaves the player's completed bank transaction intact. It does not reconcile or retry the difference. Missing integrations fall back to normal banking. Events missed while disabled are not replayed.

**For PZA to review** — v4 can remain attached while simulation is paused by the admin switch. The bridge checks the compiler-generated settings and admin fields when available. A public enabled flag covering both would let us remove that check. A ledger caption for `bank_default` would also make the amount and location readable.

## Suggested in-game checks

1. With Supply Lines disabled, verify the ordinary loan cap of 500 Cats per positive Guild relation point. Repeat with an active town multiplier and confirm the adjusted slider maximum.
2. Away from treasury bounds, deposit 1,000 Cats and withdraw 400. Check for a net increase of 600 before other town activity.
3. On a test save with 300 Cats in savings and a 1,000 Cat loan due, expect one default event for 700 Cats if no interest accrues. Check that collecting the remaining 700 credits the treasury only once.
4. Load another save and pass its own World to Snapshot. Wait for that world's first bank update before displaying balances.

## Cats and Banking API v1

Other Meitou mods can read the player’s shared bank account without referencing InventoryCats.dll at build time. The API has no payment or account editing methods.

Look for `CatsAndBanking.BankingApi` in the loaded assembly `InventoryCats`. The public constant `int Version` is 1. Both methods are static and take the current Meitou simulation World as an object. Pass the actual world instance each time you change saves.

- `bool Active(object? world)` reports whether that world has a snapshot.
- `IReadOnlyDictionary<string, object>? Snapshot(object? world)` returns null for an unknown world or before the first successful bank update. Null means unavailable. A valid empty account has zero balances.

### Example for Supply Lines

```csharp
var api = AppDomain.CurrentDomain.GetAssemblies()
    .FirstOrDefault(a => a.GetName().Name == "InventoryCats")
    ?.GetType("CatsAndBanking.BankingApi");
if (api?.GetField("Version")?.GetRawConstantValue() is int version && version >= 1 &&
    api.GetMethod("Snapshot", new[] { typeof(object) })?.Invoke(null, new object[] { world })
        is IReadOnlyDictionary<string, object> account)
{
    long savings = (long)account["Savings"];
    int debt = (int)account["OutstandingLoan"];
    bool overdue = (bool)account["Defaulted"];
    double hoursLeft = Math.Max(0, (double)account["LoanDueHour"] - world.GameHours);
}
```

| Key | C# type | Meaning |
|---|---|---|
| Savings | long | Withdrawable whole Cats. Excludes physical currency and fractional interest. |
| OutstandingLoan | int | Remaining debt in Cats, including overdue debt. |
| LoanDueHour | double | Absolute game hour of repayment, or zero without a loan. |
| Defaulted | bool | True once the bank declares default after applying savings. |
| WeeklyInterestPercent | int | Percentage points per week, e.g. 3 means 3%. Zero during default. |
| NextInterestHour | double | Absolute game hour of the next scheduled accrual, or zero if unscheduled. |

Read once per decision. Cache the method after discovery if polling frequently. Each snapshot is immutable and reflects the last completed bank and collector input pass. An earlier system may see the previous pass. Re-read for updates. Never carry a snapshot across worlds.

Cats and Banking already sends cash transfers and the bank_default event to Supply Lines EconomyApi v4. Do not replay them from balance changes. Interest and internal debt offsets also change balances without moving physical Cats.

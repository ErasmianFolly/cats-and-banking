// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Threading;

namespace CatsAndBanking;

/// <summary>Read-only, world-scoped account data. See BankingApi.md for the v1 contract.</summary>
public static class BankingApi
{
    public const int Version = 1;
    private static readonly ConditionalWeakTable<object, Feed> Accounts = new();

    public static IReadOnlyDictionary<string, object>? Snapshot(object? world) =>
        world != null && Accounts.TryGetValue(world, out var feed) ? Volatile.Read(ref feed.Latest) : null;

    public static bool Active(object? world) => Snapshot(world) != null;

    private readonly record struct State(long Savings, int Loan, double Due, bool Defaulted, int Rate, double InterestDue);
    private sealed class Feed
    {
        public State Last;
        public IReadOnlyDictionary<string, object>? Latest;
    }

    // Single simulation writer. Readers never touch the live purse or mutable world.
    internal static void Publish(object world, decimal savings, int loan, double due, bool defaulted,
        int guildRate, double interestDue)
    {
        if (guildRate < 0) { Accounts.Remove(world); return; }
        var feed = Accounts.GetValue(world, static _ => new Feed());
        var next = new State((long)decimal.Floor(savings), loan, loan > 0 ? due : 0, defaulted,
            defaulted ? 0 : guildRate, !defaulted && savings > 0 ? interestDue : 0);
        if (feed.Latest != null && feed.Last == next) return;
        feed.Last = next;
        Volatile.Write(ref feed.Latest, new ReadOnlyDictionary<string, object>(new Dictionary<string, object>
        {
            ["Savings"] = next.Savings,
            ["OutstandingLoan"] = next.Loan,
            ["LoanDueHour"] = next.Due,
            ["Defaulted"] = next.Defaulted,
            ["WeeklyInterestPercent"] = next.Rate,
            ["NextInterestHour"] = next.InterestDue
        }));
    }
}

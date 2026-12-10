// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Copyright (c) 2026 ErasmianFolly. See NOTICE.
using Meitou.Simulation;

public sealed partial class InventoryCats
{
    private sealed record CatsSplit(SplitRequest Request) : SimCommand, IPausedCommand;
    private sealed record CatsBank(BankRequest Request) : SimCommand, IPausedCommand;

    private static void QueueSplit(World world, SplitRequest request) =>
        world.Commands.Enqueue(new CatsSplit(request) { Tick = world.Tick });

    private static void QueueBank(World world, BankRequest request) =>
        world.Commands.Enqueue(new CatsBank(request) { Tick = world.Tick });
}


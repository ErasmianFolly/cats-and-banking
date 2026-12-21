# Supply Lines integration preview

**Source for review with PZA** · [All hooks and C# example](BankingApi.md) · [Discussion #1](https://github.com/ErasmianFolly/cats-and-banking/issues/1) · [Compare with the stable release](https://github.com/ErasmianFolly/cats-and-banking/compare/meitou-0.39.0...supply-lines-preview)

This branch adds an optional connection to Supply Lines EconomyApi v4 and a read-only BankingApi v1. To test it, follow [Build from source](#build-from-source) on this branch. The release ZIP, Workshop link and published checksums below refer to the stable version. The preview builds against Meitou 0.39.0 and has passed isolated checks. Testing both mods together in-game is pending.

---

# Cats and Banking for Meitou

[Download the ready-to-install ZIP](https://github.com/ErasmianFolly/cats-and-banking/releases/latest) · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3840605427) · [ErasmianFolly](https://github.com/ErasmianFolly)

Cats are physical currency. The HUD shows your party total across squads. Each character spends the money they carry, including money inside a Catbox.

## Install or update

This release targets single-player Meitou 0.39.x and was tested on 0.39.0. Back up your save first.

1. Download the Cats and Banking ZIP under **Releases**. GitHub’s automatic source archives require a build.
2. Close Meitou and extract the folder into Kenshi/mods. Check that the manifest is at `Kenshi/mods/Cats and Banking/meitou.json`.
3. Enable one copy in the launcher. Disable the Workshop copy if installing manually.

**Upgrading an older save** — Before updating, move oversized stacks from pack animals to human characters. Leave a free 2×2 space for each 20,000 Cats or part thereof. The first load attempts to pack oversized stacks into free Catboxes. When there is insufficient room, the original stacks stay intact. Check balances before overwriting your previous save.

## Carrying money

| Storage | Capacity | Inventory size |
|---|---:|---:|
| Loose Cats | 100 per stack | 1×1 |
| String of Cats | 100 per string, 10 strings per stack | 2×1 |
| Leather Cats Box | 20,000 in 20 stacks | 2×2 |

Right-click loose Cats to split them, send them to a nearby squadmate, string them together or craft a Catbox from five Leather. Right-click a string to untie it. Shops automatically make change. If there is no room for change in inventory or a Catbox, look on the ground at the character’s feet.

A Catbox reduces the weight of its coins by 70%. Right-click it to open it or drag currency onto it. You can send stacks directly from the box. Drag a currency stack to move it all or hold Shift to move one item.

## Banking

Right-click a bank guard at Trader’s Edge to deposit, withdraw, borrow or repay. Each 20 points of Traders Guild relations earns 1% weekly interest, up to 5%. Interest applies to the balance at the weekly payment time. The seven-day loan limit is 500 Cats per positive relation point.

At the deadline the bank applies savings to the debt. An unpaid balance can trigger a bounty, a relations penalty and a United Cities collection raid. Collectors offer a final chance to pay. Overdue borrowers cannot earn interest or borrow again.

## Known limitations

- Older saves can put a free Catbox in an animal’s inaccessible main inventory. Move large stacks before upgrading as described above.
- Renaming a borrower before default can redirect the bounty to another squad member.
- Online play and transfers between player factions are unsupported.

## Build from source

Install PowerShell 7, a .NET SDK (tested with 10.0.403) and Meitou 0.39.0. Run the following from the repository root.

~~~powershell
pwsh -File ./Build.ps1 -MeitouPath "C:\path\to\Meitou\runtime"
~~~

If 0.39.0 is installed in the default versions folder, omit the path argument. Copy build/InventoryCats.dll alongside the contents of mod/ in a folder named Cats and Banking. The build does not launch or install the game.

PUBLISHED-SNAPSHOT.json records the release checksums and source verification. Meitou and Harmony are referenced from your runtime.

## Licence and attribution

The code is available under the **PolyForm Noncommercial License 1.0.0**. Noncommercial use and modification are permitted subject to the licence; retain the required attribution in `NOTICE`. Commercial use requires separate permission from the author.

Because commercial use is restricted, this is **source-available**, not an OSI-style open-source licence. The public source enables inspection; compliance with any distributor's particular licensing policy must be checked separately. Dependency licences remain their owners' responsibility and are not replaced by this licence.

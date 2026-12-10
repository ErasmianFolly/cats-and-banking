# Cats and Banking — Meitou

Source for the published [Cats and Banking Workshop mod](https://steamcommunity.com/sharedfiles/filedetails/?id=3840605427), by [ErasmianFolly](https://github.com/ErasmianFolly).

This repository is a released-source snapshot, not the author's unpublished development branch. It corresponds to the archived Workshop release whose `InventoryCats.dll` SHA-256 is:

```text
AAC64F44BFE494993C8D05AF46D8EE9DA4DD4D852C199FC4D6C55E10BB9A29D8
```

## What it does

Cats are inventory currency carried by individual characters. The HUD shows the party total, while transactions use the relevant character's money. The mod also provides stack splitting, nearby squad transfers, currency-aware robbery and Traders Guild banking with deposits, withdrawals, interest, loans and debt collection.

## Source and release correspondence

The original seven source files were recovered from the pre-development backup matching the archived release DLL. They were rebuilt with Roslyn from SDK 10.0.403 against Meitou `0.26.3-nightly.20261205.2`. The complete decompiled C# of that rebuild matched the released DLL's decompiled C# exactly. Binary hashes can differ because compiler/build metadata and paths differ; this is not a claim of a byte-for-byte reproducible binary build. See `PUBLISHED-SNAPSHOT.json`.

`src/` contains the mod code. `mod/` contains the released FCS data and manifest. Meitou, Harmony and other dependencies are referenced from an installed Meitou runtime and are not redistributed. Compiled DLLs, PDBs, saves and machine-specific settings are excluded from Git.

## Build

Install PowerShell 7 and a .NET SDK (10 or later), and obtain Meitou separately. Run:

```powershell
pwsh -File ./Build.ps1 -MeitouPath "C:\path\to\Meitou\runtime"
```

The recommended reference runtime is `0.26.3-nightly.20261205.2`. If it is installed in Meitou's default versions directory, `pwsh -File ./Build.ps1` finds it automatically. Output is `build/InventoryCats.dll`; building does not install or launch anything. For an existing installation, use the matching Workshop mod's data and manifest alongside the DLL. Back up saves before replacing mod versions.

## Licence and attribution

The code is available under the **PolyForm Noncommercial License 1.0.0**. Noncommercial use and modification are permitted subject to the licence; retain the required attribution in `NOTICE`. Commercial use requires separate permission from the author.

Because commercial use is restricted, this is **source-available**, not an OSI-style open-source licence. The public source enables inspection; compliance with any distributor's particular licensing policy must be checked separately. Dependency licences remain their owners' responsibility and are not replaced by this licence.

# Retainer Counter 1.0.0.3

The progress display uses the existing plan cursor and cached item names. No roster query or inventory scan is needed to count remaining stacks. The 125 offline checks covered pending receipts, skips, character transitions and zero remaining during final dismissal. The 4,796 headless UI checks included queued and paused counts, seven languages and formatted placeholders. The bridge and game-sheet suites passed 25 and 92 checks respectively. Live sales and character switches remain untested.

## Retainer Counter 1.0.0.2

The headless ImGui suite passed 4,756 checks. It clicked Start, confirmed the sale review, paused, resumed and stopped batches. It also checked the double-click guard and verified that all three controls stay in place while a reduced-height inventory scrolls. The suite covered 85 localized resources in seven languages and 818 characters across four font faces.

The 120 offline checks included 38 playback regressions covering paused deadlines, character identity on resume, outstanding character transfers, pending sale receipts, retainer dismissal and cancellation. The bridge suite passed 25 checks and the local game-sheet suite passed 92. Real character switching and NPC sales were not exercised in the game client.

## Retainer Counter 1.0.0.1

The command reference exposes the registered root command and the `stop` subcommand. The seven-language ImGui suite exercised their descriptions, their tab between Settings and Information, and both copy buttons using an isolated clipboard. Additional fixtures checked zero commands, a root-only reference, nested tokens and quoted arguments. The suite passed 4,430 checks with 75 localized resources and 796 characters across four font faces.

The command, tab and information sources matched all three canonical files byte for byte. The bilingual listing uses the same Inventory, Review sale and Sell batch to NPC labels as the window. The package check compares the source and generated manifest strings exactly and verifies all four ZIP members. The 82 offline batch and persistence checks, 25 AutoRetainer bridge checks, and 92 desk contract checks cover the existing sale workflow. This update was verified offline with synthetic UI input and local game sheets.

## Retainer Counter 1.0.0.0

Standalone Dalamud API 15 plugin. The locked Release build passed with zero warnings and zero errors. The package contains RetainerCounter.dll, its generated manifest, the MIT license and an original 512 × 512 PNG. Both shared tab sources matched the workspace templates byte for byte.

| Suite | Result | Coverage |
| --- | ---: | --- |
| Tests/Tests.csproj | 82 checks | All four character-scope and quality combinations, repeated selection, stale slots, two-character run order, CID checks across logout, exact quantity and gil confirmation, ambiguous outcomes, timeouts, cancellation, protected items, configuration and archive persistence, UTC journal rollover and interrupted appends |
| Checks/Bridge/Bridge.csproj | 25 checks | AutoRetainer IPC availability, current-account and legacy roster reads, ambiguous addresses, routing through the relog command, multi-mode and suppression ownership, and item protection |
| Checks/Desk/Desk.csproj | 92 checks | Installed Japanese, English, German and French game sheets, sell and market menu distinctions, localized confirmations, dismissal prompts and synthetic menu metadata, masks and disabled rows |
| Checks/Ui/Ui.csproj | 4,082 checks | Real ImGui draw path with synthetic characters, textures and bags, seven-language selection, fallback and persistence, shared tabs, review and removal, mixed-quality matching, 73 messages and font coverage for 764 characters across four faces |

Run `./package.ps1` with .NET 10 and a local Dalamud developer install. To repeat the game-sheet checks, run `dotnet run -c Release --project Checks/Desk/Desk.csproj -- "<sqpack directory>"`. Headless UI previews are generated locally by the UI suite.

## Inventory and transaction boundaries

The inventory fixture recorded one file for one changed character. Four equivalent snapshots and flushes left its timestamp unchanged and created zero backup files. Multiple setting edits were coalesced into one write, and restoring the original setting produced zero further writes. The synthetic filesystem tests checked three backup generations, recovery, bounded write failures, manual retry and shutdown flush. These are application-level writes. Physical SSD traffic was not measured.

The preflight bridge fixture read the registered IDs and account roster once each for multiple character targets. Presentation and selection use the local character snapshots. The plugin reads up to four 35-slot bags per capture. The archive is bounded to 128 characters, each decoded file to 512 KiB, and item metadata to 4,096 entries. Inventory changes coalesce before capture. Opening another bag or expanding an item selection requires zero remote requests. Every submitted sale writes its intent before the game action and its confirmation only after matching the inventory decrease and gil credit in the same retainer session. Incomplete records never resume a sale after restart.

## Game and integration coverage

AutoRetainer 4.6.2.43 exposes the current-account character roster and delegates its in-game relog command to Lifestream. The bridge checks the target’s registered identity and waits for the requested content ID after the switch. The normal supplier menu and the optional buyback-loss prompt are matched against localized game text. The review page explains the loss of buyback on dismissal. [Game patch notes](https://jp.finalfantasyxiv.com/lodestone/topics/detail/c755d756aece79cc9707f5444ad0980ac2b5a39c)

No live character, game settings or inventory was modified during verification. Actual login timing, interactions with a placed bell, client window configurations, an NPC sale/credit and dismissal across a full multi-character run remain unverified.

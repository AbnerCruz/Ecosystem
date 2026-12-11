# Flaky Client tests, round 2

Scope: `apps/urbe/csharp/tests/Urbe.Client.Tests` (801 tests). Test fixes plus one real product fix (`Customization.cs`, finding 3). Not a DEVICE claim: everything here is headless.

## Method

Clean `git worktree` at f530a33f1, full suite per run (about 6 min unloaded, 8-9 min under load), output captured to files.
Runs: 1 clean, 5 under 4 busy-loop CPU processes (stress-1..5; stress-5 was lost to a container restart), then re-runs after each fix (below).

## Failures observed

| Run | Test | Message |
|---|---|---|
| stress-2 | `NoteSyncUi_Offline_StaysPendingWithoutNoticesAndGoesOutByItselfWhenTheServerReturns` | `Assert.Equal` Expected `Pending`, Actual `Syncing` (NoteSyncUiTests.cs:270) |
| final-2 (after fixes 1-2) | `Customize_ThemeColorsFontsAndShapeReachTheRunningApp` | `IOException: Já existe um arquivo com esse nome: Personalização/tema.json` (Customization.SaveAsync, HeadlessUiTests.Customize.cs:64) |
| fixed-1 (after fix 1) | `Workspace_BoxesKeepTheirLookAndOrderInAreaJson` | `NullReferenceException` at WorkspaceUiTests.cs:387 (`again.Area.Of("Exatas")!`), test took 4.0 s |

## Causes and fixes

1. NoteSync offline test. After offline edits the coordinator retries every 80 ms; each retry reads `Syncing` ("Sincronizando…") for an instant. The test slept `Pump(500)` and then sampled `Status.Phase`, `Status.Label` and `Explorer.SyncLine` at an arbitrary tick, so it hit a retry in flight. Fix: wait (SyncWait, real state) for `Pending/Offline/Pending=2` plus the label and the Explorer line instead of sampling. Reproduced in isolation: old test 1/30 failures under stress (second failure form: `SyncLine` "Sincronizando…" at line 275), fixed test 0/30.
2. Workspace area.json test. `UrbeApp`-level saves of `.urbe/area.json` (`AreaFollows`, `KeepPresentation`) are fire-and-forget; the test's local `Until` polled at most 300 x 10 ms (3 s) and did NOT assert it had finished. Under load the rename's write was not yet on disk when the test closed the window and reopened; the reopened view loaded an `area.json` without the `Exatas` box. The 4.0 s duration matches a 3 s silent timeout. This is an inference (not reproduced in 25 isolated runs, only under whole-suite load). Fix: `Until` now fails loudly if the condition is not reached and has a 30 s ceiling (exits immediately when done, adds no delay); the other 10 ms polling loops of that file got the same 30 s ceiling.

Findings 1-2 are test races; the area saves are serialized by the vault gate, so the last started write is the last on disk.

3. Customize theme test. REAL PRODUCT RACE: `Customization.SaveAsync` applies the look at once and writes tema.json afterwards; `FileContent` (which decides create vs update) is only set after the write returns. A second save started while the first write is in flight sees no file and creates it again, failing with "Já existe um arquivo" and reverting the look. The test clicked "Oceano", waited only for the colour (applied before the write), then called `SetAsync` immediately. Failing test first: `CustomizationSaveOrderTests` (fails with the same IOException). Minimal fix in `Customization.cs`: a `SemaphoreSlim` write gate around the write section of `SaveAsync` and `WriteFileAsync`, so saves are serialized and the second one updates. The UI test now waits for `Customization.FileContent` to contain the theme (the real completion signal).

## Remaining risk (not changed)

Many Client tests use bounded polling loops of `i < 300` x 5-20 ms (1.5-6 s) that fall through silently on timeout (grep `i < 300 &&` in the test project: HistoryUiTests, RenameUiTests, Beta70VaultUiTests, PublicationImagesUiTests, ReaderFormatsUiTests, PublicationSelectionUiTests, PublicationStyleUiTests, ...). They are the most likely source of any further intermittent failure under load; the same treatment (assert + 30 s ceiling) applies.

## Proof

Three consecutive full runs under 4 busy-loop processes after all fixes: 802 total / 0 failed each (proof-1..3; 802 = 801 + the new regression test). Earlier: fixes 1 under stress 2 of 3 runs green; fixes 1-2 under stress 2 of 3 green (failures above were the next flake each time).

# KEMAS 5.0 Release Readiness Implementation Plan

> Required workflow: use Superpowers systematic debugging, TDD, executing-plans and verification-before-completion. This is the sequential master plan and persistent checkpoint for automated runs. Each stage is split into small independently tested changes. Update the ledger only with actual verification evidence.

**Goal:** deliver a safe, accessible, minimal Windows maintenance and file management application, with a verified release candidate; never publish without Amzar's explicit release approval.
**Architecture:** evolve the existing C# 7.3/.NET Framework 4.8 WPF project on `development/5.0-integration`. Retain existing Store identity and Desktop signing/update security. Do not merge the stale 5.0 branch wholesale.
**Baseline:** branch head fa17a18e50e6bdbaf6cee50b3faf20fbe72d565f, Windows run 52738525694 (41 engine + 20 UI PASS lines); previous production main d2c42b63cf1b65ecfaf9cb63845dbc96e3a342dd. Recheck both before any changes; evidence is not a substitute for a fresh run.
**Design:** Home shows honest scan state, PC health estimate separate from measured cleanup completion; navigation designed around user tasks; explicit review/selection before destructive actions. Original product identity; light/dark, BM/EN, smaller windows and keyboard accessibility.

## Global constraints
- Only edit the integration branch; no production merge, tag, signing, external publication, Store submission or changing Store identity/capabilities without explicit owner approval.
- Preserve settings, localization, updater signature checks, reversible recovery and existing supported Windows versions. Avoid new dependencies unless justified.
- Do not remove all copies of duplicates, follow reparse-point ancestors, auto-select high-risk/permanent operations or act on user personal files in tests. Use isolated synthetic fixtures only.
- No made-up cleanliness percentages, scan results, saved disk space, speed gains or successful certification. Distinguish estimated from measured and recycled from actually freed.
- Every task uses red-green regression tests where behavior is changed; compile, full engine suite, Desktop and Store UI smoke; capture actual run IDs and log outcomes. Test cancellation, empty state, failed action and disabled items.
- On a failed run: inspect logs first, repair/revert the current change safely, retest; do not move on or force push. Don't edit tests to conceal bugs.
- If a task requires Windows hardware, UAC, a private signing key, WACK or Partner Center human action, record blocker with exact required input; continue independent safe work when possible. Don't falsely mark completed.
- No concurrent task branches or automation writers. Check current head and newest CI before work; don't overwrite user commits. No unbounded repeated retries.
- All user-facing copy supports English and Bahasa Melayu.

## Automated run protocol
1. Read this file and GitHub branch/PR metadata, newest commit and Windows CI. Check whether an earlier run is in progress or a developer is editing; don't overlap.
2. Resume earliest incomplete dependency-ready stage below. Choose exactly one small actionable task, document root cause and expected tests; a task may span multiple runs.
3. Write failing regression test, commit test to integration branch and capture intended failure on Windows. Implement smallest correction, run full CI. If no CI starts, report and investigate; never claim success without logs.
4. Update this ledger with commit, GitHub Actions link, pass/fail and remaining gaps. Do not mark a stage green merely on source inspection. Report concise progress to Amzar.
5. On next run resume next pending task or failure. When all feasible gates pass, prepare draft PR/release checklist and report candidate state: Ready for owner validation or Ready for publish only after every required gate is evidenced. Stop/pause automation at final readiness or if only owner-blocked gates remain; no auto-publish.

## Review focus
- Changed or missing retained duplicate, junction/hard-link alias, file replaced after scan (S01).
- Concurrent autoclean/manual operation, aborted elevation, busy app or session restart (S02).
- Incomplete or cancelled scan, locked files, skipped tasks and false success accounting (S03).
- Organizer partially completed, recovery after interruption, changed rules and collision (S04).
- Window at minimum supported width under 200% scaling, long Malay labels, keyboard focus (S07-S09).

## Stage ledger

### S00 — Baseline reconciliation and previous fixes
Status: PARTIAL VERIFIED. K-01 integration branch exists; K-03 cleaner cancellation and K-04 redirected folder ancestors tested; K-23 score visible and unknown before scanning; K-26 deselect clears manual items; K-31 invalid cache snapshots rejected. Full K-04 direct-file/replacement coverage and K-31 live cancellation remain pending.
Evidence: https://github.com/AmzSyafxProject/KEMAS/actions/runs/52738525694 (41 engine, 20 UI pass lines). Main and production Store untouched.

### S01 — Duplicate and file-action safety (K-05, K-06, K-28)
Modify src/Modules.cs, tests/EngineTest.cs, Windows preview workflow. 
- [ ] Regression: original row cannot be selected; bulk-select picks only duplicate copies. Synthetic 2- and 3-copy groups keep one retained file even if all requested.
- [ ] Regression: changed content of equal size, missing retained copy, redirected ancestors, alias paths and unreadable files cause skips; confirm compared content at action time.
- [ ] Implement explicit retained-copy metadata and guarded selection. Revalidate content/size/path at execution, keep at least one verified unaffected original, fail closed on ambiguity; never permanently delete duplicates.
- [ ] Replace recursive empty-folder search with bounded no-reparse walking; revalidate before recycle, stop on unexpected access or new files. Guard shared cache operations against redirected paths; test links and protected roots.
- [ ] Green full suite and review before next stage.

### S02 — Admin lifecycle, concurrent operations, scheduling and optimization (K-02, K-08, K-09, K-13)
Modify src/App.cs, src/Platform.cs, src/Engine.cs, src/GameMode.cs, res/app.manifest and tests after tracing existing launch paths.
- [ ] Regression: concurrent interactive/autoclean/tray operations share exclusive destructive gate; cancellation and busy result accurate.
- [ ] Desktop restart to administrator preserves route/settings and existing process on declined UAC; verify elevation actually starts; Store provides accurate supported alternative without unsupported elevation attempt.
- [ ] Scheduled-task create/disable verifies OS state; no silent success. Least privilege. Game optimization captures and restores both settings, rolls back on partial failure.
- [ ] Green automated gates; record real interactive UAC and restart validation as mandatory manual gate until performed.

### S03 — Truthful scan and cleaning outcomes (K-03, K-04, K-11, K-12, K-31, K-32, K-33)
Modify src/MainWindow.Features.cs, src/MainWindow.cs, src/Engine.cs, src/Modules.cs and tests.
- [ ] Test cancelled/incomplete scan cannot show stale total or clean state. Per-item unknown, scanned, skipped/failed; only completed fresh scan becomes cache.
- [ ] Test cancellable file/module scans and generation checks; no stale completion after navigation.
- [ ] Test partial and skipped cleanup not counted fully cleaned; actual measured vs requested bytes separate; cancelled/no-op session does not falsely increment completed count; recycle does not imply disk space freed.
- [ ] Refresh dashboard and invalidate stale cache after cleaning. Cleanup progress based on verified comparable baseline only; unknown before complete scan; distinct PC health estimate /100.
- [ ] Green full suite.

### S04 — Organizer and recovery correctness (K-07, K-29, K-34)
Modify src/MainWindow.Features.cs, src/MainWindow.cs, src/Main.xaml, src/Engine.cs and tests.
- [ ] Tests changing rule, date format, folders or other-name invalidates preview. Preview supports independent checkbox, all/none within scope, visible destination and selected count. Confirm action uses selected snapshot only.
- [ ] Test crash journal, file replaced, existing destination conflict, partial undo, retry, scope and redirected paths. No overwritten files. Keep recoverable journal until safe completion.
- [ ] Green full suite; verify undo for selected subset and settings persistence.

### S05 — Selection system and Cleaner UX (K-18, K-25, K-27, K-26)
Modify shared file table in src/Modules.cs, Cleaner in src/MainWindow.Features.cs, src/MainWindow.cs, src/Main.xaml, src/Lang.cs, preview workflow.
- [ ] Test header/toolbar Select All and Deselect All actual check state, tri-state, selected count/size updates, filtering scope and rescan reset; only eligible visible scope. Explicit Select Recommended for standard Cleaner, and distinct Deselect All.
- [ ] Duplicate Finder selects duplicates only; retain protected originals. Large/Downloads/Empty use explicit user-selected reversible actions, not default all. Residual/app data requires individual review; no bulk risky/permanent/shredder selection. Browser/Deep App bulk selection only after safe scope verified.
- [ ] Review-confirm-result flow includes risk, action type, selected count, estimated size and skipped/failed state. Green UI and engine suite.

### S06 — Home and visual design system (K-21, K-23, K-24)
Modify src/Main.xaml, src/MainWindow.cs, src/MainWindow.Features.cs, src/Lang.cs.
- [ ] Define consistent spacing, type scale, borders, button variants, state colors, icon sizes and light/dark resources. No redundant promotional text.
- [ ] Redesign Home with health estimate, meaningful scan/cleanup status, real storage/RAM metrics, last action, clear Smart Scan and quick tools. First run shows useful empty state, never fake percent.
- [ ] Screenshot both languages/themes at normal and compact widths; human visual review of actual screenshots. Verify navigation and status updates.

### S07 — Navigation, discovery and language (K-14, K-15, K-22)
Modify src/Shell.cs, src/Modules.cs, src/MainWindow.cs, src/Lang.cs.
- [ ] Primary routes Home, Clean, Files, Performance, All Tools and settings; keep every existing supported function accessible and recovery prominent.
- [ ] Global search across English/Malay labels and aliases; keyboard focus, no dead ends, clear breadcrumbs/back; correct quick access routing.
- [ ] Test each route and aliases in both languages; no hidden core feature.

### S08 — Full page redesign and accessibility (K-16, K-17, K-21, K-35)
Modify src/Main.xaml, src/Modules.cs, src/Shell.cs and resource/layout helpers.
- [ ] Apply shared patterns to every page: Cleaner, Duplicate, Large, Empty, Downloads, Browser, DeepApp, Residual, Organizer, Storage, Performance, Startup, Apps, Recovery, Settings and remaining registered modules.
- [ ] Test scroll, resizing, 820/1000/1200/1600 logical widths, 100–200% scaling, BM/EN, light/dark, keyboard-only navigation, focus, screen reader names, reduced motion and contrast.
- [ ] Actual screenshot visual QA: no clipping, unintentional overlaps or inaccessible actions. Record automated vs manual checks distinctly.

### S09 — Reliability, diagnostics and performance (K-19, K-20)
- [ ] Controlled cold startup, idle CPU/RAM, scan timings and responsiveness baseline; compare same datasets and machine. No unsupported performance claim.
- [ ] Fix regressions; no synchronous long work on UI thread; cancel stale jobs. Sanitized opt-in support export; no sensitive personal data or credentials by default.
- [ ] Test failure, locked paths, low space, no network, concurrent operation and locale; full engine and UI checks green.

### S10 — Release candidate packaging and compatibility (K-10)
- [ ] Inspect actual repo release scripts and manifest. Preserve existing Microsoft Store package identity, publisher and capability approval; select valid version greater than published 4.1.0.0/actual latest Store version after verification, and correct Desktop semantic version.
- [ ] Build candidate for Desktop and Store MSIX using existing CI; inspect unpacked manifest, dependencies, version, architecture, package integrity. Verify update signature policy, rollback and clean install/upgrade/uninstall.
- [ ] Run Windows 10/11 manual device tests, UAC workflow, WACK and package certification validation where available. Mark blocked until genuine evidence. Never request private key/passphrase in chat or expose it in CI.
- [ ] Record changelog, known limitations, screenshots, release notes, rollback and owner signing/submission checklist. Open draft PR without merging.

### S11 — Final release gate
- [ ] All critical/high issues resolved or clearly documented as blocking, not silently waived.
- [ ] Latest exact candidate commit has green full CI, code review, actual Windows functional and visual QA evidence, packaging validated for both editions, clean install and upgrade tests, required WACK/Store capability evidence, owner-controlled signature.
- [ ] Report Ready for Publish only when all mandatory gates verified. Otherwise report Ready for owner validation with precise outstanding gates. Pause automation when no further safe independent actions remain; do not merge or upload to Store without separate explicit authorization.

## Progress log
- 2026-12-30: S00 baseline partial verified; next task S01 duplicate protection. No S01 implementation yet.
- 2026-12-30: S01 selection RED verified. Baseline `c76d2b2`, Windows [#36](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52739140773) green (41 engine + 20 UI PASS lines). Test-only commit `f1b518d7610da5122f1d34239bce11af45780f26`, Windows [#37](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52739611941): all four expected retained-row direct/bulk-selection assertions failed for synthetic 2- and 3-copy groups; prior engine assertions passed, exit 1 before UI smoke. Root cause: the oldest copy was only a translated label, every row accepted `Sel=true`, and the action trusted selected rows. This follow-up implements explicit retention metadata, disabled checkbox, and selection/action guards, plus a synthetic Windows checkbox-template smoke check. GREEN evidence pending; no S01 checkbox marked done until verified. Execution-time retained content/path/identity validation and actual recycle tests remain outstanding.
- 2026-12-30: S01 selection fix `0d665e812ec3046d7382dcddd6383d1edd495303`, Windows [#38](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52749112070): 45 engine PASS lines (all four RED assertions now pass; ALL PASSED), but Desktop UI smoke failed before assertions with `InvalidOperationException: FrameworkElementFactory must be in a sealed template for this operation` at `FrameworkTemplate.LoadContent`. Store UI did not execute. Root cause is the isolated test loading a programmatically constructed DataTemplate before WPF cell realization seals it, not an observed failure of the production checkbox protection. Fix the harness by calling its public .NET Framework 4.8 `Seal()` before `LoadContent()` (Microsoft API reference: https://learn.microsoft.com/dotnet/api/system.windows.frameworktemplate.seal); preserve all assertions and product code. Retry full Windows workflow. No S01 dependency advanced or checked off; actual recycle safety still unverified.
- 2026-12-30: S01 selection GREEN verified at `fee4b23cf98b755ab4437881101d1c6ba8a10b82`, Windows [#39](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52758669631): 45 engine PASS, ALL PASSED; 24 UI PASS lines (including retained checkbox disabled/eligible duplicate enabled in Desktop and Store, BM/EN light/dark); workflow success. Selection protection subtask verified, but the first stage checkbox remains open until actual group retention is tested. Next smallest task: action-time content/missing-original validation. Root cause: the duplicate action trusts selected path and boolean, passes it directly to the shell, and does not retain or compare the other path at execution. Extract that exact existing action into a testable seam (no change to recycle behavior for RED), add synthetic valid-control/equal-size changed candidate/changed retained/missing retained tests with only shell boundary substituted. Expected RED: three unsafe requests reach the boundary; valid control passes. No personal files accessed, no stage advanced. GREEN implementation must populate retained-path metadata and fail closed before recycle; path redirects, aliases, file replacement, identity and actual recycle verification remain pending.
- 2026-12-30: S01 action-time content RED confirmed at `ec16ac995414385cce7002973831295280a3e64d`, Windows [#40](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52768947554): 46 engine PASS (including unchanged-copy positive control), exactly 3 expected FAIL (equal-size candidate change, equal-size retained original change, missing retained original), exit 1 before UI smoke. Small GREEN change: scan records a deterministic retained path; action verifies normalized distinct paths, regular file/ancestor attributes, both sizes and exact bytes, holding a read handle on the retained file without write/delete sharing through the recycle call; missing/locked/unreadable/error paths fail closed. The candidate permits delete sharing so the shell can attempt reversible recycle. All RED tests unchanged. Path/identity/race and actual shell recycle behavior require subsequent targeted tests; metadata does not yet establish scan-time file identity. Full Windows GREEN pending; do not advance S01.
- 2026-12-31: S01 content/missing-retained GREEN verified at `c98aeadf0798484003dce75b9abeb20e97deacad`, Windows [#41](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52779820772): 49 engine PASS (all four action tests, ALL PASSED), 24 UI PASS lines, successful Desktop and Store smoke. Next smallest task: physical file alias protection. Current lexical path comparison and byte equality cannot distinguish a hard-link alias from an independent copy; holding a read handle on the original does not prove the candidate has separate file identity. Add actual NTFS hard-link and junction synthetic fixtures plus same-path and exclusive-lock controls, substituting only the recycle boundary. Expected RED: hard-link alias reaches the boundary; other controls should pass. No product change in this RED commit. Scan-time replacement identity, TOCTOU, reversible shell behavior and actual group retention remain separate pending gates.
- 2026-12-31: S01 physical alias RED verified at `615f8c486246a06f95daa0d3d9d1c25e1bbdfdee`, Windows [#42](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52790614259): 56 engine PASS including successful hard-link/junction creation, same path, both redirected ancestors and both exclusive-lock controls; exactly one expected FAIL (hard-link alias reached recycle boundary), exit 1 before UI. Root cause is path and byte equality not sufficient to establish separate files. GREEN change: obtain volume serial and full 128-bit ID from each open file handle via Win32 FileIdInfo (Windows 8+; Microsoft reference https://learn.microsoft.com/windows/win32/api/winbase/ns-winbase-file_id_info), reject same identity or unavailable/empty identity before comparison and recycle. Tests unchanged. Full Windows GREEN pending. This is action-time alias validation only; scan-time replacement, path race, reversible shell and actual group retention remain open.
- 2026-12-31: S01 physical alias GREEN verified at `d25c6f4b627d040536eafd6cc0017b70f4723acd`, Windows [#43](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52822368112): 57 engine PASS (including hard-link alias, both junction and exclusive-lock controls), ALL PASSED; 24 UI PASS lines, full workflow successful. Next smallest task: scan-time replacement/content snapshot. Root cause: rows store retained path and size but no identity/digest captured at scan, so action-time equality of two current files cannot detect an identical-byte replacement or coordinated matching changes. Extract existing scanner unchanged to accept explicit file inputs and test actual scan + action using isolated 1 MiB synthetic files, with only recycle boundary substituted. Expected RED: exactly 3 unsafe cases (replacement of candidate, replacement of retained copy, both contents changed but still matching); original valid scan/action controls must pass. No product behavior change in RED. Subsequent GREEN must capture each identity and group digest while hashing, fail closed on stale or missing scan metadata, and adapt synthetic legacy tests to obtain valid scan snapshots without weakening their checks. Reversible shell behavior, race bounds and actual group retention remain pending; S01 not complete.
- 2026-12-31: S01 snapshot RED attempt `dfcc3cadfc2e75fe26ee3e99fbbebccbaf37bf4e`, Windows [#44](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52869724852): application build reached engine test compilation, but four CS0136 errors at EngineTest.cs lines 144, 145, 158, 165 (lambda parameter `r` shadows existing local `r` in Main). No engine assertions or UI smoke executed; this is a harness compilation failure, NOT verified behavioral RED. Rename only the four snapshot lambda parameters to `snapshotItem`; preserve every assertion, all fixtures and production code. Retry expected behavioral failures on Windows before implementing snapshot guard. No dependency advanced.
- 2026-12-31: S01 snapshot behavioral RED verified at `53d2c2d3a397e1d242261f893291b0b6df48952e`, Windows [#45](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52877917526): 59 engine PASS (including actual scan/unchanged pair), exactly 3 expected FAIL (identical-byte candidate replacement, identical-byte retained replacement, matching equal-size changes on both paths), exit 1 before UI. The scan only stored path/size and action compared current bytes/identities, not scan-time identity or content. GREEN change: capture the handle-backed file IDs and SHA-256 digest during the same scan read; require both IDs, original digest, exact byte equality and existing safety checks at execution. Fail closed without a snapshot. Older action fixtures now acquire genuine scan rows using synthetic 1 MiB files; alias/junction tests exercise matching identities, and the three snapshot RED assertions remain unchanged. Full Windows GREEN pending. Path race/actual reversible recycle and group retention remain open. No stage advanced.
- 2026-12-31: S01 scan snapshot GREEN verified at `5b87ce0111c7d5bc4496fc9837b302f85ddb776e`, Windows [#46](https://github.com/AmzSyafxProject/KEMAS/actions/runs/52885764021): 62 engine PASS (all three snapshot regressions now PASS, prior action/alias/junction/locked controls PASS, ALL PASSED), 24 Desktop/Store UI PASS lines, preview artifact upload success; workflow success. Unsigned Desktop release-candidate packaging step was skipped; this is a development preview, not release evidence. Existing CS0169 warning for MainWin.unread remains. No personal data used. Next S01 focus: verify bounded path-race handling and filesystem/recycle boundary guarantees, including real 2- and 3-copy retained group behavior and reversible shell results; then empty-folder and shared-cache safeguards. Do not mark S01 complete or move to S02 yet. This checkpoint-only commit records verified evidence from the code commit; its own workflow must finish before further edits.

# KEMAS 5.0.0 — development roadmap

Baseline: main 8fd0dda63ac827850002edce864f0dd317f51df4 (4.1.0).
Partner Center screenshot shows MSIX 4.1.0.0 x64; package/source equality is not verified.
Do not publish or merge until Windows runtime tests pass. Keep existing Store identity and update channel until release preparation.

## Phase 1 (in progress)
- Standalone: request UAC, preserve portable flag and page, handle failed restart without closing, stop duplicate-instance timeout.
- Store: explain restricted administrator tools; current package declares runFullTrust, not allowElevation. Do not add restricted capabilities without explicit certification plan.
- Clean: stop new file/custom work after cancellation, remeasure residual space independently, refuse reparse-point targets and ancestors, flag partial results.
- Automated tests: propagate failing exit code; add cancellation test.

## Remaining
- Test on Windows 10/11 with admin/standard accounts, portable, installed and Store MSIX, accepted and cancelled UAC.
- Test cancel during scan/clean/Windows tool, locked/reparse folders, partial result accounting, and scheduled cleaning.
- Implemented: write-ahead Organizer journal and retriable partial Undo; atomic settings/history replacement; scheduled clean skips if foreground instance owns the mutex; Game Mode rollback attempts. Windows runtime verification remains required.
- Validate recovery after abrupt exit, destination conflicts, journal write failure, power-plan rollback, and scheduled job overlap.
- Implemented first visual/navigation redesign: Home, Clean, Performance, Storage, Applications, System Tools, Settings and About. All registered module routes mapped, bilingual search terms, compact sidebar menus, flatter global palette, responsive dashboard and Game Mode.
- Remaining UI work: visual runtime verification of every page, dialogues, popup layouts, keyboard focus and DPI/scale matrix.
- Review update workflow, manifests, executable metadata, MSIX package version, docs, build and distribution.

No runtime test results are claimed in this branch.

## Candidate preparation
Metadata and Store/standalone packaging version aligned to 5.0.0 / 5.0.0.0; release signing and Windows validation remain outstanding. Added Home quick-access buttons and bilingual update notes. No public release/submission has been made.

Windows CI workflow added for source compilation and isolated engine + WPF XAML smoke checks; it does not certify installation, UI appearance, elevation, or actual Microsoft Store submission.

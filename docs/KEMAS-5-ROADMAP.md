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
- File Organizer crash-safe journal and retriable partial Undo.
- Atomic settings, interprocess locking, Game Mode failure handling.
- Redesign information architecture: Home, Clean, Performance, Storage, Applications, System Tools, Settings. Search functions in both languages, responsive WPF layout at different DPI/scales, themes and reduced motion.
- Review update workflow, manifests, executable metadata, MSIX package version, docs, build and distribution.

No runtime test results are claimed in this branch.

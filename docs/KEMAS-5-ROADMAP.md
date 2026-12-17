# KEMAS 5.0.0 — development roadmap

Baseline: main 8fd0dda63ac827850002edce864f0dd317f51df4 (4.1.0).
Partner Center screenshot shows MSIX 4.1.0.0 x64; package/source equality is not verified.
Do not publish or merge until Windows runtime tests pass. Keep existing Store identity and update channel until release preparation.

## Phase 1 (implemented; further validation required)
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

Windows CI run 50118570614 (`6b8b2a3`) passed source compilation, 31 engine assertions, four theme/language XAML loads, actual window construction, layout measurement at 840/1200/1600 widths, quick access, page restoration, search index and compact sidebar. This does not establish visual quality, DPI correctness or end-to-end UAC.

## Candidate preparation
Metadata and Store/standalone packaging version aligned to 5.0.0 / 5.0.0.0. Standalone manifest starts asInvoker; admin operations request UAC on demand. Release signing, Store package installation and manual Windows validation remain outstanding. Added Home quick-access buttons and bilingual update notes. No public release/submission has been made.

Windows CI workflow added for source compilation and isolated engine + WPF shell smoke checks, and uploads an unsigned test executable and checksum after tests pass; it does not certify installation, UI appearance, elevation, or actual Microsoft Store submission.

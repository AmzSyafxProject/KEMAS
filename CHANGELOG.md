# Changelog

## 4.1.1 — 2026-12-21

### What changed
- **Home and everyday navigation:** a clear Scan PC action instead of empty CPU or health cards. Files, Storage and Recovery have quick access; specialist tools stay in All tools and search. The sidebar compacts and layouts reflow at narrower widths.
- **Cleaner:** scan first, then review selected items. Deep and optional system categories are not bulk-selected. Actions such as emptying the Recycle Bin require explicit review. Scheduled cleanup skips manual-only categories and leaves recent or locked temporary files untouched.
- **Store-only lock:** administrator-only actions show an animated diagonal stripe and a link to the official GitHub installer. Turning off animation leaves the stripe static. The Store build does not attempt an administrator restart.
- **Organizer and Recovery:** record file moves before they happen. A partial undo keeps the blocked entries for retry, without overwriting a newer file.
- **Reliability:** detect locked cleanup items, avoid following redirected folders, and save settings atomically with a backup. Standalone setup preserves the old executable during replacement and does not force-close KEMAS.
- **Update notes:** localized in English and Bahasa Melayu, with Store-specific guidance only in the Store edition.

### Ringkasan BM
Utama kini terus tunjuk langkah **Imbas PC → Semak fail**. Fail, Storan dan Pemulihan mudah dicapai; fungsi lain ada di **Semua alat**. Item pembersihan lanjutan dipilih secara manual. Jika Undo tersekat, baki fail masih boleh dicuba semula. Pengguna edisi Store nampak lock berjalur dan arahan ke installer GitHub untuk tindakan pentadbir.

### Verification and distribution
- Windows builds and automated checks cover file-move conflicts, retryable Undo, locked files, redirected folders, settings backup, and the Store lock states.
- The existing GitHub auto-updater requires the official executable, its SHA-256 checksum and the matching release signature. A source preview is not an automatic update.
- Microsoft Store publication is separate and requires Microsoft certification.

## 4.1.0
See the [published 4.1.0 release](https://github.com/AmzSyafxProject/KEMAS/releases/tag/v4.1.0).

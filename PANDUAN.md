# KEMAS 5.0.0 — Panduan build dan pengedaran

Status: development candidate. Jangan release sebelum build dan ujian Windows lulus.

## Edisi standalone
- Gunakan `build.sh` dengan Mono, mingw-w64 dan DLL rujukan WPF Windows yang diperlukan.
- Build menghasilkan KEMAS.exe, KEMAS-Setup.exe dan hash SHA-256.
- Auto-update memerlukan KEMAS.exe, KEMAS.exe.sha256 **dan** KEMAS.exe.sig yang ditandatangani dengan private release key (simpan di luar GitHub).
- Tetapkan KEMAS_SIGN_KEY kepada lokasi private key dalam persekitaran build; jangan commit key.
- Tandatangan Authenticode dan semak false positive sebelum release. RSA signature untuk auto-update tidak menggantikan Authenticode.

## Microsoft Store
- Gunakan `sh store/build-store.sh 5.0.0.0` atau versi yang sepadan dengan AppInfo.Version.
- Pakej mesti menggunakan executable asInvoker, bukan build standalone requireAdministrator.
- Kekalkan package identity/publisher yang berdaftar. Store mengurus update dan signing.
- runFullTrust tidak bermaksud elevated administrator. Jangan tambah allowElevation tanpa kelulusan Microsoft.
- Uji MSIX pada standard user sebelum hantar ke Partner Center; jangan overwrite submission 4.1.0.0 sehingga candidate lulus.

## Release gate
1. Sahkan metadata EXE, installer dan MSIX sepadan.
2. Uji Cleaner, Undo/Recovery, Game Mode, Auto Clean dan elevation dalam VM Windows.
3. Uji UI pada 100%, 125%, 150% dan 200% DPI, EN/BM, light/dark.
4. Semak hash dan signature sebelum publish.
5. Publish hanya selepas semakan manusia; branch development tidak dianggap release.

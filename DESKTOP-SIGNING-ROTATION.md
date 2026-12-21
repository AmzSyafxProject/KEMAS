# KEMAS desktop signing rotation (4.1.1)

The desktop updater still requires its existing checksum and RSA-3072/SHA-256 signature checks. Version 4.1.1 replaces the pinned public key; versions with the previous key must install the official desktop installer manually once. Future desktop updates use the new key. Microsoft Store users should update through the Store instead.

The signing key is kept under the owner's Windows account in the Windows CNG software key store. Do not upload private key material to GitHub, CI, chat, or storage shared with others. CI outputs an unsigned candidate and intentionally cannot publish a release. Verify build provenance and both SHA-256 sidecars. Sign KEMAS.exe on the signing device; verify the final signature against the pinned public key before publishing. The .sig is an updater signature, not Windows Authenticode.

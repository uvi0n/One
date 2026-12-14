# Bundled file sharing

One's original glass drag/drop panel stages the selected files. The first Blink action changes only the panel. **Create link** explicitly starts the loopback file service and the bundled Cloudflare Quick Tunnel. The selected files stay on the PC; anyone holding the generated URL can fetch them while One and the tunnel are running. **Stop sharing** ends both services. The link isn't automatically copied or opened.

`Build.ps1` stages a single `One.Blink` folder into fresh One publish output. Supply the reviewed Blink checkout and the cloudflared.exe from its hash-pinned distribution; no part of One downloads executables, discovers any installed Blink, or launches a separate UI. MSIX/Inno/zip must carry the complete folder and its third-party notices. The per-package hashes validate integrity, not authorship; final distribution itself must be authenticated. Missing/mismatched assets disable public sharing. Never stage unverified artifacts.

Blink upstream `uvi0n/Blink` has no root grant of redistribution rights as seen at the pinned commit. Only the rights holder may authorize repackaging the core and its artwork; record this before public release. The original Cloudflare license notice is included, but final redistribution must also review cloudflared's complete version-specific transitive notices. The built worker is managed-only, has no Rust payload, QR library, age or separate updater. It can try localhost.run with pinned SSH host verification if the primary tunnel cannot be verified. One's package update owns all bundled files. Cloudflare traffic, real transfer, installer upgrade, clean machine operation and signing are release QA gates; local input and hash tests do not meet those gates.


## Folders and large selections in One

One scans local folders before showing consent. It rejects links, network paths and
device paths, and does not walk outside the selected directories. Hidden files
inside selected folders are included; the confirmation says so. A folder, or a
list that exceeds the worker's direct-selection envelope, is copied into a single
temporary **stored ZIP64** with its original structure. The archive is removed when
sharing stops. This method requires free disk space for the archive. Single files
and direct batches continue to use Blink's existing ranged downloads. One no
longer closes a working link after one hour: the worker exits on stop, parent pipe
EOF, or tunnel failure. Public link holders can download until sharing stops;
independent tunnel limits still apply.
# BYO Streamline Manager (Windows x64)

An independent, MIT-licensed Windows x64 desktop utility for verifying and managing user-supplied (**Bring Your Own DLL**) NVIDIA-signed Streamline v2 and DLSS runtime DLLs in any target plugin directory (such as applications or viewers with BYO Streamline support, e.g., Wildfire).

> **Independence & Zero-Redistribution Notice**
>
> - This project is **100% independent** and is **not** affiliated with, endorsed by, or sponsored by NVIDIA Corporation or any target viewer project.
> - **Zero redistribution:** This repository and its releases **never** contain, bundle, host, or mirror any proprietary NVIDIA DLLs or SDK archives.
> - **No silent background downloads:** Network requests occur only when you explicitly open the GitHub download dialog, inspect the official NVIDIA GitHub URLs, and actively check the box acknowledging NVIDIA's license terms.

---

## Quick Start (3 Simple Steps)

1. **Choose where to install** — `Wildfire Beta` / `Wildfire Standard` are auto-detected, or choose any `Custom Folder...`.
2. **Confirm your NVIDIA graphics card** — auto-detects `GeForce RTX 40 / 50`, `GeForce RTX 20 / 30`, or `GeForce GTX 900 / 10 / 16`.
3. **Install official NVIDIA files** — click the blue **Download & Install Official Files from NVIDIA...** button, review the official NVIDIA GitHub URLs and license terms, check the consent box, and click **Download & Install** (or use the offline game scanner / local ZIP / local folder options).

Expand **Technical Details & Advanced** at the bottom of the window anytime to inspect all 10 whitelisted DLLs, exact file versions, PE64 architecture, Authenticode signer details, or customize individual feature checkboxes.

---

## Features

- **Generic target folder + quick presets:** Pick any local target folder, or jump to auto-detected BYO folders:
  - `%WILDFIRE_STREAMLINE_PLUGIN_DIR%` (when set)
  - `%LOCALAPPDATA%\WildfireOS_x64\plugins\streamline\` (Wildfire Beta)
  - `%LOCALAPPDATA%\Wildfire_x64\plugins\streamline\` (Wildfire Standard)
- **Three user-initiated sources:**
  1. **Local folder or ZIP archive (offline-friendly):** Scans a local folder or manually downloaded SDK `.zip` archive, prioritizing release x64 paths (`bin/x64/`, `lib/Windows_x86_64/rel/`) over `dev/` or `development/` folders.
  2. **Local game scanner (user-triggered):** Optionally scans installed Steam (`libraryfolders.vdf`), Epic Games Launcher manifests, GOG Galaxy, or custom folders for verified NVIDIA-signed DLLs and lets you pick which version to copy per DLL.
  3. **Direct NVIDIA GitHub Releases download:** Fetches directly from NVIDIA's official GitHub repositories only after explicit user consent:
     - Streamline v2 (`v2.14.x+`): https://github.com/NVIDIA-RTX/Streamline/releases
     - DLSS SR & Ray Reconstruction: https://github.com/NVIDIA/DLSS/releases
- **Simple GPU-based selection (with Advanced toggle):** Automatically suggests and lets you pick your NVIDIA GPU family (**GeForce RTX 40 / 50**, **GeForce RTX 20 / 30**, or **GeForce GTX 900 / 10 / 16**), while individual feature checkboxes stay neatly tucked inside a collapsible **Advanced** section (selecting Frame Generation automatically enforces Base + Reflex).
- **Clean uninstall:** Removes **only** the 10 whitelisted DLL filenames from the target folder without touching unrelated files.

---

## Strict 10-DLL Whitelist & Feature Groups

Only these 10 Windows x64 DLLs are ever managed (`sl_nvperf.dll` and `.json` override files are never copied; the UI warns if unexpected `.json` files are present in the target folder):

| Feature Group | Required DLLs | Typical GPU Requirement |
| --- | --- | --- |
| **Base (Always required)** | `sl.interposer.dll`, `sl.common.dll` | NVIDIA GeForce RTX |
| **DLSS Super Resolution & DLAA** | Base + `sl.dlss.dll`, `nvngx_dlss.dll` | RTX 20 / 30 / 40 / 50 |
| **DLSS Ray Reconstruction (RR)** | Base + `sl.dlss_d.dll`, `nvngx_dlssd.dll` | RTX 20 / 30 / 40 / 50 |
| **NVIDIA Reflex** | Base + `sl.reflex.dll`, `sl.pcl.dll` | GTX 900+ / RTX |
| **DLSS Frame Generation (FG)** | Base + `sl.dlss_g.dll`, `nvngx_dlssg.dll`, `sl.reflex.dll`, `sl.pcl.dll` | RTX 40 / 50 (+ Windows HAGS) |

---

## Security Verification (Verify-Before-Write)

Every candidate DLL is staged in an isolated temporary directory and verified **before** anything is written to the target folder:

1. **Exact filename whitelist:** Matches only the 10 canonical DLL filenames (rejects arbitrary DLLs, `sl_nvperf.dll`, `.json` files, path traversal, and Zip-Slip entries).
2. **No symlinks or reparse points:** Rejects symbolic links, directory junctions, and reparse points on source files, archive entries, target directories, and destination files.
3. **PE64 binary inspection (no `LoadLibrary`):** Parses PE headers safely in managed code to confirm `IMAGE_FILE_MACHINE_AMD64` (`0x8664`), PE32+ (`0x020B`), and `IMAGE_FILE_DLL` (`0x2000`).
4. **Windows Authenticode (`WinVerifyTrust`):** Verifies the trusted certificate chain and inspects the verified leaf signer certificate via structured X.500 RDN parsing to require exact Common Name `NVIDIA Corporation`.

---

## Project Structure

```text
├── LICENSE                            # MIT License
├── ByoStreamline.sln
├── src/
│   ├── ByoStreamline.Core/            # Pure logic, whitelist, PE64 & WinVerifyTrust verifier, importers, installer
│   └── ByoStreamline.App/             # .NET 10 WPF GUI (Windows 11 Fluent theme, MVVM)
└── tests/
    └── ByoStreamline.Core.Tests/      # xUnit security & catalog unit tests
```

---

## Building & Publishing

Requires the **.NET 10 SDK** on Windows x64.

### Build & run unit tests

```powershell
dotnet build ByoStreamline.sln -c Release
dotnet test ByoStreamline.sln -c Release
```

### Publish standalone single-file `.exe` (no .NET runtime required on user machine)

```powershell
dotnet publish src/ByoStreamline.App/ByoStreamline.App.csproj -p:PublishProfile=win-x64-singlefile
```

Output: `publish/win-x64-standalone/ByoStreamlineManager.exe`

### Publish lightweight framework-dependent single-file `.exe` (requires .NET 10 Desktop Runtime)

```powershell
dotnet publish src/ByoStreamline.App/ByoStreamline.App.csproj -p:PublishProfile=win-x64-fdd
```

Output: `publish/win-x64-fdd/ByoStreamlineManager.exe`

### Automated GitHub Actions CI & Releases

- Pushing or opening a pull request against `main` runs `.github/workflows/ci.yml` (zero-redistribution check, Release build, and full unit test suite).
- Pushing a version tag (e.g. `git tag v1.0.0 && git push origin v1.0.0`) runs `.github/workflows/release.yml`, which publishes both `win-x64` executables alongside `SHA256SUMS.txt` directly to GitHub Releases.

---

## License

This software is licensed under the [MIT License](LICENSE). Any NVIDIA runtime binaries you obtain yourself remain subject to NVIDIA's own license terms.

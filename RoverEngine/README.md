# Woju Rover Engine

Standalone Rust worker launched by the Woju MOD Fixer WPF application.

## Source of truth

The engine currently consumes Moonholder's `wuwa-mod-core` at the pinned upstream commit:

- Repository: https://github.com/Moonholder/Wuwa_Mod_Fixer
- Pinned revision: `c69f7157ba56abaf678df49db0d5adf550def34c`
- Upstream package version: 4.0.3
- License: GPL-3.0

The pinned upstream core is used as the implementation source; this wrapper filters the configuration to Rover profiles and disables unrelated optional fixes. Aero Eye Fix is intentionally disabled.

## Build

Install Rust stable, then run from the repository root:

```powershell
cargo build --release --manifest-path RoverEngine/Cargo.toml
```

Output:

```text
target/release/WojuRoverFix.exe
```

Copy the executable to:

```text
Engines/Rover/WojuRoverFix.exe
```

The WPF application's dedicated **Rover Fix** button launches this executable invisibly and streams its JSON event output into the existing log.

## Usage

```powershell
WojuRoverFix.exe --path "D:\\WWMI\\Mods\\Some Rover Mod"
WojuRoverFix.exe --path "D:\\WWMI\\Mods\\Some Rover Mod" --dry-run
```

The engine emits newline-delimited JSON event records and a final JSON report to stdout. Diagnostic logs are written to stderr.

## Important

This first integration stage establishes the Rust execution boundary and pinned upstream core. It must pass the Windows CI build and Rover regression tests before being distributed to users. Do not substitute the previous C# Rover pipeline as a silent fallback.


## Rover Aero Eyes modes

- `--aero-fix 0`: disabled.
- `--aero-fix 1`: replace the configured Rover Female component TexCoord data (the default used by WPF).
- `--aero-fix 2`: inject/bind the configured mirrored Aero Eyes texture asset.

The two Aero Eyes modes are alternative repair strategies in upstream Moonholder's `AeroFixer`; they are not run simultaneously. The WPF launcher selects mode 1 explicitly.

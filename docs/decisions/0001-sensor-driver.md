# ADR 0001: Sensor driver choice

**Status:** Accepted (conditional)
**Date:** 2026-08-11
**Spec reference:** §3.3, which required verifying driver signing status before committing.

## Context

No user-mode Windows API exposes CPU package temperature. Reading it requires MSR
and SMBus access through a ring0 driver. The spec flagged this as the single riskiest
dependency and required the current signing and blocklist status be confirmed before
committing to the stack.

The specific concern: the WinRing0 driver, historically used by
LibreHardwareMonitorLib, was added to Microsoft's Recommended Driver Block List and
is detected by Defender as `VulnerableDriver:WinNT/Winring0`.

## Findings

Verified 2026-08-11 against primary sources.

**WinRing0 is gone from LibreHardwareMonitor.** PR #1857 ("Swap WinRing0 to PawnIO",
merged 2025-09-16) replaced it. Release v0.9.5 (2026-01-07) was the first stable build
without it; the v0.9.6 source tree contains zero WinRing0 files. Versions ≤0.9.4 still
shipped `WinRing0x64.sys` and are affected.

**WinRing0 is comprehensively blocked.** Microsoft's blocklist policy 10.0.29545.0
(downloaded and inspected) contains 62 WinRing0 references, including a blanket
file-attribute rule matching `WinRing0.sys` for versions 0.0.0.0 through 2.0.0.0.
That rule catches every build ever made by internal filename, including re-signed
forks. There is no version of WinRing0 that can be shipped.

**PawnIO is clean.** Zero entries in the same blocklist. It is a fixed, signed kernel
driver hosting a Pawn VM; it exposes no raw MSR or port I/O to user mode, instead
loading signed bytecode modules that implement narrow validated operations.
LibreHardwareMonitorLib embeds those modules and drives them via `DeviceIoControl`.
Authenticode verification of an installed `PawnIO.sys` returns Valid, signed by
`CN=Microsoft Windows Hardware Compatibility Publisher, O=Microsoft Corporation`.

**Library status.** `LibreHardwareMonitorLib` 0.9.6, published 2026-02-14, targets
.NET Framework 4.7.2 / .NET Standard 2.0 / **.NET 8.0**. Actively maintained; commits
landing as recently as today. MPL-2.0, which is fine for a closed application.

**Elevation is required at runtime, not just at install.** PawnIO's INF sets the
device ACL to `D:P(A;;GA;;;SY)(A;;GA;;;BA)` — SYSTEM and Administrators only. Opening
the device from a non-elevated process fails with `ERROR_ACCESS_DENIED` even when the
driver is installed and running. The library ships no service and no IPC of any kind.

**The failure mode is silent.** With the driver missing or the process unelevated,
`PawnIo.Execute` returns zero-filled buffers, so sensors appear in the tree and read
0 or null rather than throwing.

## Decision

Adopt LibreHardwareMonitorLib 0.9.6 as the sensor source, in two tiers.

**Tier 1, driverless, always shipped, no elevation.** LibreHardwareMonitorLib with
ring0 disabled, plus performance counters. This yields more than expected:

- GPU temperature, load, VRAM, fan RPM and power draw, via the vendor user-mode APIs
  (NVAPI, ADLX, IGCL). No driver involved.
- CPU load and clock, memory, per-NIC throughput, disk activity and free space, battery.

Not available driverless: CPU package and core temperatures, motherboard fan RPM,
voltages, SMBus/RAM temperatures. `MSAcpi_ThermalZoneTemperature` is not a workaround;
it returns "Not supported" on typical desktop hardware (verified on this machine).

**Tier 2, opt-in, elevated.** A Windows service running as LocalSystem hosts the
library and talks to PawnIO; the non-elevated UI reads from it over a named pipe.
See [ADR 0002](0002-elevation-split.md) — the split is required for security reasons
independent of this decision. The installer runs the official `PawnIO_setup.exe`
(≥2.2.0) once, elevated.

The app must explicitly check `PawnIo.IsInstalled` and process elevation, and render
an actionable "requires the sensor service" state rather than displaying zeros.

## Consequences

A GPU-centric monitoring panel ships with zero elevation and zero driver. CPU package
temperature and motherboard fan RPM are exactly and only what tier 2 buys, which makes
the opt-in easy to explain to a user.

## Risks and what must stay true

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| PawnIO added to the blocklist | Low | High | Automate a quarterly check against `aka.ms/VulnerableDriverBlockList`; tier 1 keeps the app functional |
| PawnIO is single-maintainer (namazso) | Medium | Medium | Pin a known-good version; driver is GPL-2.0 so a community re-sign is possible but not guaranteed |
| Bundled PawnIO installer goes stale | Medium | High for affected users | Issue #2483 reports a boot loop on Win10 1809 with installer 2.1.0. Always ship ≥2.2.0; our Win10 21H2 floor already excludes 1809 |
| SuperIO regressions vs the WinRing0 era | Medium | Low–Medium | Issues #2088, #2064: some Nuvoton chips and old AMD families lost sensors at the swap. Treat motherboard sensors as best-effort |
| Silent zeros on misconfiguration | High — it is the default failure mode | Low if handled | Check `IsInstalled` + elevation explicitly and surface the state |

## Unconfirmed

PawnIO loading under HVCI / Memory Integrity **ON** was not positively demonstrated;
the test machine has it off. Evidence is indirect: no blocklist entry, and no
HVCI load-failure reports in either the LibreHardwareMonitor or PawnIO repositories.
Run a smoke test on a Memory-Integrity-ON VM before shipping tier 2.

Whether PawnIO's Microsoft signature came via the attestation track or full WHQL is
unknown — the certificate is identical for both, and it is functionally irrelevant for
driver loading.

## Sources

- github.com/LibreHardwareMonitor/LibreHardwareMonitor — PR #1857, releases v0.9.4/0.9.5/0.9.6, issues #566, #582, #984, #2064, #2088, #2363, #2364, #2379, #2483
- nuget.org/packages/LibreHardwareMonitorLib — 0.9.6, 2026-02-14
- aka.ms/VulnerableDriverBlockList — policy 10.0.29545.0, downloaded and inspected
- learn.microsoft.com — Microsoft recommended driver block rules
- pawnio.eu, github.com/namazso/PawnIO, github.com/namazso/PawnIO.Setup (2.2.0, 2026-03-15)
- hwinfo.com/licenses — free-tier shared memory is limited to 12 hours per run, so HWiNFO
  is viable only as an optional integration for users who own Pro, never as the primary path

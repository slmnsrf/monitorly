# ADR 0004 — Reading sensors from other monitoring tools

**Status:** Accepted, partially implemented
**Date:** 2026-08-12
**Supersedes nothing. Extends [ADR 0001](0001-sensor-driver.md).**

## Context

Two separate questions get asked as one — "does it work with AIDA64, CPU-Z, HWiNFO?"

1. **Coexistence.** Does Cutout break, or get broken by, those tools running at the same time?
2. **Integration.** Can Cutout read the sensors those tools have already read?

They have different answers.

## Coexistence — already handled, and mostly by construction

Low-level hardware access on Windows is serialised between monitoring tools by a set of
well-known named mutexes. Verified directly against the shipped assembly rather than assumed:
`LibreHardwareMonitorLib.dll` 0.9.6 contains the literals

```
Global\Access_ISABUS.HTP.Method
Global\Access_PCI
```

which is the same protocol AIDA64, HWiNFO, CPU-Z and Open Hardware Monitor use. Cutout
inherits that interop for free.

More importantly, **the unelevated host does not touch those buses at all.** `SensorProvider`
sets `IsMotherboardEnabled` and `IsControllerEnabled` from the ring0 gate, and that gate is
false whenever the process is not elevated — which is always, by
[ADR 0002](0002-elevation-split.md). In the default configuration Cutout reads performance
counters and driverless vendor GPU APIs, and contends with nothing.

Contention is therefore confined to the opt-in sensor service, which does hold those mutexes.
Both of its unbounded operations are now bounded — 4s for a sensor read, 10s for
`Computer.Open()` — so a bus held by another tool degrades Cutout instead of hanging it.

## Integration — AIDA64 shipped, HWiNFO not

### Why integrate at all

Cutout cannot read ring0 sensors unelevated, and the answer so far has been "install our
LocalSystem service". On a machine already running AIDA64, that read has already happened
in a privileged process that is offering the results. Taking them costs no driver, no
elevation and no second service — strictly better than the service for that user.

### AIDA64 — implemented

Format taken from FinalWire's own documentation (AIDA64 Engineer manual, *Shared Memory*):
a shared section named `AIDA64_SensorValues`, present in both the local and global namespace,
holding a **null-terminated `char*`** of XML-shaped tags that is *not* a well-formed XML
document — no root, no declaration, so an XML parser rejects it outright:

```
<temp><id>TCPU</id><label>CPU</label><value>35</value></temp>
<fan><id>FCPU</id><label>CPU</label><value>1430</value></fan>
<volt><id>VCPU</id><label>CPU Core</label><value>1.22</value></volt>
```

Three decisions worth recording:

- **Parse generically over the element name.** The vendor's figure shows `temp`, `fan` and
  `volt`; their registry-export figure additionally implies system (`S…`) and power (`P…`)
  ids. Rather than hard-code a category list assembled partly from inference, any element of
  that shape is accepted and the name becomes part of the address. Nothing is dropped for
  being unrecognised, and a category FinalWire adds later needs no code change.
- **Re-open the section on every poll.** AIDA64 recreates it on restart, and a cached
  mapping stays valid onto the dead section — never faulting, never updating. The panel
  would show the numbers from the moment AIDA64 was last closed, indefinitely, with nothing
  in the log. One extra handle per second removes the entire failure mode.
- **Absence is not a fault.** AIDA64 not running is the normal state on most machines.
  Raising a provider fault would put a permanent error badge in the tray for a data source
  the user never asked for. Absence surfaces through `Describe()` as an unavailable address
  carrying the reason and the fix — including the case that actually confuses people, which
  is AIDA64 running with Shared Memory switched off in Preferences.

### HWiNFO — deliberately not implemented

HWiNFO's `HWiNFO_SENS_SM2` layout is a packed C struct, and getting it right requires the
vendor's header. Every path to the official SDK is Cloudflare-blocked (`hwinfo.com/files/*`
returns 403 to both a direct fetch and a scraper), and the forum thread carrying it is
likewise blocked.

Reverse-engineered copies of the struct exist publicly. **Writing the parser against one of
those, or against recall, was rejected.** This codebase has been burned four times by
instruments and fixtures built from a plausible understanding rather than an authoritative
artifact — a `STATIC` window class that returned `HTTRANSPARENT` for every row including the
control, a CSP that blocked the attack script before it could run, a sandbox spike that
stopped injecting its payload after a refactor, and a `SetVisible` that short-circuited on a
cached flag. A binary struct parsed at the wrong offsets does not fail loudly; it produces
plausible numbers, which for a temperature readout is the worst available outcome.

If the SDK header becomes obtainable, HWiNFO is a small addition — the provider shape,
staleness handling and unavailability reporting are all already here. Note also from ADR 0001
that HWiNFO's free tier limits shared memory to 12 hours per run, so it can only ever be an
optional integration, never a primary path.

### CPU-Z, GPU-Z, MSI Afterburner — not applicable

CPU-Z exposes no sensor shared-memory export; its SDK is OEM-licensed and is a DLL for
embedding CPU-Z's own detection, not a sensor feed. It is a coexistence question only, and
that is answered above. GPU-Z and Afterburner do expose shared memory, but everything they
report that Cutout wants is already available driverless through the vendor GPU APIs, so
integrating them would add a dependency for no new data.

## Verification status

| | |
|---|---|
| Bus mutex interop | **Verified** — literals present in the shipped LHM assembly |
| Unelevated host takes no bus | **Verified** — ring0 gate drives motherboard/controller enable |
| AIDA64 format | **Vendor-documented** — FinalWire manual, transcribed verbatim |
| AIDA64 parser | **Tested** against the vendor's published example, 13 cases |
| AIDA64 shared-memory read | **Tested** through the real Win32 mapping APIs against a section the test owns, including the restart case and the read-past-terminator case; mutation-checked to confirm the tests fail when the reader is broken |
| AIDA64 integration, end to end | **Verified** against a stand-in producer — see below |
| AIDA64 against AIDA64 itself | **NOT verified** — not installed on the development machine |

### What the stand-in closed

`tools\Emulate-Aida64.ps1` writes the documented block into a section with the documented
name. It is deliberately not Cutout code: it is the other side of the contract, so the real
provider reads something it did not write, under its real default section names, through the
real fallback from the global to the local namespace.

With it running, on the actual panel:

- `--sensors` listed six addresses with correct labels, units and kinds, including `pwr`,
  a category the vendor's figure never showed — confirming the parser is genuinely generic
  over the element name rather than matching a hard-coded list
- the catalog went from 191 addresses to 196: the six sensors replaced the single
  `aida64:status` placeholder, and nothing was reported unavailable
- a widget bound to `aida64:temp.tcpu` rendered on the band and **followed the source**,
  reading 56 → 42 → 48 °C across successive probes rather than freezing on its first value
- stopping the producer dropped the catalog **once**, not once per poll, and rebuilt it with
  those six marked unavailable rather than removed — and the bound tile dimmed instead of
  presenting its last reading as current

That exercises the section names, the namespace fallback, the null terminator, the parser,
the provider inside the real hub, the catalog rebuild on a discovered address set, the
staleness path, and the tile rendering. Everything except AIDA64's own bytes.

### What is still open, precisely

Whether AIDA64 writes what its manual says. The format here is transcribed from FinalWire's
own figure, so the residual risk is that their documentation is wrong or stale — not that
Cutout misread it. Anyone with AIDA64 can close it in five minutes: enable Shared Memory
under Preferences → Hardware Monitoring → External Applications and run `--sensors`.

## Sources

- AIDA64 Engineer manual — *External Applications → Shared Memory*, and *→ Registry*
  (`documentation.help/AIDA64/sharedmemory.htm`, `.../registry.htm`), including the
  published example figures
- `LibreHardwareMonitorLib.dll` 0.9.6, `runtimes/win-x86/lib/net10.0` — string table
  inspected directly
- hwinfo.com/files — 403 on every SDK path attempted, 2026-08-12
- ADR 0001 for the HWiNFO free-tier 12-hour shared-memory limit

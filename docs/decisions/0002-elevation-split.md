# ADR 0002: The UI host never elevates

**Status:** Accepted
**Date:** 2026-08-11
**Spec reference:** Appendix B question 3, which framed this as an open UX question.

## Context

The spec listed elevation as an unresolved trade-off:

> Elevation at every launch, or a background service holding the driver with an
> unelevated UI talking to it over a named pipe? The service approach is better UX
> and more work.

Framed that way it reads as a convenience call that could reasonably go either way.

## Decision

**It is not a UX question. It is a security question, and it is decided.**

The host process renders user-authored HTML, CSS and JavaScript inside WebView2.
Widgets are downloaded, shared, and copied between machines. If the host runs
elevated, then arbitrary web content the user obtained from the internet executes
inside an elevated process. The renderer sandbox reduces but does not eliminate that
exposure, and it is not a property to depend on for a privilege boundary.

Therefore:

- `app.manifest` declares `requestedExecutionLevel level="asInvoker"`. This is
  load-bearing, not a default, and is commented as such in the manifest.
- Ring0 sensor access lives in a separate elevated sidecar or LocalSystem service that
  talks to the UI host over a named pipe. See [ADR 0001](0001-sensor-driver.md).
- Every non-sensor provider works unelevated. Only the sensor provider degrades, and
  it degrades to an actionable "requires the sensor service" state rather than an
  error or a display of zeros.

This also happens to be the better UX, which is a pleasant coincidence rather than
the reason.

## Consequences

- The sensor tier requires an installer. It cannot be a portable-exe feature.
- We build the IPC ourselves: LibreHardwareMonitorLib ships no service and no IPC.
  Roughly a few hundred lines, and the standard pattern for this class of application.
- The pipe is a privilege boundary. The service must validate every request, expose
  read-only sensor queries only, and never accept a path, command or script from the
  UI side.
- The default config ships with `providers.sensor.enabled = false`, so a fresh install
  is fully functional with no driver, no service and no elevation prompt.

## Alternatives rejected

**Elevate the whole app.** Simplest to build, and puts downloaded JavaScript in an
elevated process. Rejected outright.

**Elevate only on demand, in-process.** Windows has no mechanism to drop or acquire
privilege within a running process. Not possible.

**Ship no sensor support.** Tempting given how much the driverless tier covers
(see ADR 0001 — GPU temperature, load, VRAM, fan RPM and power all work unelevated),
but CPU package temperature is a headline feature of this category of application.
Deferred, not abandoned.

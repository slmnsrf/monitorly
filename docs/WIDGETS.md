# Writing a Cutout widget

A widget is a folder of HTML, CSS and JavaScript in `%AppData%\Cutout\widgets`. The host
serves it, pushes live values into it, and draws it in a composition-hosted WebView2 over a
genuinely transparent background.

There is no build step, no bundler and no framework. Drop a folder in, restart Cutout.

```
%AppData%\Cutout\widgets\
  my-widget\
    widget.json      manifest — required
    index.html       entry — required
    kit.css          copied in by the host on every scan
    kit.js           copied in by the host on every scan
```

The six bundled widgets (`meter`, `readout`, `sparkline`, `gauge`, `clock`, `text`) live in
the same folder and are readable, working examples. They are installed once on first run and
**never overwritten**, so you can edit them freely — your changes survive updates.

---

## The manifest

```jsonc
{
  "id": "disk-pressure",
  "name": "Disk Pressure",
  "version": "1.0.0",
  "entry": "index.html",
  "author": "you",

  // Data this widget expects. The user binds each name to a provider address.
  "inputs": {
    "value": { "type": "number", "required": true, "description": "Percentage used" }
  },

  // Drives the settings form and arrives as window.cutout.settings.
  "settings": {
    "label":         { "type": "string", "default": "Disk" },
    "warnAbove":     { "type": "number", "min": 0, "max": 100, "default": 80 },
    "criticalAbove": { "type": "number", "min": 0, "max": 100, "default": 95 }
  },

  // Ids and labels only — see "Actions" below.
  "actions": [
    { "id": "open-dashboard", "label": "Open dashboard" }
  ],

  "permissions": ["interactive", "actions"],
  "variants": ["full", "compact"]
}
```

A manifest is **untrusted input**. Every field is validated before use, and a widget is
rejected outright — with the reason in the log and in Settings → Widgets — if:

- `entry` resolves outside the widget folder (`../`, absolute paths, all of it)
- the folder contains a reparse point anywhere beneath it
- it requests a capability that does not exist
- an action id is not a simple identifier

Rejection is loud. A widget that silently does nothing is indistinguishable from a bug.

---

## The runtime

The host injects `window.cutout` into every widget document. This is the complete API — not
a subset, the whole thing:

```js
cutout.instanceId                  // this instance's id
cutout.settings                    // resolved settings object from config

cutout.onData(values => {})        // bound inputs produced new values
cutout.onStale(isStale => {})      // its source stopped updating
cutout.onSettingsChange(s => {})   // the user edited settings
cutout.onThemeChange(theme => {})  // the panel's template changed
cutout.onGesture(() => {})         // the user actually clicked me

cutout.reportLayout(rects)         // "these regions of me are clickable"
cutout.invokeAction(id)            // request one of my declared actions
cutout.log(...args)                // goes to the Cutout log, attributed to this instance
```

A minimal widget:

```html
<!doctype html>
<link rel="stylesheet" href="kit.css">
<div class="card"><span class="label"></span><span class="value">—</span></div>
<script src="kit.js"></script>
<script>
  document.querySelector('.label').textContent = cutout.settings.label ?? '';
  cutout.onData(v => {
    document.querySelector('.value').textContent = CutoutKit.format(v);
  });
</script>
```

### More than one input

`onData` receives an object keyed by the **input names from your manifest**, so a widget can
bind several addresses at once:

```jsonc
"inputs": {
  "value": "http:weather.temp",
  "code":  "http:weather.code",
  "wind":  "http:weather.wind"
}
```

```js
cutout.onData(v => {
  if (v.value != null) temp.textContent = CutoutKit.format(v.value);
  if (v.code  != null) setScene(v.code);
});
```

Only the inputs that changed are present in a given push, so **merge rather than replace** —
a slow-moving value will not be repeated on every tick. `onStale` is keyed the same way.

### Themes

`cutout.onThemeChange(theme)` fires once when the widget loads and again whenever the user
switches template. Pass it to `CutoutKit.applyTheme` and your CSS custom properties follow
the panel. A widget frame is cross-origin, so it cannot inherit the shell's variables — this
message is the only way the theme arrives.

`kit.js` (`window.CutoutKit`) is pure convenience — `format`, `threshold`, `fraction`,
`applyTheme`, and `interactive(card, onClick)`, which wires hover/press classes and reports
the card's rect for you. A widget that ignores the kit entirely behaves identically; nothing
in it is security-relevant, because every capability it touches is re-checked host-side.

---

## Being clickable

The band is click-through everywhere the host has not been told a widget lives, so clicks
aimed at the desktop pass through the gaps. To become clickable, report your rects:

```js
const report = () => {
  const r = card.getBoundingClientRect();
  cutout.reportLayout([{ x: r.x, y: r.y, width: r.width, height: r.height }]);
};
new ResizeObserver(report).observe(document.body);
report();
```

Rects are relative to your own box, and the host clamps every one to your cell — a rect
claiming the whole band becomes a rect claiming your cell. Re-report whenever your layout
changes.

**A report replaces your previous rects entirely.** `cutout.reportLayout([])` — or
`cutout.reportLayout()` — says "I am no longer clickable" and clears them. This matters: if
you remove a button and do not re-report, the host keeps capturing clicks over empty space.

Requires the `interactive` permission.

### Right-click is the host's

Right-clicking a widget opens Cutout's own contextual menu — value, source address, update
age, copy, template, hide, settings. Right-button events are not forwarded to your document,
so do not bind to them. The primary click is yours.

---

## Actions

A widget can offer actions, and **cannot decide what they do.**

The manifest declares ids and labels. What an id means lives in the user's own config, per
instance:

```jsonc
{
  "widgetId": "disk-pressure",
  "instanceId": "ssd",
  "inputs": { "value": "system:disk.c.used-percent" },
  "actions": {
    "open-dashboard": "https://grafana.local/d/disks",
    "refresh":        "cutout:reload"
  }
}
```

An id with no entry there does nothing at all. That is the design, not a gap.

To invoke one you need a **gesture token**, which the host offers only after a click it
injected itself, at a rect it resolved itself. `onGesture` fires when that happens, and the
runtime holds the token for you:

```js
cutout.onGesture(() => cutout.invokeAction('open-dashboard'));
```

Tokens are cryptographically random, single-use, bound to your instance, and expire after
ten seconds. A widget cannot mint one, cannot reuse one, cannot use another widget's, and
therefore cannot fire a bound action from a timer — unattended and forever — which is the
failure that provenance checks alone do not prevent. Calling `invokeAction` without a live
token is refused and logged.

Requires the `actions` permission.

### What a binding may be

Deliberately closed:

| Binding | Effect |
|---|---|
| `https://…`, `http://…` | Opens in the default browser |
| `shell:<command>` | Runs a command line — **only after the user allows it**, see below |
| `cutout:settings` | Opens the settings window |
| `cutout:next-template` | Cycles the panel's template |
| `cutout:hide-widget` | Removes the invoking widget from the panel |
| `cutout:reload` | Re-reads config from disk |
| `cutout:pause` | Toggles the paused state |

Everything else is refused **when the config loads**, not when the click happens, so a bad
binding fails the file with a message rather than failing silently under the user's finger.

`file:`, UNC paths and custom protocol handlers (`ms-msdt:`, `search-ms:`, `javascript:`)
are rejected: an "open a link" feature that accepts arbitrary schemes is an
arbitrary-protocol-handler primitive, which is how several real Windows exploits worked.
So are `cmd:`, `script:`, `powershell:`, `exec:` and friends — `shell:` is the single door,
because it is the only one behind the approval gate.

### Commands, and why they start switched off

```jsonc
"actions": { "sync": "shell:git -C C:\\work\\repo pull" }
```

**Being in config is not permission to run.** Config is a file people copy from templates
and forum posts, and a widget can ask for any action its manifest declares — so a
helpful-looking binding in a shared config would otherwise be arbitrary code execution one
click after installing a widget.

A `shell:` binding is therefore inert until the user allows it in **Settings → Commands**,
which shows the command in full, wrapped rather than truncated, and asks again before
allowing it. Invoking an unapproved binding is refused and says so in the tray, because a
click that silently does nothing is indistinguishable from a broken widget.

Approval is bound to the exact command in the exact place. Editing the command withdraws it;
so does moving it to another widget or renaming the action. Approvals for bindings that no
longer exist in config are dropped rather than lingering.

Commands run as you, unelevated, via `cmd /c` — pipes and redirection work. The UI host
never elevates and never will ([ADR 0002](decisions/0002-elevation-split.md)).

---

## The sandbox

Each widget **instance** gets its own origin (`w-<instanceId>.invalid`), so two copies of
the same widget are cross-origin to each other, to the shell, and to everything else — and
land in separate renderer processes.

Verified by attacking it. A hostile test widget cannot:

- `fetch`, `XMLHttpRequest`, `EventSource` or `WebSocket` anywhere
- read files outside its folder, by any spelling of the path
- register a service worker
- navigate the frame away
- invoke an action it did not declare
- forge, replay or steal a gesture token
- claim interactive area outside its own cell

There is deliberately **no** network, filesystem, shell or clipboard capability available to
a widget. Those are not things this tier can be granted. If one is ever needed it becomes a
separate enumerated capability with a real gate behind it — a capability with no enforcement
point is theatre.

### Capabilities and consent

Both capabilities are granted by the widget being present in the widgets folder. There is no
prompt, and that is a deliberate, narrow position rather than an omission:

- `interactive` is inert on its own — it lets a widget make **its own cell** clickable and
  grants no data access.
- `actions` is inert until the user writes a binding into their own config. That binding is
  the consent, and it is an explicit act in a file the user owns.

Anything that could act before that second step would need a real consent surface first.

---

## Debugging

```powershell
Cutout.exe --console          # log to a console as well as the file
Cutout.exe --verbose          # include debug and trace
```

`cutout.log(...)` from a widget appears in the Cutout log attributed to your instance and
capped in length. Rejected widgets are listed with the reason in Settings → Widgets.

Address metadata fills itself in: bind to `sensor:gpu.gpu-core.temperature` and the label,
unit `°C` and a sensible meter range arrive without you configuring them. An address nothing
on the machine provides renders as unavailable **with a reason** rather than a blank tile.

`Cutout.exe --sensors` lists every address readable on this machine, which is the fastest way
to find something to bind to.

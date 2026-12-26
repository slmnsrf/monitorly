# Writing a widget

Every cell on the band is a small web page. There is no build step, no framework and no
package to install — a folder, a manifest and an `index.html` is a working widget.

```
%AppData%\Cutout\widgets\my-widget\
├── widget.json     name, inputs, settings, permissions
├── index.html
└── widget.js
```

```js
cutout.onData(d => {
  document.getElementById('value').textContent = d.value;
});
```

Drop the folder in, open **Settings → Widgets → Rescan**, and it is in the library.

## The manifest

`widget.json` declares what the widget reads and what the user can configure:

```jsonc
{
  "id": "my-widget",              // must match the folder name
  "name": "My widget",
  "version": "1.0.0",
  "description": "One line saying what it draws. This is what the library shows.",
  "entry": "index.html",
  "permissions": ["interactive"], // deny by default; ask for nothing you do not use
  "presentation": true,           // true if it can draw *any* value, so it appears in "Draws as"
  "inputs":   { "value": { "type": "number", "required": true } },
  "settings": { "label": { "type": "string" } }
}
```

`presentation` is the difference between a widget that draws whatever value it is handed —
a meter, a gauge, a sparkline — and one that is its own subject, like the weather. Only the
first kind is offered as a cell's **Draws as**.

## The runtime

The host injects `cutout` into every widget:

```js
cutout.instanceId            // this cell's id
cutout.settings              // resolved settings, with label and unit filled in for you
cutout.onData(fn)            // values, keyed by input name
cutout.onStale(fn)           // a source stopped answering
cutout.onSettingsChange(fn)  // settings resolved or edited
cutout.onThemeChange(fn)     // the template changed
cutout.reportLayout(rects)   // where this widget wants to be clickable
cutout.onGesture(fn)         // the user actually clicked
cutout.invokeAction(id)      // run an action the user bound in their own config
cutout.log(...)              // reaches the host log
```

`CutoutKit` sits on top with the things every widget ended up needing anyway:
`bindSettings`, `details`, `format`, `threshold`, `fraction`, `applyTheme`, `interactive`.

**The host pushes data in; a widget never fetches anything itself.** Each one runs on its
own synthetic origin, so widgets are mutually untrusted and land in separate renderer
processes. A widget cannot reach the network, the filesystem, the shell or the clipboard,
and there is no capability that grants any of them.

A widget can *offer* actions by id, but it can never bind one to a command — that binding
lives only in the user's own config, and the user has to approve it. Otherwise installing a
widget from the internet would be arbitrary code execution on first click.

**The band draws 30 times a second, whatever the monitor does.** The host paces
`requestAnimationFrame`, CSS animations and transitions in every widget, so there is nothing to
throttle yourself. Move things by elapsed time, not by a fixed amount per frame.

## Start from one that works

The ten in [`widgets/`](../widgets/) are the reference implementations: `readout`, `meter`,
`gauge`, `sparkline`, `text`, `clock`, `weather`, `usage`, `media` and `animation`. Copy the
closest one and edit it.

Edits to a bundled widget survive upgrades. Monitorly records a hash of every file it ships,
so a file you changed is left alone and the log says so; delete it to take the bundled
version again.

---

# Custom values

Anything that returns JSON can become a value on the band. In `config.json`:

```jsonc
"providers": { "http": { "sources": {
  "ci": {
    "url": "https://api.example.com/builds/latest",
    "intervalMs": 60000,
    "extract": { "queue": "$.queue.length" },
    "values":  { "queue": { "label": "Build queue", "kind": "Number" } }
  }
}}}
```

`http:ci.queue` is now selectable anywhere a built-in sensor is — on the **Data**
destination, in a cell's value picker, and as an input to any widget.

`extract` maps an output name to a path into the response. `values` is optional and only
affects presentation: without it the value still appears, named after its key and treated as
a number. `kind` accepts any of `Number`, `Percentage`, `Temperature`, `Bytes`, `Megabytes`,
`Gigabytes`, `Watts`, `Volts`, `Amps`, `Megahertz`, `Rpm`, `Duration`, `Text`, `Timestamp` —
it decides the unit, the default range and how the number is formatted.

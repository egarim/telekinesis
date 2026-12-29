# Driving an app that describes itself (the app bridge)

Some UI kits draw their own pixels and tell the platform's accessibility little or nothing. Uno Platform on iOS is one:
the simulator reports a single "Application" element for the whole app. For those, the app itself can answer the three
questions Telekinesis asks, on a local port, and Telekinesis drives it the same way on every target. It also works on a
machine whose screen is locked, where the desktop's own accessibility gives no windows.

```bash
TELEKINESIS_BRIDGE=17777 telekinesis doctor        # a port on 127.0.0.1, or a full address
TELEKINESIS_BRIDGE=17777 telekinesis click "Customers" --app app --enable-actions
TELEKINESIS_BRIDGE=17777 telekinesis assert --name "Deactivate" --app app
TELEKINESIS_BRIDGE=17777 telekinesis check --app app
```

The application id is always `app`: one bridge is one app.

## What the app must answer

| Request | Answer |
|---|---|
| `GET /tree` | A JSON array, in reading order, of `{ "id": 0, "role": "Button", "name": "Customers", "value": null, "enabled": true, "x": 0, "y": 0, "w": 0, "h": 0 }`. `role` is a name of `AccessibleRole` (`Button`, `Edit`, `Text`, `CheckBox`, `ComboBox`, `MenuItem`, …). Open popups and menus are part of the list. |
| `POST /invoke?id=<id>` | Presses it. `{ "ok": true }`, or `{ "ok": false, "error": "..." }`; `"error": "stale"` when the id is not on screen any more. |
| `POST /text?id=<id>` with the text as the body | Replaces the text of a text box. Same answers. |

The app listens on 127.0.0.1 only and only when asked to (the Uno kit: the environment variable `TELEKINESIS_BRIDGE=<port>`
given to the app). It is a way in for anything on the machine: never on in a build people use.

- iOS simulator: it shares the Mac's localhost. Start the app with `SIMCTL_CHILD_TELEKINESIS_BRIDGE=17778 xcrun simctl launch <device> <bundle id>`.
- Android: forward the port, `adb forward tcp:17777 tcp:17777`. (For Android there is also [the adb backend](RUNNING-ON-ANDROID.md), which needs nothing from the app.)

- iPhone or iPad on a cable: start the app with `xcrun devicectl device process launch --device <udid> -e '{"TELEKINESIS_BRIDGE":"17779"}' <bundle id>`
  and carry the port over USB with a usbmuxd port forwarder.

## What is proven working

With one Uno Platform app, 2026-12-28 and 29. The same scenario file ran on each device:

| Where | Result |
|---|---|
| Mac desktop | the scenario passes; `click`, `check` |
| Pixel 7 (`adb forward`) | the scenario passes, 5 of 5 |
| iPhone XR (over USB) | 10 of 13; in the other 3 the app stopped answering |
| Windows, Linux desktop | not run through the bridge |

## Limits

- An id is good only while its element is on screen: ask again after anything changes. An app should give each element an id that
  no other element gets later; a place in the list lets a redraw make you press the wrong control.
- No events (`wait-for` only waits), no keyboard, no pointer, no right click, no numeric values.
- One flat list under one window: `--depth` changes nothing.
- A debug build of an Uno app also lists Uno's own diagnostics button, which has no name; `check` reports it.

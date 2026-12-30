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
| `GET /tree` | A JSON array, in reading order, of `{ "id": 0, "role": "Button", "name": "Customers", "value": null, "enabled": true, "x": 0, "y": 0, "w": 0, "h": 0 }`. Where the app holds text it does not tell, `value` is null (and a secret text's `name` empty) and `"withheld"` is `"private"` (with a `"length"` if it likes) or `"secret"`. `role` is a name of `AccessibleRole` (`Button`, `Edit`, `Text`, `CheckBox`, `ComboBox`, `MenuItem`, …). Open popups and menus are part of the list. |
| `POST /invoke?id=<id>` | Presses it. `{ "ok": true }`, or `{ "ok": false, "error": "..." }`; `"error": "stale"` when the id is not on screen any more. |
| `GET /events?since=<place>&wait=<ms>&quiet=<ms>` | Optional. What happened after a place: `{ "next": "<place>", "missed": false, "settled": true, "events": [ … ] }`. See below. |
| `POST /text?id=<id>` with the text as the body | Replaces the text of a text box. Same answers. |

## What happened since

Reading the screen twice loses what came and went in between: a "Saved" that shows for two seconds, a dialog that closed by
itself. An app that keeps a record answers `GET /events`:

```bash
telekinesis events                                        # {"Next":"3f9c21ab:57", …}: where the record is now
telekinesis click "Save" --app app --enable-actions
telekinesis events --since 3f9c21ab:57 --wait 5000        # what the press did, once the screen stands still
```

For an agent it is the tool `what_happened`. Ask for the place **before** the action.

An event is `{ "seq": 58, "at": "<ISO time>", "kind": "appeared" | "gone" | "changed", "id": 12, "role": "Text", "name": "Saved", "enabled": true }`;
a change also says `"what": ["value"]` (name, value, enabled).

- `next` is opaque, and good for one run of the app. The app keeps a bounded number of events; when the place is older than
  that, or from another run, `missed` is true and the list is not whole: read the screen.
- `wait` holds the answer back until something happened **and** nothing followed for `quiet` ms, or the time is over.
  `settled` says the screen has stood still for `quiet` ms, whichever ended the wait: with no events, nothing happened. An app that
  is stuck must not count as quiet. The tool and the command ask for 300 ms when not told.
- With no `since` there are no events, only `next`.

## Text that is not told

A record is kept, and copied into logs and model prompts, so the app takes text out **before** it goes in the record:

| Level | What is told | For |
|---|---|---|
| private, the default | that it changed, and its length | everything nobody marked |
| open | the text | a run on invented data, switched on by the developer |
| secret | that it changed | passwords, keys; no setting may open it |

A name is told when it is one of the app's own words ("Saved"); otherwise `name` is null, with `nameLength` where it is private.
This covers what the app tells. `GET /tree` still names what is written on the screen, or nothing could be found, and a
picture or another program that reads the screen shows what a person sees.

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
- No keyboard, no pointer, no right click, no numeric values.
- One flat list under one window: `--depth` changes nothing.
- A debug build of an Uno app also lists Uno's own diagnostics button, which has no name; `check` reports it.

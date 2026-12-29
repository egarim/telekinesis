# Running against Android

Telekinesis can drive an Android emulator or a phone from any host that has `adb`. The tree is what `uiautomator dump`
reports, which is the tree TalkBack reads; every action is input injection (`adb shell input`).

```bash
export TELEKINESIS_ANDROID=1          # the only attached device; or a serial from `adb devices`
telekinesis doctor
telekinesis apps                      # the application in front
telekinesis snapshot --app com.example.app
telekinesis click "Customers" --app com.example.app --enable-actions
telekinesis set-text "Edit:Name" "Ana" --app com.example.app --enable-actions
telekinesis press back --enable-actions
telekinesis assert --name "3 records" --app com.example.app
```

An application's id is its package name. A phone needs USB debugging on and this computer allowed on it.

## What is proven working

On 2026-12-28, an Android 14 emulator (arm64) with an Uno Platform app (Skia), from macOS:
`doctor`, `apps`, `snapshot`, `find`, `read`, `check` (17 of 17 controls named), `click` by name, `click-at`,
`set-text` (the text arrived in the field), `press back`, `assert`.

The same day, a Pixel 7 (Android 17) attached to another Mac, reached by forwarding that Mac's adb server
(`ssh -L 15037:127.0.0.1:5037 other-mac`, then `ANDROID_ADB_SERVER_PORT=15037`): `snapshot`, `click` by name, `press back`,
`assert`, `check`.

Not run yet: `tree` at depth, `invoke`, `type`, a long press (`click --button right`), the MCP server.

## Limits

They are uiautomator's, and the backend says so in its errors instead of guessing:

- **Only the application in front is listed.**
- **The screen cannot be listed while a text box has the focus** in some apps: uiautomator waits for the screen to
  stop changing ("could not get idle state"), and a blinking cursor never lets it. Move the focus away (`press back`
  hides the keyboard but may keep the focus; tapping another control does it), then ask again. Lifting this needs a
  helper on the device (an accessibility service or an instrumentation), which this backend does not install.
- **Open menus and dialogs of some toolkits are not in the tree** (seen with Uno's popups): they can be tapped with
  `click-at` but not found by name.
- **An element's id is its place in the listing** ("0.2.1"), so it goes stale when the screen changes: query again.
- **No events**: `WaitForEventAsync` waits the time out and reports none. Use `assert`, which re-reads.
- **`type` and `set-text` take ASCII only** (`adb shell input text`), and not a `%` followed by an `s`.
- **`set-text` can fail after typing.** It selects all with ctrl+A, which needs Android 13 or later and which some toolkits
  ignore (seen with Uno 6), so the text is added to what was there. It reads the box back and fails when the box holds
  something else or cannot be read: look at the box before going on.
- **A value cannot be set** on a slider; no screen capture through this backend yet.
- iOS is not covered: it needs Apple's own test tooling.

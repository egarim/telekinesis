---
name: usable-by-everyone
description: Repair an existing app so that people who use a screen reader, a keyboard or their voice, and agents, can use all of it. Finds controls without a name, cards only a pointer can press and pictures nobody can be told about, fixes them in the source, and proves it in the running app. Use for WinUI and Uno Platform (XAML) apps; the check also works on any running desktop app.
---

# Make an existing app usable by everyone

One tree serves a screen reader, voice control and an agent. Fix that tree in the app itself. Do not add a second
route for agents (an API, an MCP server, a hidden command): it helps nobody else and it drifts.

## 1. Measure first

Start the app, go to each page, and keep the output. It is the "before".

```
telekinesis check --app "<app>"            # one screen: names missing, cards that are not controls, names used twice
dotnet add App.csproj package Telekinesis.AccessCheck --prerelease      # once; adds nothing to the app itself
dotnet build App.csproj -t:Rebuild
```

The build gives file and line (ACCESS001-003). Before the package is on NuGet, make it with
`scripts/pack-access-check.sh` in the Telekinesis repository and add that folder as a package source. The two see different things: the build
sees every page, also those you did not open; the running check sees what styles and toolkits produce, such as a back
button. Use both.

## 2. Repair

| Found | Do |
| --- | --- |
| ACCESS001 / no-name | `AutomationProperties.Name`. Say what it does, not what it looks like: "Share", not "arrow icon". |
| the same, inside a `DataTemplate` | Bind it, with the item in it: "Favorite: Avocado Toast". Ten times "Favorite" helps nobody. |
| a toggle | Name the thing, not the state ("Favorite", not "Remove favorite"): the state is reported by itself. |
| ACCESS002 / card-not-a-control | Make the template's root a `Button` whose style only shows its content, with the item's name. **Move** the navigation or command from the list to the button; with both, it can run twice. |
| same-name | Say which one in the accessible name and keep the visible words first: "View all" becomes "View all trending". |
| picture-no-name | Name what it shows. Only decoration, or its words are beside it: `AutomationProperties.AccessibilityView="Raw"`. |
| a nameless button from a style or toolkit | Set the name in that style, once. |

- The app must look the same. Compare pictures from before and after.
- Use the app's own words, and its resource files (`x:Uid`) when it is translated.
- A suggestion in a warning comes from the command or page name. Read it before you use it.
- Something that deletes, pays or sends needs a confirmation in the app: see `docs/MEDIUM.md`.
- Never name something you do not understand. Ask, or leave it on the list.

## 3. Prove it

A clean build does not show that a card still opens. For every page you changed:

```
telekinesis check --app "<app>"                                   # 0 errors
telekinesis invoke "Button:<name>" --app "<app>" --enable-actions   # press it, then look at the page that opened
```

Also go through one page with the Tab and Enter keys, and one with a real screen reader if there is one.

Report the numbers before and after, what you pressed, and what is still open. "0 errors" means that everything has a
name; whether the names are good is for a person to say.

## 4. Keep it

Run the build check in CI. `-warnaserror:ACCESS001,ACCESS002` stops a new gap.

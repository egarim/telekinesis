# Telekinesis.AccessCheck

Build warnings for WinUI and Uno Platform apps (XAML): which controls have no name. Without a name, a screen reader has
nothing to say, a voice has nothing to ask for, and an agent has nothing to press.

```
dotnet add package Telekinesis.AccessCheck --prerelease
dotnet build
```

```
MainPage.xaml(12,10): warning ACCESS001: Button has no accessible name: nobody can ask for it by name; it looks like "Save"
```

| | |
| --- | --- |
| ACCESS001 | A button without a name. Add `AutomationProperties.Name`. |
| ACCESS002 | A card that reacts to a tap but is not a control. Put it in a `Button` with a name. |
| ACCESS003 | A picture without a name (information, not a warning). |

**A new project:** make the first two errors, so a gap never gets in.

```xml
<WarningsAsErrors>$(WarningsAsErrors);ACCESS001;ACCESS002</WarningsAsErrors>
```

**An existing project:** leave them as warnings, repair one page at a time, then make them errors. `skill/SKILL.md` in this
package teaches a coding agent how.

It suggests, it never changes your files: these are words that people will hear. It adds nothing to the app. No warnings
means that every control the check knows has a name. Whether they are good names is for a person to say.

**Licence:** MIT, also for commercial use. Copyright (c) 2026 Jose Ojeda.

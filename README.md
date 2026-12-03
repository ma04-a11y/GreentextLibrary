# Greentext Library

A Windows app for keeping and reading saved greentext `.txt` files.

**Run:** `publish\GreentextLibrary.exe` (needs the .NET 9 Desktop Runtime, already on this PC).

## What it does
- Lines starting with `>` render green; `>>12345678` and `>>>/board/` render as quote links.
- Stories are shown as a chain of posts, split at 4chan's 2,000-character post limit. Splits fall between lines
  (only a single line over 2,000 characters gets cut, at a space). Each post's header shows its number: `No.1`, `No.2`, …
  The editor shows the character and post count as you type.
- Library = one folder (default `Documents\Greentexts`), including subfolders. Change it with **Library folder…**.
- **Import…** or drag `.txt` files / whole folders onto the window. Files are *copied* in, so the originals stay where they were.
- **New from clipboard** (Ctrl+N): paste a greentext from a thread and save it as a new file, with a live preview.
  Dragging selected text from a browser onto the window does the same.
- Search looks inside every file (titles, text, tags). Use `"quoted phrases"` and `tag:name`.
- **Edit** (Ctrl+E) changes the text, title, poster name (blank = Anonymous) and post date. Dates can be typed
  4chan-style (`12/01/26(Tue)23:42:44`), ISO-style (`2026-12-01 23:42`) or in your PC's own format.
  Changing only the name or date leaves the .txt file itself untouched.
- Titles can use any characters, including ones Windows blocks in file names (`> : ? " / \ * < > |`).
  The file gets a safe name (blocked characters become `_`) and the real title is stored in `.greentextlib.json`.
  Stories inside `.tar.xz` archives can be retitled the same way.
- **Remembers where you stopped.** Scroll partway through a story, switch to another one or close the app, and it
  opens again at the same line ("Picked up where you left off" in the status bar). The list shows "read N%" for
  unfinished stories. Reaching the end, or scrolling back to the top, clears the spot. Use the "In progress" filter
  to find unfinished stories.
- **Bookmarks.** Right-click any line and choose "Bookmark line N", or press Ctrl+B to bookmark the line at the top of
  the view. Bookmarked lines are highlighted with ⚑. The **⚑ Bookmarks** button lists them, so you can jump to one,
  bookmark the top line or remove them all. Right-click a bookmarked line again to remove it. The "Bookmarked" filter
  shows stories that have any. If you edit a story, each bookmark follows its line's text.
- Favorites, tags, read/unread state, reading position, bookmarks, titles, names and dates are saved in `.greentextlib.json` inside the library folder.
  Entries for files that no longer exist are removed on each rescan. This is skipped if the folder is missing or empty,
  and files that exist but couldn't be read keep their entries. Renaming or moving a file outside the app counts as
  removing it, so its favorites/tags are dropped.
- Reads **xz-compressed** greentexts: single files (`story.txt.xz` or `story.xz`) and archives (`stories.tar.xz` / `.txz`),
  where each `.txt` inside shows up under a folder named after the archive. Compressed text is read-only
  (the xz library used, SharpCompress, can't write xz), but favorites, tags, author and date work on everything.
  Single `.xz` files can be renamed or deleted; stories inside an archive can't.
- Handles UTF-8, UTF-16 and old Windows-1252 files, and text saved from HTML (`&gt;`, `<br>`).
- Blue / Tan / Dark themes; text size with A−/A+ or Ctrl+mouse wheel.

## Shortcuts
| Key | Action |
|---|---|
| Ctrl+F | Search |
| Ctrl+R | Random greentext |
| Ctrl+N | New from clipboard |
| Ctrl+O | Import files |
| Ctrl+D | Toggle favorite |
| Ctrl+E | Edit |
| Ctrl+B | Bookmark / un-bookmark the line at the top of the view |
| F2 | Rename |
| Del | Move to Recycle Bin (when the list has focus) |
| Ctrl+= / Ctrl+− / Ctrl+0 | Text size |
| F5 | Rescan the folder |

## Build
```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```
That makes a small exe in `publish\` that needs the .NET 9 Desktop Runtime installed.

For a standalone exe that runs on any 64-bit Windows 10/11 PC without installing anything (about 34 MB):
```powershell
dotnet publish -p:PublishProfile=Standalone
```
The output is `standalone\GreentextLibrary.exe`. The settings live in `Properties\PublishProfiles\Standalone.pubxml`.
They trim the unused parts of the .NET runtime (WPF and the app's own code stay whole) and leave out translated framework
messages. Microsoft doesn't officially support trimming WPF apps, so after changing the code, test the standalone
build, especially the folder picker, clipboard, editor and .xz reading.

## Installer (for sharing)
```powershell
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```
This builds `installer\Output\GreentextLibrary-Setup-<version>.exe` (about 23 MB). It needs
[Inno Setup 6](https://jrsoftware.org/isinfo.php) on the PC that builds it. People who install the app need nothing else.
The version number comes from `<Version>` in `GreentextLibrary.csproj`.

- By default it installs for the current user, in `%LOCALAPPDATA%\Programs\Greentext Library`, with no admin prompt.
  "Install for all users" installs to Program Files instead.
- It adds a Start menu shortcut and an optional desktop icon, and appears in Settings → Apps for uninstalling.
- Running a newer setup over an old one upgrades it in place. Keep the `AppId` in `installer\GreentextLibrary.iss`
  the same forever, or the new version installs as a second app.
- If the app is open, Setup and Uninstall ask the user to close it first (the app holds the `GreentextLibrary.Running`
  mutex while it runs).
- Uninstalling removes only the program. Stories, `.greentextlib.json` files and settings stay.
- The setup isn't code-signed, so Windows SmartScreen will say "Windows protected your PC" the first time someone runs
  it. They click **More info → Run anyway**. Only a paid code-signing certificate makes that warning go away.

## License
GPL-3.0. See [LICENSE](LICENSE).

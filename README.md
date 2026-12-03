# Greentext Library

A Windows app for keeping and reading your saved greentexts. Drop in your `.txt` files (or `.xz` archives) and read
them the way they looked in the thread: green `>` lines, quote links and numbered posts. You can also star, tag,
search and bookmark them.

![Greentext Library showing a story with a bookmarked line](docs/screenshot.png)

## Download

**[Download the latest installer](https://github.com/ma04-a11y/GreentextLibrary/releases/latest)**
(`GreentextLibrary-Setup-<version>.exe`, about 23 MB).

- Runs on 64-bit Windows 10 (version 1809 or later) and Windows 11. Nothing else needs to be installed.
- Installs just for you by default, so no admin password is needed. You can pick "Install for all users" instead.
- **"Windows protected your PC"?** The installer isn't code-signed, so SmartScreen warns about it the first time.
  Click **More info → Run anyway**.
- To uninstall, use **Settings → Apps**. Your stories, tags and bookmarks are kept.

## Getting started

1. Open **Greentext Library** from the Start menu. The first time, it creates a `Greentexts` folder in your Documents
   with a short welcome story.
2. Add your greentexts:
   - Drag `.txt` / `.xz` files, or whole folders, onto the window. They're *copied* into the library, so your
     originals stay where they are.
   - Or use **Import…** (Ctrl+O).
   - Or copy a greentext from a thread and click **New from clipboard** (Ctrl+N).
3. Click a story to read it. That's it.

Already keep your greentexts somewhere else? Click **Library folder…** and pick that folder instead. Subfolders are
included.

## Features

**Reading**
- Lines starting with `>` are green, and `>>12345678` / `>>>/board/` show up as quote links.
- Long stories are split into posts at 4chan's 2,000-character limit, numbered `No.1`, `No.2`, …
- **It remembers where you stopped.** Switch stories or close the app, and the story opens at the same line next time.
  The list shows "read 40%" for stories you haven't finished.
- **Bookmarks:** right-click any line, or press Ctrl+B for the line at the top. Bookmarked lines get a ⚑, and the
  **⚑ Bookmarks** button jumps straight to them.
- Blue, Tan and Dark themes. Change the text size with A−/A+ or Ctrl+mouse wheel.

**Organizing**
- Favorites ★, tags, and unread dots on stories you haven't opened yet.
- Search looks inside every story, not just titles. Use `"quoted phrases"` and `tag:name`.
- Filters: All, Favorites, Unread, In progress, Bookmarked. Sort by title, date, length or recently read, and filter by
  folder.
- **Random** (Ctrl+R) opens a random story.

**Editing**
- Edit a story's text, title, poster name and post date, with a live preview (Ctrl+E).
- Titles can use any characters, even ones Windows doesn't allow in file names, like `>` or `?`.
- Rename (F2), or delete to the Recycle Bin (Del).

**Files**
- Reads plain `.txt` files, xz-compressed files (`.txt.xz`), and archives (`.tar.xz` / `.txz`). Each story inside an
  archive appears in its own folder.
- Compressed stories are read-only, but you can still favorite, tag, retitle and bookmark them.
- Handles UTF-8, UTF-16 and older Windows-1252 text, and text copied from web pages (`&gt;`, `<br>`).

## Keyboard shortcuts

| Key | Action |
|---|---|
| Ctrl+F | Search |
| Ctrl+R | Random greentext |
| Ctrl+N | New from clipboard |
| Ctrl+O | Import files |
| Ctrl+D | Favorite / unfavorite |
| Ctrl+E | Edit |
| Ctrl+B | Bookmark the line at the top of the view |
| F2 | Rename |
| Del | Move to Recycle Bin (when the list has focus) |
| Ctrl+= / Ctrl+− / Ctrl+0 | Text size |
| F5 | Rescan the library folder |

## Where your data is kept

- Your stories are ordinary files in your library folder (by default `Documents\Greentexts`).
- Favorites, tags, bookmarks, reading positions, custom titles, names and dates are saved in a
  `.greentextlib.json` file in that same folder. If you copy or back up the folder, all of that comes along.
- App settings (theme, text size, window size, which folder to use) are in `%APPDATA%\GreentextLibrary`.
- Renaming or moving a story *outside* the app counts as removing it, so its favorites, tags and bookmarks are
  dropped. Rename inside the app to keep them.

## Building from source

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) on Windows.

```powershell
dotnet run
```

**Standalone exe** (one 34 MB file that runs without .NET installed):
```powershell
dotnet publish -p:PublishProfile=Standalone
```
The output is `standalone\GreentextLibrary.exe`. The profile, `Properties\PublishProfiles\Standalone.pubxml`, trims
unused parts of the .NET runtime while keeping WPF and the app's own code whole. Microsoft doesn't officially support
trimming WPF apps, so test this build after changing the code. The folder picker, clipboard, editor and `.xz` reading
are the parts most likely to break.

**Installer** (needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)):
```powershell
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```
This makes `installer\Output\GreentextLibrary-Setup-<version>.exe`. The version comes from `<Version>` in
`GreentextLibrary.csproj`.
- Keep the `AppId` in `installer\GreentextLibrary.iss` the same forever. That's how new versions upgrade the old
  install instead of installing a second copy.
- Setup and Uninstall check for the `GreentextLibrary.Running` mutex, so they can ask the user to close the app first.

**Releasing a new version:** bump `<Version>`, run the installer script, then attach the setup exe to a new
[GitHub release](https://github.com/ma04-a11y/GreentextLibrary/releases).

Uses [SharpCompress](https://github.com/adamhathcock/sharpcompress) (MIT) to read xz files.

## License

GPL-3.0. See [LICENSE](LICENSE).

Not affiliated with 4chan.

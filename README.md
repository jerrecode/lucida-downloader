# lucida-downloader 1.0.0

A desktop application for authorized music downloads on Windows and Linux x86-64. The packages include the application runtime, Lucida bridge and audio converter. The installers are unsigned.

## Downloads and quick install

[Latest stable release](https://github.com/jerrecode/lucida-downloader/releases/latest) · [All releases](https://github.com/jerrecode/lucida-downloader/releases) · [Build status](https://github.com/jerrecode/lucida-downloader/actions)

| System | Version 1.0.0 | How to start |
|---|---|---|
| Windows 10 or 11 | [Setup EXE](https://github.com/jerrecode/lucida-downloader/releases/download/v1.0.0/lucida-downloader-1.0.0-win-x64-setup.exe) | Run as your normal user. Open lucida-downloader in Start. |
| Windows portable | [ZIP](https://github.com/jerrecode/lucida-downloader/releases/download/v1.0.0/lucida-downloader-1.0.0-win-x64.zip) | Extract everything into a new folder. Run lucida-downloader.exe. |
| Debian 12/13 or Ubuntu 24.04 | [DEB](https://github.com/jerrecode/lucida-downloader/releases/download/v1.0.0/lucida-downloader-1.0.0-amd64.deb) | Install with apt, then launch from Applications. |
| Linux x64 with X11 or XWayland | [Tarball](https://github.com/jerrecode/lucida-downloader/releases/download/v1.0.0/lucida-downloader-1.0.0-linux-x64.tar.gz) | Extract and launch as your normal user. |

Download links become available after both platform checks pass and GitHub publishes v1.0.0. For a build from a checkout see [Build from source](#build-from-source).

### Windows PowerShell

```powershell
$base = "https://github.com/jerrecode/lucida-downloader/releases/download/v1.0.0"
$file = "lucida-downloader-1.0.0-win-x64-setup.exe"
Invoke-WebRequest "$base/$file" -OutFile $file
Invoke-WebRequest "$base/SHA256SUMS.txt" -OutFile SHA256SUMS.txt
$expected = (Select-String -Path SHA256SUMS.txt -SimpleMatch "  $file").Line.Split(' ')[0]
if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $expected) { throw "Checksum mismatch" }
Start-Process -FilePath (Resolve-Path $file).Path -Wait
```

### Debian or Ubuntu

```bash
set -e
base=https://github.com/jerrecode/lucida-downloader/releases/download/v1.0.0
file=lucida-downloader-1.0.0-amd64.deb
curl -fLO "$base/$file"
curl -fLO "$base/SHA256SUMS.txt"
grep -F "  $file" SHA256SUMS.txt | sha256sum -c -
sudo apt install "./$file"
```

### Linux without installation

```bash
set -e
base=https://github.com/jerrecode/lucida-downloader/releases/download/v1.0.0
file=lucida-downloader-1.0.0-linux-x64.tar.gz
curl -fLO "$base/$file"
curl -fLO "$base/SHA256SUMS.txt"
grep -F "  $file" SHA256SUMS.txt | sha256sum -c -
mkdir -p "$HOME/.local/opt/lucida-1.0.0"
tar -xzf "$file" -C "$HOME/.local/opt/lucida-1.0.0"
"$HOME/.local/opt/lucida-1.0.0/lucida-downloader/lucida-downloader"
```

## Tags and covers

Both modes tag every newly downloaded recording. Original preserves the encoded audio stream. File hashes change when tags are added. Embedded tags and provider or owned catalog credits supply the title, album, performers, album artists, genre, subgenre, release date, track/disc numbers, ISRC, composer, producer, publisher, label, barcode, copyright, explicit flag and more when available. Duration comes from the actual audio. Format-specific extended tags can be invisible in some players.

A valid embedded front image takes precedence. Otherwise the app tries track, album and artist images in order. Missing artwork never requires a placeholder. Catalog records can supply artworkUrl on a track, its album and each artist, plus featuredArtists, genres, subgenres and releaseDate. Use public HTTPS JPEG or PNG files up to 8 MiB and 5000 pixels per side. Private addresses, URLs with credentials or query strings and inaccessible images are skipped. Image hosts receive requests when downloading. Direct files with no usable metadata receive a filename fallback. The app does not guess missing credits or artwork from similarly named recordings.


## Upgrading from Cadenza

lucida-downloader is an independent desktop client. Close the old application and back up your profile before installing in a new directory. If no new profile exists, the app reuses your Cadenza profile in place. Old partial files and managed album playlists retain their filenames. The previous CADENZA_MODULES variable is still recognized.

Fresh profiles start in Dark. Existing profiles keep their saved theme. Choose Settings → Theme → Dark and Apply changes to switch. On Downloads, filter by state or search by title, artist or source. Select transfers to reveal actions. Ctrl+N opens Add links, Ctrl+I imports lists and Ctrl+F focuses the filter.

## First download

Use Add links or Search. By default the only output is the audio itself, directly in your system Downloads folder. lucida-downloader reads the Windows Downloads known folder or Linux XDG download location, falling back to ~/Downloads. No music database, playlist, album file or artist subfolder is created on a fresh profile.

Under Settings choose Default output type and click Apply changes. Original keeps the source format. Tags are written without re-encoding. MP3 (320 kb/s target), M4A (AAC 256 kb/s target), FLAC and WAV are also available. Matching file types are retained. Conversion cannot improve a lossy source and can lose metadata. In Preview pick an output for the batch or select rows and use Apply to selected for overrides. Check Include all rows to queue the rest too. Waiting jobs can be changed through Format & priority. Existing jobs retain their destination and output across restarts.

Advanced library mode is off by default. Enable it and apply changes for Library, Albums, Playlists, indexing and path templates. Enable album playlists separately if wanted. Switching modes does not move existing files. History and library views hide missing paths on the next background check, normally within a few seconds. Restoring a file to its previous path can make it visible again. This also protects against temporary drive disconnections. A moved file is not tracked to its new location automatically.

Settings and queue entries are stored separately as JSON under the per-user data folder, including when launched from the Windows ZIP. Replacing the application folder on the same account preserves those preferences. To transfer them to a new computer use Settings export/import and review the destination paths. The first upgrade reads legacy settings from music.db when present. Back up the data folder before upgrading.

## Install

On Windows x64, run the setup EXE as your normal user. It creates a Start menu entry and an uninstall entry in Installed apps. Alternatively, extract the entire ZIP into a new directory and run lucida-downloader.exe. To remove the ZIP version, exit and delete that directory. Both use the same per-user configuration.

On Debian 13 amd64, in the download directory run

```sh
sudo apt install ./lucida-downloader-1.0.0-amd64.deb
/opt/lucida-downloader/lucida-downloader
```

The desktop entry is under Audio. Remove with

```sh
sudo apt remove lucida-downloader
```

On glibc Linux x86-64 with X11 or XWayland, extract in a new directory and run

```sh
tar -xzf lucida-downloader-1.0.0-linux-x64.tar.gz
./lucida-downloader/lucida-downloader
```

Keep the files together. Remove by deleting the extracted program folder after exiting. You need normal desktop system libraries including ICU, OpenSSL, fontconfig, X11, DBus and GTK/desktop portals for file pickers. Use the Debian package for dependency resolution. No app stores or signing certificates have been configured.

Music, playlists, metadata backups and local state survive uninstallation. Settings → Open data folder locates the database, event log and optional catalog. Defaults are %LOCALAPPDATA%/lucida-downloader and ~/.local/share/lucida-downloader (XDG_DATA_HOME when configured). Close the application before copying or removing state. Only one instance can own it.

## Search and download without a service account

1. Open Search and keep **Internet Archive · CC0** selected. Search for **Open Goldberg**. The search runs only when requested. The user-entered terms go to archive.org.
2. Select a release and use View source to verify the recording and its rights. The license marker comes from the uploader. lucida-downloader cannot independently verify an uploader's ownership. Only proceed for music you have permission to obtain.
3. Choose Review files. The selector groups files only by explicit original/derivative relationships. Choose Best available, Original files, Smallest files, Lossless only or All variants. Best available favors lossless then original files. Size values come from the server. Quality is rechecked after transfer.
4. Select one or more rows and queue them. With no selection the visible set is queued. A second confirmation appears for over ten tracks or more than 256 MiB of known data. For a small first download choose Smallest files and select only one row.
5. The native transfer engine follows only HTTPS Archive mirrors and compares the original byte count and published SHA-1 checksum before editing tags. The checksum detects corruption, while TLS verifies the connection. History shows the result. Advanced mode adds Library and Albums. Library → Details retains source and license information.

The Internet Archive source uses a new Lucida-compatible adapter, not the hosted Lucida site. It accepts archive.org/details and archive.org/download links for eligible items. The search returns up to 25 audio items labelled CC0, with results cached in memory. The app does not download paid streams or grant rights to any work.

## Upgrading from 0.1

Close the previous version and copy its data folder as a precaution. The first launch backs up a version 1 database as before-v2-*.db and builds a trigram search index. The old version cannot open the new schema. To roll back, close the app and restore the complete original data folder. Keep the newer database separately to retain newer history.

## Files and organization in advanced mode

Albums shows 20 covers per page, reading local cover.jpg, cover.png, folder.jpg or embedded artwork. Library → Set cover embeds a local JPEG or PNG after confirmation and preserves backups. Library → Organized copy previews paths for a selection, copies into a fresh staging directory, checks hashes and publishes the folder with a relative Library.m3u8. Originals stay intact. Interrupted jobs may leave a .partial- folder. Review it before removal. Playlists → Import local M3U accepts only relative references to indexed files.

Queue Move up and Move down operate on waiting jobs of equal priority. Existing list sorting can hide the scheduling order. Use the default unsorted view when reordering.

## Other download routes

1. If using advanced mode, set a writable, private library folder in Settings. Existing jobs keep their original root. The path preview shows a sample layout. Avoid symlinks, shared writable directories and templates that group unrelated albums in one directory.
2. Drop public streaming share links onto the window to skip the input dialog, or use Add links (Ctrl+N) for one link per line. All use the local Lucida dispatcher. Optional direct HTTPS links require a recognized audio extension, no redirect, no login and permission to save. Plain HTTP is restricted to loopback for testing. Import accepts URL-based M3U, M3U8, PLS and TXT lists.
3. Preview, optionally select rows with Ctrl or Shift, and confirm. No selection means all. In advanced mode a new playlist name schedules a relative M3U8 after every referenced transfer succeeds. Leave repeated downloads disabled to reuse repeated entries. Album.lucida-downloader.m3u8 is created only with album playlists enabled. Changes to managed playlists can be replaced.
4. Higher priorities run first. Format & priority sets a per-job limit or a future local start time. The app must remain open. Pause saves partial bytes. Direct resume requires a strong ETag and a valid matching 206 response. A full 200 response restarts from zero. Custom module streams restart. Internet Archive uses the direct transfer engine. Cancel clears partials. Retry failed jobs with Resume. Interrupted active jobs return paused. Completed jobs move to History.
5. Scan folder in Library to index existing music or detect changes. Choose a sort field, type in the filter, double-click to open externally, or use Edit tags. Only changed nonempty values apply. Multi-select edits are per-file. Each successful edit leaves a GUID-suffixed .bak beside the original. To undo, close the app, preserve the current version, restore the backup under the original filename, and rescan.
6. Add rows from Library to a playlist draft. Save named lists before quitting. Export to a new .m3u8 inside the library for portability. Export refuses existing files. Missing tracks remain indexed. Identical files groups byte matches for review and performs no deletion.

## Lucida scope

The local Lucida npm 2.0.0-54 dispatcher accepts Spotify, TIDAL, Apple Music, YouTube Music, SoundCloud, Deezer and Qobuz links without a key prompt. Public lookups use oEmbed or the iTunes catalog where available. Deezer and Qobuz without a module only identify the link. A playlist may return just its name or ID. Metadata-only entries cannot be downloaded. Apple catalog search works in the app. Other provider searches open the corresponding site unless an owned catalog or trusted module is configured. No hosted lucida.to automation, private playlist login, provider secrets or protected stream extraction is included.

Choose Save to… on Downloads to change drives or folders for future jobs. Existing jobs retain their paths. Progress shows active transfer time excluding pauses. ETA uses measured throughput and remains unknown without a size or usable speed. The animated fill indicates active work, not guaranteed network activity. After an abrupt termination recent timing samples may be lost. Partial downloads can only resume when the server supports safe range requests.

Settings → Open data folder contains .diagnostics (hidden). Rotating events.jsonl and crashes.jsonl record event codes, exception types, method names and counters without raw messages. An unclean shutdown is recorded at next launch. A forced kill cannot provide an exception stack. Keep the profile private since job URLs and metadata are stored locally in plain text.

Settings → Edit owned catalog accepts a JSON array. Insert the built-in example, replace placeholder URLs and metadata, validate and save. Use your own HTTPS host or licensed distributor. Each track has a unique canonical URL, title and artists array. An optional audioUrl points to the independently authorized final audio resource. The URL can be a provider track identifier while the audio is served by your own server. Use album or playlist records with ordered track URL references. The example domains do not serve audio.

```json
[
  {
    "url": "https://music.example.org/recording/7",
    "audioUrl": "https://files.example.org/7.flac",
    "artists": [{"name": "Local artist"}],
    "album": {"title": "Session", "releaseDate": "2026-02-01"},
    "title": "Take 7",
    "durationMs": 180000,
    "trackNumber": 7,
    "format": "flac",
    "bits": 16,
    "hz": 44100
  },
  {
    "url": "https://music.example.org/sets/1",
    "type": "playlist",
    "tracks": ["https://music.example.org/recording/7"]
  }
]
```

Choosing My Lucida modules in Search queries all configured modules, up to 50 tracks each, with a ten-minute memory cache. Compare sources requires matching ISRC, normalized title and artist, explicit flag and duration within two seconds. It suggests one source for review. Preferred host, format and available technical fields influence ranking. Declared quality is unverified until the file is parsed. Lossless and bitrate thresholds run after transfer. Verify release editions manually. No silent substitution.

Advanced integrations can set LUCIDA_DOWNLOADER_MODULES to the absolute path of a trusted local ES module whose async default export returns a map of Lucida Streamer instances. This executes arbitrary local code with your permissions. Only enable modules you audit and have permission to use. Each implements hostnames, search, getByUrl and optionally isrcLookup and disconnect. Track getStream must only return explicitly exportable material. Keep secrets in a system credential store outside lucida-downloader. Never submit cookies, tokens, private URLs or passwords. The application stores URLs and metadata locally without encryption. Log files record timestamps, transfer states, retries and byte counts. Diagnostics copies a reduced report. No telemetry.

## Build from source

Install the .NET 10 SDK specified in global.json. On Linux the following builds both platforms, runs tests and places all packages in dist. A clone fetches checksum-pinned FFmpeg and LAME sources on first build. The release source ZIP includes those archives.

```bash
sudo apt update
sudo apt install -y git curl npm build-essential xz-utils zip nsis gcc-mingw-w64-x86-64
git clone https://github.com/jerrecode/lucida-downloader.git
cd lucida-downloader
dotnet --version
bash Packaging/build.sh
```

On Windows use Ubuntu 24.04 under WSL2 for the same commands, then copy the entire dist/win directory to Windows and run lucida-downloader.exe there. The compiled Windows app runs independently of WSL.

Use Linux x64, .NET SDK 10.0.405, npm, Bash, GNU tar, sha256sum, zip, NSIS 3, dpkg-deb, build-essential, xz-utils, curl and gcc-mingw-w64-x86-64. The audio build can use the archives under Packaging/sources. The script verifies the two Node runtime tarballs, uses locked NuGet restore, publishes both RIDs, runs Linux self-tests, then builds the ZIP, NSIS installer, tarball and Debian package in dist. Start in a clean checkout.

```sh
bash Packaging/build.sh
dist/linux/lucida-downloader --self-test
dist/linux/lucida-downloader --smoke
```

Self-test uses a temporary database, synthesized audio and a local HTTP server. Smoke needs a display and opens a temporary UI that cycles through views. It exits automatically. The Windows build accepts the same flags. Build scripts pin dependencies but timestamps and native packaging can vary. See the source repository's DEVELOPMENT.md and VERIFICATION.md for decisions, scope and test results. Third-party terms are in Notices and Bridge.

The separate --online-check flag makes live calls to Internet Archive, retrieves a short CC0-labelled MP3 into temporary storage, verifies it and removes the test directory after success. This optional check depends on continued availability of a specific release. No network test runs on normal startup.

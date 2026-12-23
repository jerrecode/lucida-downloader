# Engineering notes and roadmap

## Release 1.0.0

Apply tags on staged files in both modes. Keep encoded audio intact for matching formats. Prefer embedded art, then try bounded remote images in track, album, artist order. See CoverFetch.cs and Embedded.cs. The release workflow packages corresponding codec sources. Use git tags to identify releases.

## Release 0.4.0

Adopt Avalonia 12 for incoming X11 drops. The earlier framework did not advertise XdndAware in the external GTK test. Retain the self-contained Windows executable with a per-monitor DPI manifest. Keep Lucida as a local isolated child process. Public metadata results carry a flag checked again at queue insertion. They never supply audio. Browser search is explicit for services without an available catalog module. No API keys ship.

Use bounded serialized metadata caching with fresh deserialization to isolate edits. Reuse queue order on unchanged revisions. Journal the intended destination and digest before file publication. On restart compare contents and retain conflicts for manual review. Preserve last known valid preferences and isolate corrupt queue records. Log structured errors locally with restricted fields. See Tests/Resilience.cs for fault cases.

Remaining work includes running the Windows CI job on Windows, testing high DPI and mixed monitor configurations, extended memory profiling and adding further licensed provider adapters where authorized exports exist. CPU timings here cover sample operations only.


## Release 0.3.1

Storage is split into version-independent per-user preferences, an atomic JSON file per queue entry, and optional SQLite music indexing. The installed and ZIP applications use the same OS profile, so executable replacement preserves settings. A ZIP does not carry private settings or history to another computer. Existing SQLite profiles are read on migration. Keep the old DB for rollback. There is no synchronization back to older versions.

Profile.cs resolves known directories without depending on the launch directory. Presence.cs probes completed paths asynchronously every two seconds and includes indexed paths in advanced mode. Hiding missing paths is reversible. It does not erase historical JSON records, follow moves or update exported playlists. The check is linear and slow network drives can delay it. Library scanning remains explicit. Per-job writes are atomic, while a crash during bulk insertion may preserve only part of the batch.

AudioOutput.cs uses an external, network-disabled FFmpeg build for differing file types. Identical containers pass through. MP3 and AAC are lossy. Converting them to PCM or FLAC will preserve existing artifacts. Unusual codecs, artwork and channel layouts can fail or lose tags. A failure is reported instead of relabeling the input. The source bundle includes FFmpeg and LAME sources. Run Packaging/codecs.sh from a clean build directory after changing the toolchain. The lucida-downloader icon is original. The hosted Lucida favicon request returned HTTP 403.

## Release 0.2.0

Added a built-in Internet Archive module that searches only after an explicit user action. The verified public interfaces are https://archive.org/advancedsearch.php, https://archive.org/metadata/{identifier} and https://archive.org/download/{identifier}/{file}. See https://archive.org/developers/md-read.html and https://archive.org/developers/bots.html. The module handles search and resolution through Lucida. The C# transport restricts redirects to HTTPS archive.org mirrors and checks original sizes and provider SHA-1 values before tagging. Verification is separate from the local SHA-256 deduplication pass. Cached file metadata can expire or change. Reopen the release if checks fail.

The opt-in live test targets the CC0-labelled item https://archive.org/details/cassetteur-open-goldberg-v1 and checks one MP3. The original recording project describes its public domain release at https://opengoldbergvariations.org/. This module is independent of the hosted Lucida site. The service's file-level availability, license metadata, search order, variant count and collection contents can change.

New files include Archive.cs, Albums.cs, Organize.cs and Bridge/archive.mjs. Album cards are paged in batches of 20. The artwork cache retains at most 72 thumbnails. Organization copies to a new folder rather than moving source files in place. The SQLite v2 migration backs up an existing v1 database and builds a trigram FTS index. Very short searches use a scan. Existing track lists are still materialized in memory.

## Decision record, 22 December 2026

The highest-risk assumptions were provider authorization, the identity of the Lucida API and the ability to ship two desktop runtimes. Research preceded implementation.

| Option | Benefits | Trade-off for this release |
|---|---|---|
| C++20, Qt 6, CMake | Mature model/view, TagLib, small native core | No Qt SDK installed. Needs a matching Windows Qt kit, plugin deployment and appropriate module licenses |
| Rust with iced or egui | Strong memory safety, native executables | No installed Rust toolchain, more integration work for native desktop tables, dialogs and cross-target testing |
| C# and Avalonia | Desktop controls and virtualized grids, Win32 and X11 backends, async HTTP, SQLite, reliable RID publishing on Linux | .NET and Skia increase package size. Native runtime smoke tests still needed |
| JVM and Swing | Stable UI and JDBC ecosystem | Additional JRE packaging and native launcher work on Windows |

Selected .NET 10 with Avalonia 11, pinned in lucida-downloader.csproj and packages.lock.json. The application is compiled managed code with platform-specific launchers, not NativeAOT. TagLibSharp edits container tags, SQLite persists local data and System.Net.Http streams direct transfers. A short-lived Node subprocess hosts the original Lucida dispatcher for each uncached request or stream. This isolates module output and cancellation but adds startup time and package weight. No webview or listening application service. The test server runs only during --self-test.

### Provider evidence

- https://www.npmjs.com/package/lucida and https://registry.npmjs.org/lucida/-/lucida-2.0.0-54.tgz. Inspected README, package.json, LICENSE.md, build/index.js, declarations and module implementations. The five included module folders are deezer, qobuz, soundcloud, spotify and tidal. Some require tokens, service-specific credentials, native libraries or FFmpeg. A module returning a stream does not establish a right to save it. No license to store commercial service content is assumed.
- https://lucida.to/ returned a browser challenge. No stable public hosted contract or permission for automated access was established. No hosted endpoints were added. https://github.com/jelni/lucida-downloader and https://github.com/Jude-A/lucidadl were considered as existing clients. Third-party hosted API behavior was not treated as an official contract. No code copied from these clients.
- https://developers.soundcloud.com/docs/api/terms-of-use explicitly limits offline storage. The owned module rejects an audio target on the recognized commercial domains. A catalog mapping is for matching an identifier to separately licensed material.
- https://docs.avaloniaui.net/docs/platform-specific-guides/windows and https://docs.avaloniaui.net/docs/platform-specific-guides/linux describe the platform backends. https://www.nuget.org/packages/TagLibSharp/2.3.0 provides the tagging dependency.
- MusicBrainz enrichment is deferred. Its public database does not confer audio download rights. Avoid sending users' listening history to outside services by default.

### Dependency review

Initial NuGet restore warned about Tmds.DBus.Protocol 0.21.2. The project now pins the patched 0.21.3. The final NuGet vulnerability listing reported no known findings on its configured feed. npm audit on the full optional upstream development tree reported issues involving undici, image-size, librespot and @fastify/busboy. No node_modules directory is shipped. Only the import-free Lucida dispatcher and its license are vendored. Bridge/prepare.sh is optional for verifying the dispatcher against the upstream lock. It fetches that development tree with lifecycle scripts disabled. Do not deploy the full tree. The bundled Node binary is checksum pinned. Dependency scanning is not a security certification. Review licenses before redistribution.

## Code map

- Program.cs, Workspace.cs, Catalog.cs and Settings.cs own native views, dialogs and event handling. The UI schedules transfers every half second. The grid virtualizes rendering, but backing lists are materialized in memory.
- Engine.cs controls slots, state transitions, validators, retry delays, shared host cooldown, transfer limits, partial files and collection manifests.
- Discovery.cs and Bridge/client.mjs normalize module responses, constrain result size and cache search results. The owned module uses the actual getByUrl, search, isrcLookup and getStream path.
- Model.cs defines SQLite schema v2, parameterized statements, identity and path rules. Newer schema versions are refused. Each job persists the original request separately from the result.
- Media.cs checks magic bytes and technical properties, fills missing tag fields, hashes, publishes without replacing audio, indexes, edits with backup and writes relative playlists. Existing nonempty tags win. This is a fixed precedence rule. Details shows original values for downloaded paths.
- Tests/Checks.cs and Tests/Extra.cs include the local server and generated fixtures. Packaging/build.sh creates the releases. CI runs the Linux build and adds a Windows installer/self-test/uninstall job. CI must actually run before counting those checks.

## Implementation and remaining work

| Area | Delivered | Open work before production |
|---|---|---|
| Input and discovery | Live CC0 search, release preview, derivative grouping, direct HTTPS files, URL playlist preview, local Lucida catalog and trusted module contract, opt-in manual ISRC comparison | Commercial provider integrations with documented export permission, broader search, preferred editions, robust confidence scoring, automatic fallback, maximum and storage presets, clipboard watching |
| Queue | Persistent jobs and history, priority, scheduling, persistent queue ordering, batch controls, limits, HTTP backoff, range checks and pause recovery | Drag reorder, fair adaptive throttling, host cooldown across restarts, better module-specific errors and timeouts, scheduled wakeups, persisted retry audit trail |
| Metadata | Tag read/write, conservative fill, source and result details, batch edits, technical properties, front cover editing and local thumbnails | Conflict scoring and per-field provenance, additional provider metadata, remote artwork retrieval, full contributor and identifier tags |
| Library | Indexed search, album grid, organized copy, local playlist import, sort, filter, exact hash review, rescan, external open, playlists and template preview | Grouped artist browser, lazy track pages, automatic discovery of additions and moves, fingerprinting, duplicate policy UI, cleanup and reversible in-place reorganization, external playlist formats beyond M3U/M3U8 export |
| Integration | Theme settings, shortcuts, drop, local settings, support report and event log | Tray and notifications, optional startup, proxy UI, encrypted credential integration if required, saved layouts, ARM64 |
| Release | Four packages, locked dependencies, tests, CI file | Native Windows qualification, Debian package-manager test on clean host, signing, accessibility and stress testing |

### Reliability and privacy limits

Use only trusted catalog data, URLs and a private library root. An imported link can target a local network. Filtering rejects common secret parameters but cannot recognize every credential. Catalog, job snapshots, settings and backups are plaintext. A custom module is equivalent to running native user code. The optional module is responsible for respecting account restrictions and request limits. Streams process on demand and may buffer upstream despite local throttling.

Do not edit tags or reorganize files concurrently with a scan. App-owned audio and database publication are separate operations. Power loss between them may require a rescan. Orphan partials can remain after a forced exit. Insufficient storage during the second temporary tagging copy can fail even with a reserve. Preserve the originals. Header and duration checks do not decode the full stream. AAC, Opus, WMA, ALAC and unusual containers have incomplete coverage. Exact reuse compares post-tag bytes. Metadata similarity alone never deletes files. Playlist exports can go stale after external moves. Keep one managed album per folder. A 20k-row benchmark exercises SQLite and deserialization only. UI refresh, search, disk latency, cancellation under load and large scans still need profiling. Some settings, selection and SQLite updates run on the UI thread.

## Release 0.3.1

The application and installers use lucida-downloader. The existing icon is retained. The shell reads Dark from new Options instances. A stored Light or System value wins. Profile.ResolveProfile checks the current profile before reusing a Cadenza profile in place. The single instance lock remains in the chosen profile. Existing per-user configuration works for installed and portable releases on the same account.

Appearance.cs contains shared colors, navigation icons, state matching and queue layout. Program.cs applies the Fluent accent, binds selection and refreshes the queue. The transfer view hides controls that require a selection until the user selects rows. Text filtering and state filtering are combined. The empty queue offers Search music and the no-match view offers Clear filters. The main table remains horizontally scrollable at laptop widths. Screenshots in Tests/Screenshots use an isolated Linux profile and synthetic paused, failed and cancelled jobs.

Directory.Build.targets disables the optional Avalonia build statistics collector. Packaging/codecs.sh reuses previously built helpers when present. Remove the helper build cache after changing any codec source or flag.

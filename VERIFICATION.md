# Version 1.0.0

See Tests/Linux-release.txt and Tests/Archive-release.txt for the 98 application and 11 adapter checks. These include embedded full dates, multiple performers, subgenres and cover bytes in five formats. Artwork tests use local controlled images. The release workflow checks both target platforms before publication. Older reports and screenshots below describe the previous build. Audio comparisons now check frames or PCM because tags change container bytes.

# lucida-downloader 0.4.0 • 23 December 2026

## Release checks

The x86-64 Linux release passed 85 application checks and 10 Node checks. See Tests/Linux-release.txt and Tests/Archive-release.txt. Failure messages within passing cases are expected fault injections. These cover HTTP retry and refusal, partial transfer, interruption, file naming, playlists, format conversion, metadata, corrupt settings, queue record isolation, publication recovery, cache isolation, lookalike domains and logging. The NuGet audit returned no listed vulnerable packages for the checked feed. It does not cover all bundled native software.

The published executable passed a real GTK drag into Avalonia on an isolated X11 display. A Spotify playlist-shaped link mapped by a local owned catalog went straight to Review. The test confirmed the downloaded local FLAC matched the input exactly. No Spotify audio was obtained. An earlier build failed this interaction because the X11 window did not register for drops.

The live-process termination test used generated WAV audio. After SIGKILL, the restarted application recorded an unclean exit, restored a paused job and accepted keyboard resume. The server observed HTTP 206 from byte 1,277,952. Reassembled audio matched byte for byte. Offset varies with scheduling. Tests/Screenshots/transfer.png shows this run. Other screenshots are historical. The benchmark of 10,000 repeated warm queue snapshot calls took 16.29 ms and allocated zero bytes on the measured thread. This is a cache-hit test, not a large-library benchmark.

The online check downloaded one CC0-labelled Open Goldberg MP3 (1,482,142 bytes), verified the source checksum and checked metadata, indexing and album playlist output. See Tests/Live-release.txt. Public adapter probes returned titles for Spotify, SoundCloud and YouTube Music, an identifier fallback for TIDAL and 25 Apple search results. The hosted Lucida site returned HTTP 403 here. The app uses the local Lucida dispatcher. Recognition, metadata and browser searches do not imply audio access or playlist expansion. Private-account access was not implemented.

## Packages

Both extracted Linux payloads matched the publish folder. The tarball GUI smoke test exited successfully under Xvfb. The extracted Debian application repeated all 85 checks. The desktop entry resolved to an executable. System-wide installation and removal on a fresh distro remain untested.

The Windows x64 self-contained GUI executable and NSIS setup were cross-built. Extracted portable and installer contents matched the Windows publish folder with the expected additional uninstaller in setup. Inspected PE GUI architecture, seven embedded icon sizes in both executables and the application DPI manifest. These unsigned builds have not run on Windows in this session. This host runs Linux. Wine aborted while initializing its own command interpreter. The supplied Windows CI smoke, installation and removal job still needs a Windows runner.

## Reproduce after building

Use the build instructions in README.md. For the two extra GUI tests use bash, Python 3, python3-gi with GTK 3, X11 utilities, xauth, Xvfb, xdotool and ImageMagick. Use private displays without window managers. Port 18154 on loopback must be free for the drag test.

```sh
mkdir -p dist/recovery-test
xvfb-run -a -s "-screen 0 1280x800x24" bash Tests/drag_drop.sh dist/linux/lucida-downloader
xvfb-run -a -s "-screen 0 1280x800x24" python3 Tests/kill_recovery.py dist/linux/lucida-downloader dist/recovery-test
dist/linux/lucida-downloader --online-check
```

A kill can lose uncheckpointed time or incomplete batch additions. Filesystems, sudden power loss, native dependencies, provider changes and hardware failures remain independent risks. No exhaustive memory safety, crash immunity or service availability guarantee is made.

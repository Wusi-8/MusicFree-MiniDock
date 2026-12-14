# MusicFree MiniDock（音乐小窗）

[简体中文](README.md) · Windows x64 · [GPL-3.0-only](LICENSE)

Dock the MusicFree mini player at the top edge of your screen and move the pointer back to reveal it. You can also leave the window floating, lock its position and follow the current and next lyric lines inside it.

This independent companion works with MusicFree Desktop. MusicFree manages audio, quality and playlists. MiniDock leaves the player files and audio plugins intact. Menus are in Simplified Chinese.

## Download and install

Use 64-bit Windows 10 1809 or later with MusicFree Desktop and .NET Framework 4.8. No development tools are required.

1. Download the **Windows-x64.zip** package from **Releases** and extract all files. GitHub's **Source code** archives are for developers.
2. Double-click **Install.cmd**. The companion starts immediately and reuses a running MusicFree session if present.
3. From now on, open **MusicFree** using the linked desktop or Start menu shortcut, or use the new **MusicFree MiniDock** entry. The extracted folder can be moved after installation.

Setup checks running players, shortcuts, the registry and common install paths. For a portable copy, leave the player running during setup. If detection fails, select `MusicFree.exe` once. MiniDock saves the location and searches again if it moves.

Setup uses `%LOCALAPPDATA%\MusicFreeMiniDock`. It links matching per-user desktop and Start menu shortcuts named `MusicFree.lnk` that target the player directly without arguments. Otherwise it tries to create a separate MiniDock entry. Shared shortcuts, pinned taskbar entries and the original player executable are unchanged. Opening the player executable directly starts only the player.

**Update** by exiting MiniDock from its tray and running the new `Install.cmd`. To **uninstall**, exit MiniDock and run `Uninstall.cmd` from an extracted package. This restores original shortcuts still pointing to MiniDock and removes shortcuts created by setup. Preferences are retained. These files are unsigned. Verify the source of your download.

## Developer build

Use PowerShell 7, .NET Framework 4.8 and Windows SDK 10.0.17763.0 or later. From the repository root run `.\build.ps1` for offline tests and compilation, or `.\package.ps1` to test and create both Windows and source archives in `bin`. Pass `-SdkRoot` with the directory containing `UnionMetadata` if discovery fails.

## Controls

Right-click the mini window or tray icon. If the window is missing, switch MusicFree to mini mode or choose 显示迷你播放器 from the tray.

| Action | Menu item |
| --- | --- |
| Dock and auto-hide | 贴到顶部并自动隐藏 |
| Float and stay visible | 自由移动并保持显示 |
| Lock the position | 锁定当前位置 |
| Toggle lyrics or change colors | 小窗实时歌词 / 歌词配色 |
| Adjust timing or retry matching | 歌词提前 0.2 秒 / 歌词延后 0.2 秒 / 重新匹配当前歌词 |
| Exit the companion | 退出贴顶小窗 |

Timing uses Windows media sessions and player window information. Word highlighting depends on the timestamps supplied by the lyric provider. Line-only timing cannot guarantee a match to each syllable.

## Network and storage

- Live lyrics are enabled by default. The companion queries Kugou with title, artist and available duration. If you supply an optional QQ Music track ID, unsuccessful searches can fall back to QQ Music for lyrics using that ID. Disabling live lyrics stops new lookups. In-flight requests may finish.
- An optional UTF-8 file named `MusicFreeTracks.tsv` beside the companion or in the resources directory of MusicFree can supply title, artist, QQ Music track ID and duration in seconds. Use one tab-separated row per track without a header.
- Preferences, position, cached lyrics and error logs live under `%LOCALAPPDATA%\MusicFreeFloat`. Redact local paths and personal information before sharing logs.
- Remove the data directory only if you want to discard preferences and cached lyrics.

## Compatibility and reports

Development used MusicFree Desktop 1.0.1. Detection assumes a mini window of roughly 420 × 120 logical pixels. Player updates, scaling and multi-monitor setups may affect placement. Offline tests cover window movement, timing, lyric parsing and seek requests. They do not exercise live playback or all display configurations.

Please include Windows and MusicFree versions, display scaling and steps to reproduce in bug reports.

## License

[GNU GPL v3.0 only](LICENSE). This project is independent of MusicFree and the lyric providers.

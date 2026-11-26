<p align="center"><img src="icons/app/AriaDock.svg" width="72" alt="AriaDock download icon"></p>

# AriaDock

A lightweight Windows download manager built around **aria2**. Paste a link, choose files from a torrent, or hand a download over from Microsoft Edge.

## Install

Download **AriaDock-Setup-x64.msi** from [Releases](https://github.com/MageeshAravindS/AriaDock/releases), run it, and open **AriaDock** from Start. The installer includes the x64 download engine and registers the Edge native messaging host for the current Windows user. The app targets .NET Framework 4.8.

## Use it

- **Files** — paste an HTTP, HTTPS, or FTP URL, choose a folder, and select **Add download**. Pause or resume transfers from the queue. HTTP resume requires server support.
- **Torrents** — open a torrent file or paste a magnet link, wait for metadata, then select the files and seeding limits. Double-click a torrent for per-file progress or right-click for removal options.
- **Edge** — open `edge://extensions`, enable **Developer mode**, select **Load unpacked**, and choose `%LOCALAPPDATA%\Programs\AriaDock\EdgeExtension`. The extension pauses eligible browser downloads and lets you choose the manager or Edge.
- **Troubleshooting** — expand the activity log for aria2 output. The **IPv4 only** option can help when IPv6 connections time out.

## Build on Windows x64

With Windows PowerShell, .NET Framework 4.8, and 64-bit Python 3.11 on PATH, run from the repository root:

```powershell
.\build.ps1
```

This builds `DownloadManager.exe` and the offline MSI. Prebuilt icon resources are included. To regenerate the artwork, run `icons\BuildIcons.ps1` and `icons\app\BuildAppIcon.ps1` in Windows PowerShell before building. App icon generation also uses Python Pillow.

## Components

The WinForms app lives in the root C# files. [EdgeExtension](EdgeExtension) contains the browser integration, [installer](installer) builds the Windows package, and [icons](icons) contains the supplied SVG artwork and Windows icon resources.

AriaDock bundles [aria2 1.37.0](https://github.com/aria2/aria2/releases/tag/release-1.37.0). Its distribution notices are included in [COPYING](COPYING), [AUTHORS](AUTHORS), and [LICENSE.OpenSSL](LICENSE.OpenSSL). The SVG assets are from SVG Repo.

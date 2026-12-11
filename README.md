# ComicRack Linux — native Linux prototype

## ⬇ Download the Linux Mint / Debian installer

[![Download Linux .deb package](https://img.shields.io/badge/Download-Linux%20.deb%20(x86__64)-brightgreen?style=for-the-badge&logo=linux&logoColor=white)](https://github.com/8fp-ind/ComicRack-Linux/actions/runs/48810072054/artifacts/16536875899)

**Version 1.0.0 RC1 — verified release candidate — December 11, 2026.** Native Linux, no Wine required.

1. Sign in to GitHub and download the linked **comicrack-linux-preview-x64** artifact ZIP.
2. Extract `comicrack-linux-preview_1.0.0~rc1_amd64.deb`.
3. Double-click the DEB in Linux Mint, or run:

```bash
sudo apt install ./comicrack-linux-preview_1.0.0~rc1_amd64.deb
```

[Verified successful build and artifacts](https://github.com/8fp-ind/ComicRack-Linux/actions/runs/48810072054) | [Newer successful builds](https://github.com/8fp-ind/ComicRack-Linux/actions/workflows/linux-native-core.yml?query=branch%3Alinux-port+is%3Asuccess) | [Linux development documentation](https://github.com/8fp-ind/ComicRack-Linux/tree/linux-port/Linux)

The current GitHub Actions artifact expires January 10, 2027; newer successful builds are listed above. This is the verified feature-complete 1.0 release candidate, not a stable 1.0 release. Automated Debian installation, desktop tests, and Linux Mint 21.3/22.3 userspace container tests passed. Essential native 1.0 features are implemented and frozen; physical-desktop acceptance, live Comic Vine verification and release clearance remain. Full Windows feature/plugin parity is deferred until after 1.0. Populated-library reinstall/removal tests passed. RC1 has passed all four automated jobs, including actual upgrades from 0.1.0 on Mint 21.3 and 22.3. This is the verified RC1 installer. Back up your library and test with copies of comics. Redistribution permissions for the upstream decompiled source have not been verified.

---

## Upstream Windows project information

<div align="center">

# ComicRack Community Edition

<b><u><span style='font-size:14.0pt'>👇 Download Links 👇</span></u></b>

<!--
<p>
<a href="https://github.com/maforget/ComicRack_AmazonScrapper/releases/latest/download/ComicRackCESetup.zip" alt="Latest Release (ZIP)">
  <img src="https://img.shields.io/github/v/release/maforget/ComicRackCE?logo=GitHub&label=latest%20release%20(zip) /></a>
<a href="https://github.com/maforget/ComicRack_AmazonScrapper/releases/latest/download/ComicRackCESetup.exe" alt="Latest Release (EXE)">
  <img src="https://img.shields.io/github/v/release/maforget/ComicRackCE?logo=GitHub&label=latest%20release%20(installer)" /></a> 
<br>
  <img src="https://img.shields.io/github/release-date/maforget/ComicRackCE?logo=github&label=Released" /></a>     
-->

<a href="https://github.com/maforget/ComicRackCE/releases/download/nightly/ComicRackCE_nightly.zip" alt="Nightly (ZIP)">
  <img src="https://img.shields.io/github/v/release/maforget/ComicRackCE?include_prereleases&logo=GitHub&label=Zip" /></a>
<a href="https://github.com/maforget/ComicRackCE/releases/download/nightly/ComicRackCESetup_nightly.exe" alt="Nightly (EXE)">
  <img src="https://img.shields.io/github/v/release/maforget/ComicRackCE?include_prereleases&logo=GitHub&label=Installer" /></a>
<br>
  <img src="https://img.shields.io/github/release-date-pre/maforget/ComicRackCE?logo=github&display_date=created_at&label=Released" /></a>   
</p>

[![ComicRack Community Edition](https://github.com/maforget/ComicRackCE/assets/11904426/4748925c-662f-4ccd-bfb7-62ec46ae881e)](#readme)
</div>

---

This project aims to revive the legendary Comic Manager, ComicRack, which hasn't been updated in 10 years. Despite attempts to contact the original author, Markus Eisenstöck (cYo), the app was removed from stores, and users had to rely on cracked versions. If Markus reappears and requests this project to be taken down, I will comply.

To support the community, I am releasing the decompiled version as a Community Edition. Although commercial use can't be prevented, I discourage rebranding and selling it. Please keep expectations realistic; major overhauls, like rewriting the entire program or UI, aren't on the horizon. As a hobbyist programmer, I can handle most code but with time. If you're eager for a new feature, I encourage you to consider implementing it yourself—it's what makes this the Community Edition.

New Features are listed [here](https://github.com/maforget/ComicRackCE/wiki/New-Features). The complete changelog is [here](https://raw.githubusercontent.com/maforget/ComicRackCE/master/ComicRack/Output/Changes.txt).

## Community Collaboration
To collaborate, open an Issue on the tracker or use GitHub discussions. Start with small, focused Pull Requests, avoiding large, vague commits. ChatGPT can help with small code snippets but not with complete rewrites. Use Visual Studio 2022 Community Edition for development, as it's more suitable than VS Code.

To help translate the application, check out the [localization wiki page](https://github.com/maforget/ComicRackCE/wiki/Localization).

## Installation
To install, download the [nightly installer](https://github.com/maforget/ComicRackCE/releases/download/nightly/ComicRackCESetup_nightly.exe "Nightly Release"), double-click it, and follow the instructions. <br />
You can also install it via winget `winget install ComicRackCE`.

> [!CAUTION]
> Because of a change with Microsoft Visual C++ Redistributable 2015-2022, if you use the HEIF/AVIF files you will need to have at a minimum version `14.44.35207.0` installed. This should be done automatically by the installer, but if you are using the ZIP file, please be advise that you will need to update it manually. More info [here](https://github.com/maforget/ComicRackCE/issues/106).
>
> Link to latest Visual C++ Redistributable 2015-2022: https://aka.ms/vs/17/release/vc_redist.x64.exe

>[!IMPORTANT]
>* This build is currently under development and may undergo daily changes. Bugs resulting from the decompiling process may still exist, so exercise caution when upgrading.
>* Users have reported false positives from Windows Defender and not every version can be submitted for removal.
>    * Builds provided are automatically compiled by GitHub servers, ensuring that the downloaded file matches the code in this repository.
>* The installer and binaries aren't signed, so it might be blocked by Smart App Control, requiring you to disable it.
>* SmartScreen might also popup, requiring you to click More Info → Run Anyway to run the installer. This is again only because of the lack of signature.

>[!WARNING]
>* This version introduces new smart list fields not found in classic ComicRack. Do not open a database that utilizes these fields in an older version, as it will reset your database.
>* Always maintain backups.
>* Some files have moved location, when using the installer the old files should be deleted automatically. If you aren't using the installer, it is recommended to delete the existing files before hand.

>[!TIP]
>* Before installing the Community Edition, uninstalling the original ComicRack is suggested to avoid duplicates in the Open With menu.
>* There is now a built-in [Backup Manager](https://github.com/maforget/ComicRackCE/wiki/Backup-Manager) to help you backup your database.
>* Use the News window within the application to stay informed about the latest builds.
>* Check the [ComicRackCE wiki](https://github.com/maforget/ComicRackCE/wiki) for additional tips and information.

### Upgrading from classic ComicRack

ComicRack Community Edition uses a different data directory than classic ComicRack. In order to transfer your data over:

1. Run ComicRack Community Edition from the link on your Desktop or Start Menu.
2. Once ComicRack has loaded, close it again (check the system tray), this is to create the required folders.
3. Open Windows Explorer.
2. Copy and paste `%appdata%\cYo\ComicRack` into the address bar and press enter. You'll see your existing ComicRack data. Consider making a backup of this directory just in case.
3. Copy all of the contents of this directory.
4. Navigate one directory up and open the `ComicRack Community Edition` directory.
5. Paste your data into this directory and overwrite any existing files.
6. Open ComicRack Community Edition and all your comics/scripts should be there.

Remember that changes in one, will not carry over to the other.

> [!NOTE]
> You might want to update the background & paper texture settings in Book Display Settings (and in any saved Workspaces). Since the path of the textures are hardcoded they will still refer to the original ComicRack install location.

## Plugins

Check out my plugins for ComicRack Community Edition:

- **[Android Client](https://github.com/maforget/ComicRackKeygen/releases/tag/1.0)**: Works with the Community Edition and Android 14 (requires ADB installation for 14+). ~Includes a Keygen and Support Pack for the original ComicRack, but these are~ (no longer needed for the Community Edition).
- **[Amazon Scraper](https://github.com/maforget/ComicRack_AmazonScrapper)**: Scrapes data from Amazon books (formerly Comixology library).
- **[Data Manager](https://github.com/maforget/CRDataManager)**: Lets you manipulate ComicRack data and fixes bugs from the latest v2 release.
- <del> **[Backup Manager](https://github.com/maforget/cr-backup-manager)**: Automates the backup of the ComicRack library file, supporting the Community Edition, Portable mode, and alternate configurations.</del> It is now built-in directly in the program.
- **[MangaUpdate Mini Scraper](https://github.com/maforget/ComicRack_MangaUpdateScraper)**: A mini scraper for mangaupdates.com, fetching genres (additional fields can be enabled manually).
- **[Bédéthèque Scraper v2](https://github.com/maforget/Bedetheque-Scrapper-2)**: Scrapes data from the French BD site Bédéthèque.
- **[Find Image Resolution](https://github.com/maforget/ComicRack_FindImageResolution)**: Determines the resolution of a comic. Right-click => Automation => Find Image Resolution (.NET). Configuration is in File => Automation => Find Image Resolution (.NET) Config.
- **[fullscreen.py](https://gist.githubusercontent.com/maforget/186a99205140acd3f7d3328ad1466e62/raw/8c7c0ecab28fb9a6037adbe19ff553e3597cccd6/fullscreen.py)**: Automatically fullscreens the application when opening a book or starting the app (depending on your settings). Copy the file to `%programfiles%\ComicRack Community Edition\Scripts` or `%appdata%\cYo\ComicRack Community Edition\Scripts`.
- **[DrawCheckedThumbnails.py](https://gist.githubusercontent.com/maforget/5167a4fa73a07cdace8334bb97c28e6b/raw/03bd69b2981ad95d7fedf8833a98aec055b8d969/DrawCheckedThumbnails.py)**: Draws a red checkmark in the upper-left corner of the thumbnail for comics that are marked as checked. Copy the file to `%programfiles%\ComicRack Community Edition\Scripts` or `%appdata%\cYo\ComicRack Community Edition\Scripts`.
- **[comicrack-copy-move-field](https://github.com/maforget/comicrack-copy-move-field)**: Moves or copies info from one field to another, either replacing or appending to the destination field. Updates include support for copying or moving dates.

**You should also consider installing the [ComicVine Scraper](https://github.com/cbanack/comic-vine-scraper/releases/latest), [Library Organizer](https://github.com/Stonepaw/comicrack-library-organizer/releases/latest) and [FromDucks](https://github.com/ducksmanager/ComicRack_FromDucks) plugins.**

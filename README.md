<p align="center"><img src="docs/banner.png" alt="GhostKey: a small ghost carrying a lantern key towards a ruined castle under a full moon"></p>

<p align="center">
<a href="https://github.com/sameeralhindi/GhostKey/releases/latest"><img src="https://img.shields.io/github/v/release/sameeralhindi/GhostKey?label=download&color=c98a2b" alt="Latest release"></a>
<a href="https://github.com/sameeralhindi/GhostKey/releases"><img src="https://img.shields.io/github/downloads/sameeralhindi/GhostKey/total?color=35575a" alt="Downloads"></a>
<a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-35575a" alt="License: GPL-3.0"></a>
<img src="https://img.shields.io/badge/platform-Windows%2011-35575a" alt="Windows 11">
<img src="https://img.shields.io/badge/internet-never-35575a" alt="Never uses the internet">
</p>

**GhostKey is a free, offline password manager for Windows 11.** Press your hotkey, click a password, and it is typed into the box you were in. The pop-up is gone before you look up. No copy and paste, no account, no cloud.

**Created by Wahaj x Sameer**

<p align="center"><img src="docs/ghostkey.webp" alt="The Fantasy look in motion: the ghost floats and blinks, its lantern flickers, bats cross the moon"></p>

**Download:** get `GhostKey.exe` from the [latest release](https://github.com/sameeralhindi/GhostKey/releases/latest). One file, nothing to install.

## What it does

- **Any key is the hotkey.** One key or a combination, pressed once, twice or three times. It starts as Left Ctrl, twice.
- **Click to type.** The password goes straight into the box you came from, letter by letter, in any language. The clipboard is never used.
- **Or fill the whole login.** One click can type the username, Tab and the password, and press Enter if you like. Choose it in Settings, or use the right-click menu any time.
- **Password generator.** 12 to 32 characters, with or without symbols.
- **More than passwords.** Keep cards, Wi-Fi passwords and notes too, sort them into folders, and pin favorites to the top.
- **Import.** Bring in your passwords from Chrome, Edge, Firefox or another password manager.
- **Your size, your place.** Drag any edge to resize it, drag the top or bottom to move it, and make it see-through. GhostKey remembers all three.
- **Automatic backups.** Pick a folder, such as one in your cloud drive. GhostKey keeps an encrypted copy for each of the last 10 days you changed something.
- **Small and quick.** A pop-up, not a full window. Start typing to search, then press Enter.
- **Two looks.** *Fantasy*, a moving painting with a lantern-lit ghost, or *Professional*, plain and quiet. Each comes in light and dark, and you can switch at any time in Settings.
- **Locks itself.** After 5, 15 or 60 minutes, when Windows locks, and when the PC sleeps.
- **Stays out of the way.** It waits in the tray and can start with Windows.

## Screenshots

*All names below are made up.*

| Fantasy, night | Fantasy, dawn |
|---|---|
| ![Password list in the Fantasy look, dark](docs/screenshots/fantasy-night.png) | ![Password list in the Fantasy look, light](docs/screenshots/fantasy-dawn.png) |
| **Professional, light** | **Professional, dark** |
| ![Password list in the Professional look, light](docs/screenshots/professional-light.png) | ![Password list in the Professional look, dark](docs/screenshots/professional-dark.png) |
| **First run** | **Adding a login, with the generator** |
| ![Creating the master login](docs/screenshots/first-run.png) | ![Adding a login with a generated password](docs/screenshots/add.png) |
| **A card** | **A note** |
| ![Editing a card](docs/screenshots/card.png) | ![Reading a note](docs/screenshots/note.png) |
| **Settings, Fantasy** | **Settings, Professional** |
| ![Hotkey, presses, lock time, look and dark mode](docs/screenshots/settings.png) | ![The same settings in the Professional look](docs/screenshots/settings-professional.png) |

## Get started

1. Put `GhostKey.exe` in the folder where it will stay, such as `Documents\GhostKey`. Your encrypted vault is saved next to it.
2. Open it and create your master login. **It cannot be recovered if you forget it.**
3. Add a password. Only the password itself is needed; the name and username are optional. Then click any password box, press Left Ctrl twice, and click the password you want.

Windows may warn you the first time, because the app is not signed with a paid certificate. Choose **More info**, then **Run anyway**, or build it yourself.

**Import your passwords**

1. Export them as a CSV file:
   - **Google / Chrome:** open `chrome://password-manager/settings` and choose *Download file* next to *Export passwords*.
   - **Edge:** open `edge://wallet/passwords`, then the menu, then *Export passwords*.
   - **Firefox:** open `about:logins`, then the menu, then *Export passwords*.
   - **Bitwarden, 1Password, LastPass, KeePass and others:** export as CSV.
2. In GhostKey, open Settings, then *Import passwords*, and choose the file.
3. That file shows every password to anyone who opens it. GhostKey offers to delete it when it is done.

GhostKey does not read passwords straight out of your browser. Browsers lock them against other programs, and only malware goes around that.

**Back up** by choosing a folder under Backups in Settings, or copy `vault.ghost` somewhere safe yourself.

**Restore a backup:** exit GhostKey from the tray, move the old `vault.ghost` aside, copy the backup next to `GhostKey.exe` and rename it to `vault.ghost`. It opens with the master login you had on that day.

## Security

- The vault is encrypted with AES-256 and protected against tampering with HMAC-SHA256.
- The key comes from your username and master password through PBKDF2-HMAC-SHA512, 300,000 rounds. Neither the password nor the key is ever saved.
- GhostKey contains no network code. If your backup folder belongs to a cloud drive, that program uploads the encrypted copy.
- Typing stops at once if another window comes to the front.
- **It has not been independently audited.** Like any password manager, it cannot protect you from malware already running on your PC.

## Good to know

- Windows blocks typing into programs that run as administrator, unless GhostKey runs as administrator too.
- Full login works where the username and password are on one page. On sites that ask for them one at a time, right-click and type each on its own.
- The Fn key on most laptops never reaches Windows, so it cannot be the hotkey.
- To undo your size, position and opacity, right-click the ghost in the tray and choose *Reset size, position and opacity*.
- The motion stops when the pop-up is hidden, and stays off if *Animation effects* is off in Windows settings.

## Build it

Run `build.bat`. It uses the C# compiler that comes with Windows, so there is nothing to install. It runs the tests, then writes `release\GhostKey.exe`.

| File | What is in it |
|---|---|
| `Vault.cs` | Encryption and safe saving |
| `Taps.cs`, `Native.cs` | The hotkey, and typing into other windows |
| `App.cs` | The app itself |
| `Fantasy.xaml`, `Professional.xaml` | The two looks |
| `make_art.py`, `make_icon.py` | Paint the scenes and the logo (Python, Pillow, NumPy) |
| `Tests.cs`, `Shots.cs` | Tests, and pictures of every screen |

## License

[GPL-3.0](LICENSE). Copyright 2026 Wahaj x Sameer.

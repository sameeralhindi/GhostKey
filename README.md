<img src="logo-full.png" width="96" alt="GhostKey logo">

# GhostKey

An offline password manager for Windows 11. Press your hotkey, click a password, and it is typed into the box you were in. No copy and paste, no account, no internet.

**By Wahaj x Sameer**

![Fantasy look](docs/fantasy.png)

![Professional look](docs/professional.png)

## Use it

1. Put `GhostKey.exe` in the folder where it will stay. The encrypted vault is saved next to it.
2. Open it and create your master login. **It cannot be recovered if you forget it.**
3. Click any password box, press Left Ctrl twice, then click the password you want.

In Settings you can choose any key or combination, one, two or three presses, when it locks itself, and the look: Fantasy or Professional, each light or dark.

To back up, copy `vault.ghost` somewhere safe.

## How it protects your passwords

- The vault is encrypted with AES-256 and checked with HMAC-SHA256. The key comes from your master login through PBKDF2-HMAC-SHA512, 300,000 rounds.
- It locks after a set time, when Windows locks, and when the PC sleeps.
- It stops typing at once if another window comes to the front.
- It has not had an independent security audit.

Windows blocks typing into programs that run as administrator unless GhostKey runs as administrator too.

## Build it

Run `build.bat`. It uses the compiler that comes with Windows, so there is nothing to install. It runs the tests, then writes `release\GhostKey.exe`.

# πMPC Manager 2

![πMPC Manager 2](docs/screenshot.jpg)

A small Windows app to install, update, save, restore and uninstall VST2 plugins on an Akai MPC or Force over SSH, with a real progress bar and a full rollback if anything goes wrong.

**Download:** `MPCManager2.exe` from the [latest release](https://github.com/timomacquis/piMPCManager/releases/latest). One file, nothing to install.

> Tested on an Akai Force Gen1 (MPC OS 3.10). Gen2 (aarch64) devices are supported by the code but **not tested on a device**.

πMPC Manager 2 installs, updates, saves, restores and uninstalls VST2 apps on Akai MPC and Force devices with SSH access, from any Windows PC.

## Requirements

- Windows 10 or 11. Nothing to install: the app uses the OpenSSH Client and .NET Framework 4 shipped with Windows.
- If Windows reports the OpenSSH Client as missing: Settings › Apps › Optional features › OpenSSH Client.
- The device must accept SSH connections as `root` (modified firmware).

## Files on the PC

| What | Where |
|---|---|
| Log | `Documents\PiMPCManager\Log.txt` (button **Log**) |
| Backups | `Documents\PiMPCManager\Backups\` |
| Settings and trusted devices | `%LOCALAPPDATA%\PiMPCManager\` |

## Connecting

- **Auto-detect** finds the last device used by its network (MAC) address every 30 s, then tries its last IP address. The first time, type the IP address.
- For another device, type its IP address and click **Connect**.
- The first time a device is seen on a PC, its key fingerprint is shown. Check it, then click **Yes** to trust the device. A device whose key changes is never accepted silently.
- The status shows the device name, its processor (`armv7l` = Gen1, `aarch64` = Gen2) and its address.
- The inventory lists each app with its **Version**, **Size** (whole folder) and **Date** (last change of the folder on the device, that is its last install or update, in the PC's local time), then its **Location**.

## Install and update

1. Click **Select ZIP…** and choose the package. The ZIP is checked (manifest, ARM binary, SHA-256) without changing anything.
2. The app compares it with the inventory:
   - not installed: **Install** lights up;
   - already installed: **Update** lights up and shows the version change (`Update 0.1.2 → 0.1.3`, or `Reinstall` for the same version).
3. **Autosave** (checked by default) saves the installed version to Backups before an update or an uninstall.
4. An update replaces the app folder entirely with the ZIP content. User presets saved from the device live in `Plugin Presets`, outside the app folder, and are never touched.
5. Steps: check, autosave, upload, copy and SHA-256 check of every file, MPC stop, folder swap, MPC restart, inventory check. The bar goes from 0 to 100 % and shows the files.

Accepted packages: MPC Catalog portable ZIP (ARMv7) and direct VST2 ZIP (a folder with `plugin.json`, `file32` for Gen1, `file64` for Gen2). The binary must match the device processor. Limit: 300 MB unpacked, fewer than 20 000 entries. Scripts inside the ZIP are never run; the plugin itself contains native code loaded by MPC, so only use trusted sources.

## Save, restore, uninstall

- **Save an app**: select an app of `/sdcard/VST2 Plugins` and click the button. The ZIP is named with the app name, version, date and time, and checked after writing.
- **Restore from ZIP…**: choose a backup; it is installed like an update.
- **Uninstall**: select an app, confirm. The folder is moved aside, MPC restarts, then the files are deleted.

## Safety

- If anything fails, everything placed is removed, the previous version is put back and MPC is restarted. The window shows `Rolled back`.
- **No response for 120 s**: the operation stops and the device rolls back on its own.
- Total limits: 240 s for a backup, 720 s for an install, update, uninstall or recovery. SSH connection: 6 s.
- Every operation works in a temporary folder `/sdcard/.fm2-…` on the device. At each connection and **Refresh**, the app checks these folders:
  - harmless leftovers are cleaned automatically and written to the log;
  - an operation interrupted in the middle of the swap is shown in a yellow strip: **Recover** puts back the state from before, **Discard** keeps the current state and finishes the operation.
- Temporary folders of version 1 (`/sdcard/.fm-…`) are listed in the log and left untouched.

## Building

Run `Compiler.ps1` in PowerShell. It builds `MPCManager2.exe` from `MPCManager2.cs`, `Engine.cs` and `force-script.sh` (the script run on the device, embedded in the exe).

## Licence

[MIT](LICENSE).

This tool is not affiliated with or endorsed by Akai Professional or inMusic. MPC and Force are trademarks of their owners.

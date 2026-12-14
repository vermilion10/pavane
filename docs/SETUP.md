# Device setup

This guide runs the game client against Pavane on a rooted Android phone. The phone's traffic for the game's servers is redirected to Pavane on your PC over USB, and a Frida script adjusts the client at runtime. The APK itself is never modified.

## Requirements

**Phone**

- Rooted arm64 Android device. A root `adb shell` or `su` both work.
- The global client, `com.dgames.g65002002.google` version 1.2.217, installed and opened once.
- [frida-server](https://github.com/frida/frida/releases) 16.7.19 for `android-arm64`, copied to `/data/local/tmp/frida-server` and made executable.

**PC**

- .NET 10 SDK
- Android platform tools (`adb`)
- Python 3.10 or newer with `frida==16.7.19`
- The 241 decrypted master data tables for 1.2.217, in one folder

Connect the phone straight to a USB port on the PC. Hubs and PD chargers can reset the USB connection, which drops Frida and the port forwarding.

Emulators are not supported. On x86 emulators the game's native code runs through ARM translation, and Frida cannot hook it there.

## 1. Generate certificates

```bash
dotnet run --project tools/certgen -- certs
```

This writes your own local CA and a server certificate for the game's hosts into `certs/`. Keep `certs/ca.key` private.

## 2. Build the master data archive

```bash
dotnet run --project tools/mkzip -- tools/mkzip/entry_names.txt masterdata.zip pavane /path/to/MasterData-1.2.217
```

The archive uses the password `pavane`, which the server hands to the client.

## 3. Start the servers

Set the environment variables, then start each server in its own terminal.

| Variable | Value |
| --- | --- |
| `PAVANE_HTTPS_PFX` | `certs/pavane.pfx` |
| `PAVANE_MASTERDATA_PWD` | `pavane` |
| `PAVANE_MASTERDATA_DIR` | the folder with the 241 decrypted tables |

```bash
dotnet run -c Release --project Pavane.SdkServer
```

```bash
dotnet run -c Release --project Pavane.GameServer
```

## 4. Prepare the phone

```bash
pip install frida==16.7.19
python device/pavane_device.py setup --certs certs
python device/pavane_device.py masterdata masterdata.zip
```

`setup` redirects the game's hosts to the PC, installs your CA in the system certificate store, starts frida-server and forwards ports 5000, 5001 and 8443. The redirect and the CA reset when the phone restarts, so run `setup` again after a reboot. If USB reconnects, run `python device/pavane_device.py forward` to restore the port forwarding.

Use `-s <serial>` before the command when more than one device is connected, and `--frida-server <path>` if frida-server is somewhere else.

## 5. Launch the game

```bash
python device/pavane_device.py launch
```

The script starts the game, attaches `device/pavane.js` a few seconds later and keeps it attached. Starting the game through Frida directly gets it closed by its anti-tamper check, so the script always attaches to the running process. Tap the title screen when it appears; the game logs in as a local guest and loads the home screen.

The script:

- makes the client use plain gRPC to the game server,
- accepts the terms of service screen without showing it,
- turns off web views, including the in-game announcement page, which crash on many custom ROMs.

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| `attach failed: device is gone` | USB reconnected. Check the cable, then run `forward` and `launch` again. |
| "Unknown error" or no response at login | Port forwarding is missing. Run `forward`. |
| Stuck at the first loading screen | The CA or host redirect is missing, usually after a reboot. Run `setup`. |
| The server logs `Stubbed RPC ...` | That feature has no implementation yet; the client gets an empty reply. |

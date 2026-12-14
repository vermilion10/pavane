import argparse
import pathlib
import subprocess
import sys
import time

PACKAGE = "com.dgames.g65002002.google"
MASTER_DATA_VERSION = "ed4d5e1d-c659-4939-8afd-401c459ee3a1"
DEVICE_DIR = "/data/local/tmp/pavane"
FORWARDED_PORTS = (5000, 5001, 8443)
GAME_HOSTS = (
    "lcx-prod-dot-score.mobage.world",
    "lcmx-ps.mobage.world",
    "lcmx-dstore.mobage.world",
    "lcmx-pp-cdn.mobage.world",
    "score-ww-player-public-api-obt.mobage.world",
)
HERE = pathlib.Path(__file__).resolve().parent

SETUP_SCRIPT = r"""
D={dir}
HASH={hash}
umount /system/etc/hosts 2>/dev/null
chcon u:object_r:system_file:s0 $D/hosts
mount --bind $D/hosts /system/etc/hosts
iptables -t nat -C OUTPUT -p tcp -d 127.0.0.1 --dport 443 -j REDIRECT --to-ports 8443 2>/dev/null || iptables -t nat -A OUTPUT -p tcp -d 127.0.0.1 --dport 443 -j REDIRECT --to-ports 8443
CDIR=/system/etc/security/cacerts
[ -d /apex/com.android.conscrypt/cacerts ] && CDIR=/apex/com.android.conscrypt/cacerts
if [ ! -f $CDIR/$HASH.0 ]; then
  rm -rf $D/cacerts; mkdir -p $D/cacerts
  cp $CDIR/* $D/cacerts/; cp $D/$HASH.0 $D/cacerts/; chmod 644 $D/cacerts/*
  mount -t tmpfs tmpfs $CDIR
  cp $D/cacerts/* $CDIR/; chown root:root $CDIR/*; chmod 644 $CDIR/*; chcon u:object_r:system_file:s0 $CDIR/*
  for z in $(pidof zygote64) $(pidof zygote); do
    nsenter -t $z -m -- /system/bin/sh -c "mount -t tmpfs tmpfs $CDIR; cp $D/cacerts/* $CDIR/; chmod 644 $CDIR/*; chcon u:object_r:system_file:s0 $CDIR/*"
  done
fi
echo "hosts: $(grep -c mobage /system/etc/hosts) entries"
echo "redirect: $(iptables -t nat -S OUTPUT | grep -c 'to-ports 8443') rule"
echo "ca: $(ls $CDIR/$HASH.0 2>/dev/null)"
"""


class Device:
    def __init__(self, serial):
        self.serial = serial
        self._root = None

    def adb(self, *args, check=True):
        command = ["adb"] + (["-s", self.serial] if self.serial else []) + list(args)
        result = subprocess.run(command, capture_output=True, text=True)
        if check and result.returncode != 0:
            sys.exit(f"adb {' '.join(args)} failed: {result.stderr.strip() or result.stdout.strip()}")
        return result.stdout.strip()

    def root_shell(self, command):
        if self._root is None:
            self._root = self.adb("shell", "id -u") == "0"
        if self._root:
            return self.adb("shell", command)
        return self.adb("shell", f"su -c '{command}'")

    def pid(self):
        out = self.adb("shell", "pidof", PACKAGE, check=False)
        return int(out.split()[0]) if out else None


def setup(device, args):
    certs = pathlib.Path(args.certs)
    ca_files = sorted(certs.glob("*.0"))
    if not ca_files:
        sys.exit(f"no <hash>.0 CA file in {certs}; run tools/certgen first")
    ca = ca_files[0]

    hosts = HERE / "hosts.generated"
    hosts.write_text("127.0.0.1 localhost\n::1 ip6-localhost\n" + "".join(f"127.0.0.1 {h}\n" for h in GAME_HOSTS), newline="\n")
    script = HERE / "setup.generated.sh"
    script.write_text(SETUP_SCRIPT.format(dir=DEVICE_DIR, hash=ca.stem), newline="\n")

    device.root_shell(f"mkdir -p {DEVICE_DIR}; chmod 777 {DEVICE_DIR}")
    for local, name in ((hosts, "hosts"), (ca, ca.name), (script, "setup.sh")):
        device.adb("push", str(local), f"{DEVICE_DIR}/{name}")
    hosts.unlink()
    script.unlink()

    print(device.root_shell(f"sh {DEVICE_DIR}/setup.sh"))

    if args.frida_server:
        if not device.root_shell(f"pidof {pathlib.PurePosixPath(args.frida_server).name} || true"):
            device.root_shell(f"{args.frida_server} -D >/dev/null 2>&1 </dev/null &")
            time.sleep(2)
        print("frida-server:", device.root_shell(f"pidof {pathlib.PurePosixPath(args.frida_server).name} || echo not running"))

    forward(device)


def forward(device, _args=None):
    for port in FORWARDED_PORTS:
        device.adb("reverse", f"tcp:{port}", f"tcp:{port}")
    print("adb reverse:", ", ".join(str(p) for p in FORWARDED_PORTS))


def masterdata(device, args):
    target = f"/sdcard/Android/data/{PACKAGE}/files/masterdata/{MASTER_DATA_VERSION}"
    device.adb("shell", f"mkdir -p /sdcard/Android/data/{PACKAGE}/files/masterdata")
    device.adb("push", args.zip, target)
    print("pushed", args.zip, "->", target)


def launch(device, args):
    import frida

    source = pathlib.Path(args.script).read_text(encoding="utf-8")
    manager = frida.get_device_manager()

    def frida_device():
        return manager.get_device(device.serial, timeout=10) if device.serial else frida.get_usb_device(timeout=10)

    target = frida_device()
    for attempt in range(1, args.attempts + 1):
        print(f"attempt {attempt}/{args.attempts}: launching", flush=True)
        device.adb("shell", "am", "force-stop", PACKAGE)
        time.sleep(1.5)
        device.adb("shell", "monkey", "-p", PACKAGE, "-c", "android.intent.category.LAUNCHER", "1")
        time.sleep(args.attach_delay)

        pid = device.pid()
        if pid is None:
            print("the game did not start; retrying", flush=True)
            continue

        try:
            session = target.attach(pid)
        except Exception as error:
            print(f"attach failed: {error}; retrying", flush=True)
            target = frida_device()
            continue

        detached = []
        session.on("detached", lambda reason, *_: detached.append(str(reason)))
        script = session.create_script(source)
        script.on("message", lambda message, _data: print("[hook]", message.get("payload", message.get("stack")), flush=True))
        script.load()
        print(f"attached to pid {pid}", flush=True)

        started = time.time()
        while not detached and time.time() - started < args.startup_window:
            time.sleep(0.5)
        if detached:
            print(f"the game closed during startup ({detached[0]}); retrying", flush=True)
            continue

        print("running; press Ctrl+C to stop", flush=True)
        try:
            while not detached:
                time.sleep(0.5)
            print(f"the game closed ({detached[0]})")
        except KeyboardInterrupt:
            session.detach()
        return
    sys.exit("could not keep the game running with Frida attached")


def main():
    parser = argparse.ArgumentParser(description="Prepare an Android device for Pavane and launch the game.")
    parser.add_argument("-s", "--serial", help="adb serial of the device (default: the only connected device)")
    commands = parser.add_subparsers(dest="command", required=True)

    p = commands.add_parser("setup", help="redirect the game's hosts, install the CA, start frida-server, forward ports")
    p.add_argument("--certs", required=True, help="directory written by tools/certgen")
    p.add_argument("--frida-server", default="/data/local/tmp/frida-server", help="frida-server path on the device; empty to skip")
    p.set_defaults(run=setup)

    p = commands.add_parser("forward", help="re-create the adb reverse port forwards")
    p.set_defaults(run=forward)

    p = commands.add_parser("masterdata", help="push a master data ZIP built with tools/mkzip")
    p.add_argument("zip")
    p.set_defaults(run=masterdata)

    p = commands.add_parser("launch", help="start the game and attach the Frida script")
    p.add_argument("--script", default=str(HERE / "pavane.js"))
    p.add_argument("--attach-delay", type=float, default=8.0, help="seconds between launch and attach")
    p.add_argument("--startup-window", type=float, default=50.0, help="seconds the game must survive to count as started")
    p.add_argument("--attempts", type=int, default=8)
    p.set_defaults(run=launch)

    args = parser.parse_args()
    args.run(Device(args.serial), args)


if __name__ == "__main__":
    main()

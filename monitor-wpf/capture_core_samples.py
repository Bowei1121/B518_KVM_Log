"""Loopback-only capture: independent ephemeral Core, documentation IPs, no KVM access."""
import json
import socket
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "host-app"))
from device_registry import DeviceRegistry
from tcp_server import TcpJsonServer


class OfflinePool:
    """Only the read-only methods used by core_status; no network implementation."""
    def get_active_ips(self):
        return []

    def active_count(self):
        return 0

    async def start(self):
        pass

    async def close_all(self):
        pass


def capture(count):
    ids = [f"DFU-{i+1:02}" for i in range(6)] + ["FCT-01", "BT-01"] if count == 8 else [f"DFU-{i+1:02}" for i in range(count)]
    devices = {device: {"station": device.split("-")[0], "kvm_ip": f"192.0.2.{i+1}", "channels": 4}
               for i, device in enumerate(ids)}
    # Omit the registry for the server default DeviceRegistry([]); file validation rejects empty lists.
    registry_options = {"device_registry": DeviceRegistry.from_text(json.dumps(devices))} if count else {}
    server = TcpJsonServer(host="127.0.0.1", port=0, kvm_pool=OfflinePool(), **registry_options)
    records = []
    try:
        server.start()
        with socket.create_connection(server.server_address, timeout=3) as sock:
            wire = sock.makefile("rb")
            for command, version in [("ping", "1.0"), ("core_status", "1.0"), ("core_status", "invalid")]:
                request = {"protocol_version": version, "req_id": f"capture-{count}-{command}-{version}", "device": "", "cmd": command}
                sock.sendall((json.dumps(request) + "\n").encode("utf-8"))
                response = json.loads(wire.readline())
                records.append({"request": request, "response": response})
    finally:
        server.stop()
        server.wait(5)
    return records


if __name__ == "__main__":
    artifact = {"source": "Python TcpJsonServer loopback", "commit": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
                "method": "capture_core_samples.py; OfflinePool; ephemeral port; default empty registry or validated synthetic registry; real Python replies",
                "dynamic_fields": ["req_id", "uptime_seconds", "active_connections", "elapsed_sec"],
                "records": [record for count in (0, 8, 3) for record in capture(count)]}
    destination = Path(__file__).parent / "Monitor.Common.Tests/Fixtures/python-core.json"
    destination.write_text(json.dumps(artifact, ensure_ascii=True, indent=2) + "\n", encoding="utf-8")
    print(destination)

"""Verify independent business APIs offline, including route isolation and restart."""
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen

root = Path(__file__).resolve().parents[1]
routes = {"Data": "/api/sources/macro/CPIAUCSL", "Analysis": "/api/agents/macro/profile",
          "Research": "/api/historical/events", "Trading": "/api/orders/recent"}
for business, route in routes.items():
    with tempfile.TemporaryDirectory() as folder:
        with socket.socket() as listener:
            listener.bind(("127.0.0.1", 0))
            port = listener.getsockname()[1]
        address = f"http://127.0.0.1:{port}"
        environment = dict(os.environ, Research__DatabasePath=str(Path(folder) / "research.db"),
                           Research__Enabled="false", DataHub__Enabled="false",
                           ASPNETCORE_ENVIRONMENT="Development", ASPNETCORE_URLS=address,
                           Logging__LogDirectory=str(Path(folder) / "logs"),
                           ALGOTRADER_ADMIN_TOKEN="offline-test-token")
        assembly = root / "src" / f"AlgoTrader.{business}.Api" / "bin/Release/net8.0" / f"AlgoTrader.{business}.Api.dll"
        for attempt in range(2):
            with tempfile.TemporaryFile(mode="w+") as output:
                process = subprocess.Popen(["dotnet", str(assembly)], env=environment, stdout=output, stderr=output)
                try:
                    for _ in range(150):
                        if process.poll() is not None:
                            output.seek(0)
                            raise RuntimeError(output.read())
                        try:
                            with urlopen(address + "/health/ready", timeout=1) as response:
                                assert json.load(response)["status"] == "Healthy"
                                break
                        except (OSError, URLError):
                            time.sleep(.2)
                    else:
                        output.seek(0)
                        raise RuntimeError("Startup timeout: " + output.read())
                    with urlopen(Request(address + route, headers={"X-Admin-Token": "offline-test-token"}), timeout=5) as response:
                        assert response.status == 200, business
                    for other, foreign_route in routes.items():
                        if other == business:
                            continue
                        try:
                            urlopen(Request(address + foreign_route, headers={"X-Admin-Token": "offline-test-token"}), timeout=5)
                        except HTTPError as error:
                            assert error.code == 404, (business, other, error.code)
                        else:
                            raise AssertionError(f"{business} exposed {other}'s route")
                finally:
                    process.terminate()
                    try:
                        process.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        process.wait()
        print(f"PASS: {business} API startup/restart and isolated authenticated routes")

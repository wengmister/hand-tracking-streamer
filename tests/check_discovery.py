"""Exercise the C# discovery client and Python responder on loopback only."""

import socket
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scripts.discovery import response

with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as responder:
    responder.bind(("127.0.0.1", 0))
    responder.settimeout(8)
    with subprocess.Popen(
        ["dotnet", sys.argv[1], "--probe", str(responder.getsockname()[1])]
    ) as client:
        request, peer = responder.recvfrom(512)
        answer = response(request, 8123)
        assert answer
        responder.sendto(answer, peer)
        assert client.wait(timeout=5) == 0
print("Loopback discovery passed")

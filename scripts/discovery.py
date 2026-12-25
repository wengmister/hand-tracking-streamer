"""Opt-in HTS TCP host advertisement. Run next to a custom receiver or via --discover."""

import argparse
import logging
import re
import socket
import threading

DISCOVERY_PORT = 39090


def response(query: bytes, port: int) -> bytes | None:
    match = re.fullmatch(rb"HTS-FIND/1 ([0-9a-f]{32})", query)
    if not match or not 1 <= port <= 65535:
        return None
    return b"HTS-HOST/1 " + match.group(1) + b" " + str(port).encode("ascii")


def advertise(port: int) -> None:
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as responder:
        responder.bind(("0.0.0.0", DISCOVERY_PORT))
        logging.info("Advertising TCP port %d on UDP %d", port, DISCOVERY_PORT)
        while True:
            try:
                packet, peer = responder.recvfrom(1024)
                reply = response(packet, port)
                if reply:
                    responder.sendto(reply, peer)
            except ConnectionResetError:
                continue


def start_discovery(protocol: str, host: str, port: int) -> None:
    if protocol != "tcp" or host != "0.0.0.0" or not 1 <= port <= 65535:
        raise SystemExit("--discover requires TCP on 0.0.0.0 and a valid port")
    threading.Thread(target=advertise, args=(port,), daemon=True).start()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=8000)
    args = parser.parse_args()
    if not 1 <= args.port <= 65535:
        parser.error("port must be in 1..65535")
    logging.basicConfig(level=logging.INFO)
    advertise(args.port)

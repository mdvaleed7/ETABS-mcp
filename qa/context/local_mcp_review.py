"""Private Dot local read-only recipe for the exact published MCP v3.0.1 binaries.

No installer, client registration, API keys, network or CSI launching. Run only
on the user's authorized machine. This is not a registered native Dot tool.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import ntpath
import os
from pathlib import Path
from queue import Queue, Empty
import subprocess
import sys
from threading import Thread

PUBLISHED_SHA = {
    "etabs": "E929F06F328AE49C88F43BC16A245D5D2B4BF1CA06B258689D0867D3052B03B9",
    "safe": "3FC990E0506735DDB626E79704E2C8F8F33BD569D167A3CA5C94C4483D61A6D0",
}
MAX_LINE = 1024 * 1024


def verify_binary(path: Path, product: str) -> None:
    if not path.is_absolute() or not path.is_file():
        raise ValueError("Specify absolute path to exact published local executable.")
    with path.open("rb") as f:
        actual = hashlib.file_digest(f, "sha256").hexdigest().upper()
    if actual != PUBLISHED_SHA[product]:
        raise ValueError("Executable SHA-256 does not match reviewed v3.0.1 binary.")


def model_identity(path: str) -> str:
    # Accept only explicit, absolute local Windows drive paths. No basename,
    # prefix, wildcard, UNC/device or .\$et alias fallback.
    drive, tail = ntpath.splitdrive(path)
    if len(drive) != 2 or drive[1] != ":" or not tail.startswith(("\\", "/")):
        raise ValueError("A full local Windows model path is required.")
    return ntpath.normcase(ntpath.normpath(path))


def check_status(data: dict, expected_path: str, units: str, locked: bool, version: int) -> None:
    if (data.get("connected") is not True or
            data.get("connection_mode") != "AttachedToExisting" or
            not isinstance(data.get("model_file"), str) or
            model_identity(data["model_file"]) != model_identity(expected_path) or
            data.get("present_units") != units or
            data.get("model_is_locked") is not locked or
            data.get("major_version") != version):
        raise ValueError("CSI attachment, model identity, units, lock or version mismatch; no result accepted.")


def parse_tool(result: dict) -> dict:
    if result.get("isError") is not False:
        raise ValueError("MCP tool returned an error.")
    items = result.get("content")
    if not isinstance(items, list) or len(items) != 1 or items[0].get("type") != "text":
        raise ValueError("Unexpected MCP tool content.")
    message = json.loads(items[0]["text"])
    if message.get("status") != "ok" or not isinstance(message.get("data"), dict):
        raise ValueError("MCP payload is unavailable or did not report status=ok.")
    return message["data"]


class Client:
    def __init__(self, executable: Path, timeout: float):
        self.timeout = timeout
        self.proc = subprocess.Popen([str(executable), "--stdio", "--no-auto-attach"],
                                     stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                     stderr=subprocess.DEVNULL, shell=False,
                                     creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        self.replies: Queue = Queue(maxsize=2)
        self.number = 0
        self.reader = Thread(target=self._read, daemon=True)
        self.reader.start()

    def _read(self):
        try:
            while True:
                line = self.proc.stdout.readline(MAX_LINE + 1)
                if not line or len(line) > MAX_LINE:
                    self.replies.put(ValueError("EOF or response exceeded 1 MiB."))
                    return
                self.replies.put(json.loads(line))
        except Exception as e:
            self.replies.put(e)

    def _send(self, request: dict):
        self.proc.stdin.write((json.dumps(request, separators=(",", ":")) + "\n").encode("utf-8"))
        self.proc.stdin.flush()

    def call(self, method: str, params: dict):
        self.number += 1
        self._send({"jsonrpc": "2.0", "id": self.number, "method": method, "params": params})
        try:
            reply = self.replies.get(timeout=self.timeout)
        except Empty:
            raise ValueError("MCP response timeout.") from None
        if isinstance(reply, Exception):
            raise reply
        if not isinstance(reply, dict) or reply.get("jsonrpc") != "2.0" or reply.get("id") != self.number or "error" in reply:
            raise ValueError("MCP protocol error or unexpected response identity.")
        return reply["result"]

    def notify(self, method: str):
        self._send({"jsonrpc": "2.0", "method": method})

    def close(self):
        # EOF is the stdio shutdown mechanism; never request model/host closure.
        if self.proc.stdin and not self.proc.stdin.closed:
            self.proc.stdin.close()
        try:
            self.proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            self.proc.kill()  # Only the exact child MCP process, never CSI.
            self.proc.wait(timeout=5)
        if self.proc.stdout:
            self.proc.stdout.close()


def inspect(client, product: str, expected_model: str, units: str, locked: bool,
            version: int, table: str | None = None, fields: list[str] | None = None,
            limit: int = 50) -> dict:
    if not 1 <= limit <= 250:
        raise ValueError("Limit must be 1..250.")
    if fields and (not table or len(fields) > 50 or len(set(fields)) != len(fields) or
                   any(not f.strip() for f in fields)):
        raise ValueError("Fields require exact table and unique non-empty field keys.")
    init = client.call("initialize", {"protocolVersion": "2024-11-05", "capabilities": {},
                                     "clientInfo": {"name": "optistruct-local-review", "version": "1"}})
    server = init.get("serverInfo", {})
    expected_server = "etabs-mcp-dotnet" if product == "etabs" else "csi-safe-mcp-dotnet"
    if init.get("protocolVersion") != "2024-11-05" or server.get("version") != "3.0.1" or server.get("name") != expected_server:
        raise ValueError("Unexpected MCP protocol, product or version.")
    client.notify("notifications/initialized")
    def tool(suffix, args):
        return parse_tool(client.call("tools/call", {"name": product + "_" + suffix, "arguments": args}))
    tool("connect", {"attach_to_existing": True, "launch_if_needed": False, "version": str(version)})
    def status():
        data = tool("get_status", {})
        check_status(data, expected_model, units, locked, version)
        return data
    status()
    if table:
        response = {"mode": "rows", "fields": fields, "limit": limit} if fields else {"mode": "summary"}
        data = tool("get_table_data", {"table_key": table, "table_response": response})
        # Compact native projection identifies the precise model and units.
        if (data.get("product") != product.upper() or not isinstance(data.get("model"), str) or
                model_identity(data["model"]) != model_identity(expected_model) or
                data.get("present_units") != units or data.get("model_locked") is not locked):
            raise ValueError("Table result provenance mismatch; no result accepted.")
    else:
        data = {"model_identity_verified": True, "product": product, "units": units,
                "locked": locked, "version": version}
    status()
    return data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--product", choices=PUBLISHED_SHA, required=True)
    parser.add_argument("--exe", type=Path, required=True)
    parser.add_argument("--model", required=True)
    parser.add_argument("--units", required=True)
    parser.add_argument("--locked", choices=["true", "false"], required=True)
    parser.add_argument("--version", type=int, required=True)
    parser.add_argument("--table")
    parser.add_argument("--field", action="append")
    parser.add_argument("--limit", type=int, default=50)
    args = parser.parse_args()
    client = None
    try:
        if os.name != "nt":
            raise ValueError("Run this local recipe on the authorized Windows machine.")
        verify_binary(args.exe, args.product)
        model_identity(args.model)
        if not Path(args.model).is_file():
            raise ValueError("Expected local model file does not exist.")
        client = Client(args.exe, timeout=30)
        data = inspect(client, args.product, args.model, args.units,
                       args.locked == "true", args.version, args.table, args.field, args.limit)
        print(json.dumps({"status": "ok", "data": data}, separators=(",", ":")))
        return 0
    except (ValueError, OSError, KeyError, TypeError) as exc:
        # Never dump unexpected host content or private paths on error.
        print(json.dumps({"status": "error", "message": "Guarded MCP review stopped.", "kind": type(exc).__name__}), file=sys.stderr)
        return 2
    finally:
        if client:
            client.close()


if __name__ == "__main__":
    sys.exit(main())

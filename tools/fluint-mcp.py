#!/usr/bin/env python3
"""Connects an AI agent to a running Fluint editor.

Agents start this program and talk to it over standard input and output; it passes every message on to the
MCP server inside Fluint (start Fluint with --mcp). Compared with giving the agent the address directly:

  * the access token is read from Fluint's own file, so it is not copied into the agent's settings;
  * Fluint may be started later, or restarted, while the agent keeps running.

    fluint-mcp.py [folder with mcp-token] [--port 47130]

The folder defaults to output/debug/AnyCPU in this repository. Needs only Python 3.
"""
import argparse
import json
import pathlib
import sys
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
CACHE = pathlib.Path.home() / ".cache" / "fluint-mcp-tools.json"
OFFLINE = "Fluint is not running with --mcp. Start it, for example with ./run.sh --mcp, and try again."


class Offline(Exception):
    pass


class Fluint:
    def __init__(self, folder, port):
        self.token_file = pathlib.Path(folder) / "mcp-token"
        self.url = f"http://127.0.0.1:{port}/mcp"
        self.hello = None  # the agent's own "initialize", repeated when Fluint was restarted
        self.session = None

    def post(self, message):
        try:
            token = self.token_file.read_text().strip()
        except OSError:
            raise Offline from None

        headers = {
            "Content-Type": "application/json",
            "Accept": "application/json, text/event-stream",
            "Authorization": f"Bearer {token}",
            "User-Agent": self.agent(),
        }
        if self.session:
            headers["Mcp-Session-Id"] = self.session

        request = urllib.request.Request(self.url, json.dumps(message).encode(), headers)
        # No proxy: this only ever talks to this computer.
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        try:
            with opener.open(request, timeout=300) as response:
                self.session = response.headers.get("Mcp-Session-Id") or self.session
                body = response.read().decode()
        except urllib.error.HTTPError:
            raise
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            raise Offline from None

        # An answer comes as an event stream: the JSON is on the lines that start with "data:".
        lines = [line[5:].strip() for line in body.splitlines() if line.startswith("data:")]
        return [json.loads(line) for line in lines] or ([json.loads(body)] if body.strip() else [])

    def agent(self):
        info = (self.hello or {}).get("params", {}).get("clientInfo", {})
        return f"{info.get('name', 'agent')}/{info.get('version', '0')}".encode("ascii", "replace").decode()

    def connect(self):
        self.session = None
        answers = self.post(self.hello)
        self.post({"jsonrpc": "2.0", "method": "notifications/initialized"})
        return answers

    def send(self, message):
        method = message.get("method")
        if method == "initialize":
            self.hello, self.session = message, None
            return self.post(message)

        if self.hello and not self.session:
            self.connect()

        try:
            return self.post(message)
        except urllib.error.HTTPError as error:
            if error.code != 404 or not self.hello:
                raise
            self.connect()  # Fluint was restarted and does not know the old session
            return self.post(message)


def offline_answer(message):
    """What to say while Fluint is not there, so that the agent stays connected."""
    method = message.get("method")
    if method == "initialize":
        return {"result": {
            "protocolVersion": message["params"]["protocolVersion"],
            "capabilities": {"tools": {"listChanged": True}},
            "serverInfo": {"name": "fluint", "version": "offline"},
            "instructions": OFFLINE}}
    if method == "ping":
        return {"result": {}}
    if method == "tools/list":
        try:
            return {"result": json.loads(CACHE.read_text())}  # what it offered last time
        except (OSError, ValueError):
            return {"result": {"tools": []}}
    if method == "tools/call":
        return {"result": {"content": [{"type": "text", "text": OFFLINE}], "isError": True}}
    return {"error": {"code": -32000, "message": OFFLINE}}


def main():
    parser = argparse.ArgumentParser(description="Connects an AI agent to a running Fluint editor.")
    parser.add_argument("folder", nargs="?", default=ROOT / "output" / "debug" / "AnyCPU")
    parser.add_argument("--port", type=int, default=47130)
    options = parser.parse_args()
    fluint = Fluint(options.folder, options.port)

    for line in sys.stdin:
        if not line.strip():
            continue
        message = json.loads(line)
        try:
            answers = fluint.send(message)
        except Offline:
            fluint.session = None
            answers = [offline_answer(message)]
        except (urllib.error.HTTPError, ValueError) as error:
            answers = [{"error": {"code": -32000, "message": f"Fluint refused the request: {error}"}}]

        if "id" not in message:
            continue  # a notification has no answer
        for answer in answers:
            if message["method"] == "tools/list" and answer.get("result", {}).get("tools"):
                CACHE.parent.mkdir(parents=True, exist_ok=True)
                CACHE.write_text(json.dumps(answer["result"]))
            print(json.dumps({"jsonrpc": "2.0", "id": message["id"]} | answer), flush=True)


if __name__ == "__main__":
    main()

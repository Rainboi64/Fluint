"""Plays steps.txt in the program for the desktop, and compares the levels with those of the page.

    python3 steps.py play <folder> [port]       starts Fluint from output/debug with a project of its own, keeps the levels in <folder>, and ends it
    python3 steps.py compare <folder> <folder>  the same to the last bit? Only the ids differ, which are made up anew every time.
"""
import json, os, re, subprocess, sys, tempfile, time, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
BUILD = f"{HERE}/../output/debug/AnyCPU"
EMPTY = '{"fluint_level":1,"unit":"metre","axes":"right-handed, x east, y up, z south"}\n'


class Program:
    def __init__(self, port):
        self.url, self.session, self.count = f"http://127.0.0.1:{port}/mcp", None, 0

    def ask(self, method, params, is_question=True):
        self.count += 1
        body = {"jsonrpc": "2.0", "method": method, "params": params, **({"id": self.count} if is_question else {})}
        headers = {"Content-Type": "application/json", "Accept": "application/json, text/event-stream",
                   "Authorization": f"Bearer {open(f'{BUILD}/mcp-token').read().strip()}", **({"Mcp-Session-Id": self.session} if self.session else {})}
        with urllib.request.urlopen(urllib.request.Request(self.url, json.dumps(body).encode(), headers), timeout=90) as answer:
            self.session = answer.headers.get("Mcp-Session-Id") or self.session
            text = answer.read().decode()
        text = "".join(line[5:] for line in text.splitlines() if line.startswith("data:")) or text
        return json.loads(text) if text.strip() else None

    def begin(self):
        self.ask("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "steps", "version": "1"}})
        self.ask("notifications/initialized", {}, False)

    def run(self, command, **arguments):
        answer = self.ask("tools/call", {"name": command, "arguments": arguments})
        result = answer.get("result", answer)
        text = " ".join(part.get("text", "") for part in result.get("content", []))
        if "error" in answer or result.get("isError"):
            raise SystemExit(f"{command}: {text or answer}")
        return text


def play(folder, port):
    os.makedirs(folder, exist_ok=True)
    project = tempfile.mkdtemp(prefix="fluint-steps-")
    os.makedirs(f"{project}/levels")
    open(f"{project}/levels/empty.level", "w").write(EMPTY)
    log = open(f"{project}/log.txt", "w")
    fluint = subprocess.Popen(["dotnet", "Fluint.Editor.Runtime.dll", "--mcp", "--mcp-port", str(port), "--scripted-input", "--project", project, *sys.argv[4:]],
                              cwd=BUILD, stdin=subprocess.DEVNULL, stdout=log, stderr=log)
    try:
        program = Program(port)
        for _ in range(120):
            try:
                program.begin()
                break
            except OSError:
                if fluint.poll() is not None:
                    raise SystemExit(f"Fluint has ended: {open(log.name).read()[-2000:]}")
                time.sleep(0.25)
        time.sleep(2)
        print(program.run("level-open", level="levels/empty.level"))
        waiting = ["wait 20"]
        for line in open(f"{HERE}/steps.txt"):
            for step in (part.strip() for part in line.split(";") if not line.startswith("#")):
                if step.startswith("level "):
                    program.run("window-input", steps="; ".join(waiting))
                    waiting = ["wait 1"]
                    name = step.split()[1]
                    program.run("level-save", file=f"levels/{name}.level", copy=True, overwrite=True)
                    open(f"{folder}/{name}.level", "w").write(open(f"{project}/levels/{name}.level").read())
                    print(name)
                elif step and not step.startswith("picture "):
                    waiting.append(step)
    finally:
        fluint.terminate()
        fluint.wait(20)


def read(path):
    text = open(path).read()
    ids = {}
    return re.sub(r'"[0-9a-f]{16}-[0-9a-f]+"', lambda found: ids.setdefault(found[0], f'"id{len(ids)}"'), text)


def compare(one, other):
    names = sorted(set(os.listdir(one)) | set(os.listdir(other)))
    apart = 0
    for name in names:
        texts = [read(f"{folder}/{name}") if os.path.exists(f"{folder}/{name}") else None for folder in (one, other)]
        apart += texts[0] != texts[1]
        print(f"  {name:20} {'the same' if texts[0] == texts[1] else 'NOT the same'}")
        if texts[0] != texts[1] and all(texts):
            for a, b in zip(*(text.splitlines() for text in texts)):
                at = next((i for i, (x, y) in enumerate(zip(a, b)) if x != y), None)
                if at is not None:
                    print(f"      {a[max(at - 80, 0):at + 60]}\n      {b[max(at - 80, 0):at + 60]}")
    print(f"  {len(names) - apart} of {len(names)} the same to the last bit")
    return apart


if sys.argv[1] == "play":
    play(sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 47401)
else:
    sys.exit(compare(sys.argv[2], sys.argv[3]) != 0)

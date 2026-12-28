"""Shows a folder as a page, on this computer only.

    python3 serve.py <folder> [port]
    python3 serve.py <folder> <port> /Fluint/

Sends the compressed file when there is one beside it, and the two headers without which a page may not have threads. With a third word it
behaves as GitHub Pages does, to try a web site: below that address only, compressed with gzip and nothing else, and without those headers.
"""
import functools, http.server, os, sys, zlib

TYPES = {".wasm": "application/wasm", ".js": "text/javascript", ".mjs": "text/javascript", ".json": "application/json", ".html": "text/html; charset=utf-8"}


class Handler(http.server.SimpleHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def send_head(self):
        path = self.translate_path(self.path)
        if os.path.isdir(path):
            path = os.path.join(path, "index.html")
        coding = None
        for name, ending in (("br", ".br"), ("gzip", ".gz")):
            if name in self.headers.get("Accept-Encoding", "") and os.path.exists(path + ending):
                coding = (name, path + ending)
                break
        try:
            file = open(coding[1] if coding else path, "rb")
        except OSError:
            self.send_error(404)
            return None
        self.send_response(200)
        self.send_header("Content-Type", TYPES.get(os.path.splitext(path)[1], "application/octet-stream"))
        self.send_header("Content-Length", str(os.fstat(file.fileno()).st_size))
        if coding:
            self.send_header("Content-Encoding", coding[0])
        self.end_headers()
        return file

    def end_headers(self):
        self.send_header("Cross-Origin-Opener-Policy", "same-origin")
        self.send_header("Cross-Origin-Embedder-Policy", "require-corp")
        self.send_header("Cache-Control", "no-store")
        super().end_headers()

    def log_message(self, format, *arguments):
        pass


class AsGitHub(http.server.SimpleHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    extensions_map = {**http.server.SimpleHTTPRequestHandler.extensions_map, **TYPES, ".txt": "text/plain; charset=utf-8", ".svg": "image/svg+xml"}
    packed = {}

    def do_GET(self):
        if not self.path.startswith(below):
            return self.send_error(404)
        self.path = self.path[len(below) - 1:]
        path = self.translate_path(self.path)
        if os.path.isdir(path):
            if not self.path.split("?")[0].endswith("/"):
                self.send_response(301)
                self.send_header("Location", below + self.path[1:] + "/")
                self.send_header("Content-Length", "0")
                return self.end_headers()
            path = os.path.join(path, "index.html")
        if not os.path.isfile(path):
            return self.send_error(404)
        kind = self.guess_type(path)
        with open(path, "rb") as file:
            content = file.read()
        length, part = len(content), self.headers.get("Range")
        # Films, pictures and archives go as they are.
        small = "gzip" in self.headers.get("Accept-Encoding", "") and not part and (kind.startswith("text/") or "json" in kind or "wasm" in kind or "svg" in kind)
        if small:
            known = path, os.path.getmtime(path)
            if known not in self.packed:
                pack = zlib.compressobj(6, zlib.DEFLATED, 31)
                self.packed[known] = pack.compress(content) + pack.flush()
            content = self.packed[known]
        first, last = 0, length - 1
        if part:
            begin, end = part.removeprefix("bytes=").split(",")[0].split("-")
            first, last = (int(begin), min(int(end or last), last)) if begin else (max(length - int(end), 0), last)
            content = content[first:last + 1]
        self.send_response(206 if part else 200)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(content)))
        self.send_header("Accept-Ranges", "bytes")
        self.send_header("Cache-Control", "max-age=600")
        if part:
            self.send_header("Content-Range", f"bytes {first}-{last}/{length}")
        if small:
            self.send_header("Content-Encoding", "gzip")
        self.end_headers()
        self.wfile.write(content)

    def log_message(self, format, *arguments):
        pass


below = sys.argv[3] if len(sys.argv) > 3 else ""
folder, port = os.path.abspath(sys.argv[1]), int(sys.argv[2]) if len(sys.argv) > 2 else 47400
print(f"http://127.0.0.1:{port}{below}", flush=True)
http.server.ThreadingHTTPServer(("127.0.0.1", port), functools.partial(AsGitHub if below else Handler, directory=folder)).serve_forever()

"""Shows a folder as a page, on this computer only.

    python3 serve.py <folder> [port]

Sends the compressed file when there is one beside it, and the two headers without which a page may not have threads.
"""
import functools, http.server, os, sys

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


folder, port = os.path.abspath(sys.argv[1]), int(sys.argv[2]) if len(sys.argv) > 2 else 47400
print(f"http://127.0.0.1:{port}", flush=True)
http.server.ThreadingHTTPServer(("127.0.0.1", port), functools.partial(Handler, directory=folder)).serve_forever()

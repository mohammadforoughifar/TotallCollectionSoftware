"""Serve the interactive visit-order header design preview at / (no .NET needed)."""
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import os

ROOT = Path(__file__).resolve().parents[2]
os.chdir(ROOT)


class Handler(SimpleHTTPRequestHandler):
    def do_GET(self):
        if self.path == "/":
            self.send_response(302)
            self.send_header("Location", "/tests/SalesVisit/visit-order-header-preview.html")
            self.end_headers()
            return
        super().do_GET()


if __name__ == "__main__":
    print("Visit order header preview on 0.0.0.0:8765", flush=True)
    ThreadingHTTPServer(("0.0.0.0", 8765), Handler).serve_forever()

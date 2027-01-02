#!/usr/bin/env python3
"""Loopback-compatible reverse proxy that forces enable_thinking=false.

One KVMem llama-server instance can serve both a thinking port and a
non-thinking port.  This proxy is the non-thinking side: it forwards every
request to the direct worker port and, for chat completion POST bodies,
injects chat_template_kwargs.enable_thinking=false.  Streaming responses are
re-chunked as-is so SSE clients keep working.
"""
import argparse
import http.client
import json
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

LISTEN_HOST = "0.0.0.0"
LISTEN_PORT = 8080
UPSTREAM = ("127.0.0.1", 8081)
UPSTREAM_TIMEOUT = 0  # 0 = no timeout; long prompts may prefill for tens of minutes
PRESERVE_THINKING = False


def log(line):
    try:
        print(f"[proxy] {line}", flush=True)
    except Exception:
        pass


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def _cors(self):
        self.send_header("Access-Control-Allow-Origin", "*")
        self.send_header("Access-Control-Allow-Methods", "GET, POST, OPTIONS, HEAD")
        self.send_header(
            "Access-Control-Allow-Headers",
            "authorization, content-type, x-api-key, accept, origin",
        )
        self.send_header("Access-Control-Max-Age", "86400")

    def do_OPTIONS(self):
        log(f">>> {self.client_address[0]} OPTIONS {self.path} (preflight)")
        self.send_response(204)
        self._cors()
        self.send_header("Content-Length", "0")
        self.end_headers()

    def do_HEAD(self):
        self._forward("HEAD")

    def do_GET(self):
        self._forward("GET")

    def do_POST(self):
        self._forward("POST")

    def _inject(self, body):
        try:
            data = json.loads(body.decode("utf-8"))
        except Exception:
            return body, False
        if not isinstance(data, dict):
            return body, False
        streaming = bool(data.get("stream"))
        if PRESERVE_THINKING:
            return body, streaming
        kwargs = data.get("chat_template_kwargs")
        if not isinstance(kwargs, dict):
            kwargs = {}
        kwargs["enable_thinking"] = False
        data["chat_template_kwargs"] = kwargs
        return json.dumps(data, ensure_ascii=False).encode("utf-8"), streaming

    def _forward(self, method):
        client = self.client_address[0]
        log(f">>> {client} {method} {self.path}")
        try:
            length = int(self.headers.get("Content-Length") or 0)
            body = self.rfile.read(length) if length else b""
            is_stream = False
            if method == "POST" and "completions" in self.path and body:
                body, is_stream = self._inject(body)

            headers = {}
            for key, value in self.headers.items():
                lower = key.lower()
                if lower in (
                    "host",
                    "content-length",
                    "connection",
                    "accept-encoding",
                    "transfer-encoding",
                ):
                    continue
                headers[key] = value
            if body:
                headers["Content-Length"] = str(len(body))

            timeout = None if UPSTREAM_TIMEOUT <= 0 else UPSTREAM_TIMEOUT
            conn = http.client.HTTPConnection(UPSTREAM[0], UPSTREAM[1], timeout=timeout)
            conn.request(method, self.path, body=body if body else None, headers=headers)
            resp = conn.getresponse()
            ctype = resp.getheader("Content-Type") or "application/json"

            if is_stream:
                log(f"<<< {client} {self.path} STREAM {resp.status}")
                self.send_response(resp.status)
                self.send_header("Content-Type", ctype)
                self.send_header("Cache-Control", "no-cache")
                self._cors()
                self.send_header("Transfer-Encoding", "chunked")
                self.end_headers()
                total = 0
                try:
                    while True:
                        chunk = resp.read(512)
                        if not chunk:
                            break
                        total += len(chunk)
                        self.wfile.write(("%X\r\n" % len(chunk)).encode())
                        self.wfile.write(chunk)
                        self.wfile.write(b"\r\n")
                        self.wfile.flush()
                    self.wfile.write(b"0\r\n\r\n")
                    self.wfile.flush()
                    log(f"<<< {client} STREAM end {total}B")
                except Exception as exc:
                    log(f"!!! {client} STREAM abort {exc!r}")
                finally:
                    conn.close()
                return

            raw = resp.read()
            conn.close()
            log(f"<<< {client} {self.path} -> {resp.status} {len(raw)}B")
            self.send_response(resp.status)
            self.send_header("Content-Type", ctype)
            self._cors()
            self.send_header("Content-Length", str(len(raw)))
            self.end_headers()
            if method != "HEAD":
                self.wfile.write(raw)
                self.wfile.flush()
        except Exception as exc:
            log(f"!!! {client} {self.path} ERROR {exc!r}")
            try:
                msg = json.dumps({"error": {"message": str(exc)}}).encode()
                self.send_response(502)
                self.send_header("Content-Type", "application/json")
                self._cors()
                self.send_header("Content-Length", str(len(msg)))
                self.end_headers()
                self.wfile.write(msg)
                self.wfile.flush()
            except Exception:
                pass


def main():
    global LISTEN_HOST, LISTEN_PORT, UPSTREAM, UPSTREAM_TIMEOUT, PRESERVE_THINKING
    parser = argparse.ArgumentParser(description="KVMem loopback-to-LAN reverse proxy")
    parser.add_argument("--listen-host", default="0.0.0.0")
    parser.add_argument("--listen-port", type=int, default=8080)
    parser.add_argument("--upstream-host", default="127.0.0.1")
    parser.add_argument("--upstream-port", type=int, default=8081)
    parser.add_argument("--timeout", type=int, default=0,
                        help="upstream read timeout in seconds; 0 = no timeout")
    parser.add_argument("--preserve-thinking", action="store_true",
                        help="forward request bodies unchanged; let the client choose thinking/reasoning_effort")
    args = parser.parse_args()
    LISTEN_HOST = args.listen_host
    LISTEN_PORT = args.listen_port
    UPSTREAM = (args.upstream_host, args.upstream_port)
    UPSTREAM_TIMEOUT = args.timeout
    PRESERVE_THINKING = args.preserve_thinking
    log(f"proxy {LISTEN_HOST}:{LISTEN_PORT} -> {UPSTREAM[0]}:{UPSTREAM[1]} preserve_thinking={PRESERVE_THINKING} (timeout={'none' if UPSTREAM_TIMEOUT <= 0 else str(UPSTREAM_TIMEOUT) + 's'})")
    server = ThreadingHTTPServer((LISTEN_HOST, LISTEN_PORT), Handler)
    server.daemon_threads = True
    server.serve_forever()


if __name__ == "__main__":
    main()

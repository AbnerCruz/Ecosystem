#!/usr/bin/env python3
"""Loopback-only admission guard for the Eco pilot registration POST route.
No cookies, credentials, addresses or request bodies are persisted or logged.
A global rolling quota is intentionally independent of relay/client IP headers.
"""
import http.server
import pathlib
import sqlite3
import time

DB = pathlib.Path("/var/lib/eco-p11/registration/attempts.sqlite")
BURST = 10
DAILY = 40
BURST_WINDOW = 600
DAY_WINDOW = 86400

def reserve(db, now):
    with sqlite3.connect(db, timeout=5, isolation_level=None) as conn:
        conn.execute("PRAGMA busy_timeout=5000")
        conn.execute("CREATE TABLE IF NOT EXISTS attempts (ts INTEGER NOT NULL)")
        conn.execute("BEGIN IMMEDIATE")
        try:
            conn.execute("DELETE FROM attempts WHERE ts <= ?", (now-DAY_WINDOW,))
            daily = conn.execute("SELECT COUNT(*) FROM attempts").fetchone()[0]
            burst = conn.execute("SELECT COUNT(*) FROM attempts WHERE ts > ?", (now-BURST_WINDOW,)).fetchone()[0]
            allowed = daily < DAILY and burst < BURST
            if allowed:
                conn.execute("INSERT INTO attempts(ts) VALUES (?)", (now,))
            conn.execute("COMMIT")
            return allowed
        except BaseException:
            conn.execute("ROLLBACK")
            raise

class Guard(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.0"
    def log_message(self, *args):
        pass
    def do_GET(self):
        if self.path != "/allow" or self.headers.get("X-Forwarded-Method") != "POST":
            self.send_response(403)
            self.end_headers()
            return
        try:
            granted = reserve(DB, int(time.time()))
        except (OSError, sqlite3.Error):
            self.send_response(503)
            self.end_headers()
            return
        if granted:
            self.send_response(204)
            self.end_headers()
        else:
            body = b"Limite temporario de cadastro. Tente novamente mais tarde."
            self.send_response(429)
            self.send_header("Content-Type", "text/plain; charset=UTF-8")
            self.send_header("Cache-Control", "no-store")
            self.send_header("Retry-After", "600")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

if __name__ == "__main__":
    http.server.ThreadingHTTPServer(("127.0.0.1", 17612), Guard).serve_forever()

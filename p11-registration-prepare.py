#!/usr/bin/env python3
"""Prepare a review-only Caddyfile for protected Keycloak self-registration.
Does not edit or restart the live Caddy service, enable registration or open ports.
"""
import argparse
import pathlib
import re
import sys

MARKER = "    # assetlinks.json remains denied until the actual APK signing fingerprint\n"
BLOCK = """    # Eco pilot registration: read-only form and separately rate-limited submit.
    @registration_form {
      method GET
      path /realms/eco/login-actions/registration
    }
    handle @registration_form {
      import upstream
    }
    @registration_submit {
      method POST
      path /realms/eco/login-actions/registration
    }
    handle @registration_submit {
      forward_auth 127.0.0.1:17612 {
        uri /allow
      }
      import upstream
    }
"""

def prepare(raw):
    if raw.count(MARKER) != 1:
        raise ValueError("unexpected baseline marker")
    if "/realms/eco/login-actions/registration" in raw or "17612" in raw:
        raise ValueError("registration already mentioned")
    if raw.count("bind 127.0.0.1") != 1 or "http://:17611" not in raw:
        raise ValueError("unexpected listener")
    if not re.search(r"@valid host [a-z0-9.-]+\.ts\.net\s", raw):
        raise ValueError("unexpected host matcher")
    if "admin off" not in raw or "auto_https off" not in raw:
        raise ValueError("unexpected Caddy global settings")
    return raw.replace(MARKER, BLOCK + MARKER)

def main():
    p=argparse.ArgumentParser()
    p.add_argument("base",type=pathlib.Path)
    p.add_argument("candidate",type=pathlib.Path)
    a=p.parse_args()
    b=a.base.read_text()
    candidate=prepare(b)
    with a.candidate.open("x") as f:
        f.write(candidate)
    print("REVIEW ONLY: candidate generated; live configuration unchanged.")
if __name__=="__main__": main()

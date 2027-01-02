#!/usr/bin/env python3
"""Offline estimate for a new online SSO session, not a live token or session check.

python3 -I audit-session-timeouts.py < projection.json
Use only the selected numeric and boolean fields shown in test-session-timeouts.py
and the two client attributes below ({} if neither is configured). Never supply
a realm export, credentials, tokens or user records. Each client is evaluated
from a fresh login with no other client activity. Revocation may end it sooner.
"""
import json
import re
import sys

# Keycloak 26.8.3 Constants, RealmExpiration.fromRealm and SessionExpirationUtils.
DEFAULTS = {"idle": 1800, "max": 36000}
FIELDS = {"idle": "IdleTimeout", "max": "MaxLifespan"}
ATTRS = {"idle": "client.session.idle.timeout", "max": "client.session.max.lifespan"}
CLIENTS = {"eco-hub", "eco-numa", "eco-numa-mensagens", "eco-mai-mensagens"}


def unique(pairs):
    data = dict(pairs)
    if len(data) != len(pairs):
        raise ValueError
    return data


def audit(data):
    session = {k: "ssoSession" + name for k, name in FIELDS.items()}
    client = {k: "clientSession" + name for k, name in FIELDS.items()}
    remembered = {k: name + "RememberMe" for k, name in session.items()}
    durations = {*session.values(), *client.values(), *remembered.values()}
    if (not isinstance(data, dict) or set(data) != durations | {"realm", "rememberMe", "clients"}
            or data["realm"] != "eco" or type(data["rememberMe"]) is not bool
            or any(type(data[f]) is not int or not 0 <= data[f] <= 2147483647 for f in durations)
            or not isinstance(data["clients"], list) or not data["clients"]):
        raise ValueError

    sso = {k: data[session[k]] or DEFAULTS[k] for k in FIELDS}
    remember = ({k: max(sso[k], data[remembered[k]]) for k in FIELDS} if data["rememberMe"] else None)
    limits = {k: data[client[k]] for k in FIELDS}
    clients = {}
    for item in data["clients"]:
        if not isinstance(item, dict) or set(item) != {"clientId", "attributes"}:
            raise ValueError
        name, attrs = item["clientId"], item["attributes"]
        if (not isinstance(name, str) or name not in CLIENTS or name in clients
                or not isinstance(attrs, dict) or not set(attrs).issubset(ATTRS.values())
                or any(not isinstance(v, str) or not re.fullmatch("[0-9]{1,10}", v)
                       or int(v) > 2147483647 for v in attrs.values())):
            raise ValueError
        overrides = {k: int(attrs[f]) for k, f in ATTRS.items() if f in attrs and int(attrs[f])}

        def effective(parent):
            return {k: min(parent[k], overrides.get(k) or limits[k] or parent[k]) for k in FIELDS}

        clients[name] = dict(overrides_seconds=overrides, effective_seconds=effective(sso),
                             remember_me_seconds=effective(remember) if remember else None)
    return dict(default_sso=sso == DEFAULTS, sso_seconds=sso, remember_me_seconds=remember,
                client_defaults_seconds=limits, clients=clients)


if __name__ == "__main__":
    try:
        raw = sys.stdin.buffer.read(16385)
        if len(raw) > 16384:
            raise ValueError
        print(json.dumps(audit(json.loads(raw, object_pairs_hook=unique)), indent=2))
    except (ValueError, RecursionError, OSError):
        print("Projeção inválida. Confira os campos de duração e os clientes da Conta Abi.", file=sys.stderr)
        sys.exit(2)

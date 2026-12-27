"""Print an inert, public PKCE proposal. No administration, DNS or realm import."""
from pathlib import Path
import json
import runpy

def proposal():
    source = Path(__file__).resolve().parents[4] / "platform/eco-sync/tools/provision-numa-client.py"
    build = runpy.run_path(str(source))["representation"]
    client = build("eco-numa-mensagens", "abi-mensagens-numa-v1",
                   "https://conta.abicruz.com.br/numa/account/callback")
    client["protocolMappers"][1]["name"] = "numa-mensagens-audience"
    client["attributes"]["access.token.lifespan"] = "300"
    return client

if __name__ == "__main__":
    print(json.dumps(proposal(), indent=2))

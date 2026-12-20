#!/usr/bin/env bash
# Provision a new closed-network Eco realm and exact public-client PKCE policy.
# No public route is opened and no administrative account or user is created.
set -Eeuo pipefail
umask 027
[[ $EUID == 0 ]] || exit 1
base=/opt/eco-identity
conf=/etc/eco-p11
kc="$base/keycloak-26.8.3"
realmfile="$conf/eco-realm.json"
[[ ! -e "$realmfile" && ! -L "$realmfile" ]]
systemctl is-active --quiet eco-p11-postgres.service
systemctl is-active --quiet eco-p11-keycloak.service
origin="$(sed -n 's/^hostname=//p' "$kc/conf/keycloak.conf")"
[[ "$origin" =~ ^https://[a-z0-9.-]+\.ts\.net$ ]]
# Ensure the new realm does not already exist before importing without override.
status="$(curl --silent --show-error --max-time 10 -o /dev/null -w '%{http_code}' http://127.0.0.1:17610/realms/eco/.well-known/openid-configuration)"
[[ "$status" == 404 ]] || { echo 'ECO realm conflict or unexpected state'; exit 1; }
export origin realmfile
python3 - <<'PY'
import json,os
origin=os.environ["origin"]
# Real registration will be explicitly enabled during the reviewed public edge
# step; keep it closed until the end-to-end access policy is verified.
realm={
 "realm":"eco","enabled":True,"displayName":"Conta Eco","sslRequired":"all",
 "registrationAllowed":False,"resetPasswordAllowed":False,
 "duplicateEmailsAllowed":False,"loginWithEmailAllowed":True,
 "bruteForceProtected":True,"permanentLockout":False,"failureFactor":5,
 "waitIncrementSeconds":60,"maxFailureWaitSeconds":900,"maxDeltaTimeSeconds":43200,
 "minimumQuickLoginWaitSeconds":60,"quickLoginCheckMilliSeconds":1000,
 "passwordPolicy":"length(12) and notUsername",
 "defaultSignatureAlgorithm":"RS256","revokeRefreshToken":True,"refreshTokenMaxReuse":0,
 "clients":[{"clientId":"eco-hub","name":"Hub","protocol":"openid-connect",
 "enabled":True,"publicClient":True,"standardFlowEnabled":True,
 "directAccessGrantsEnabled":False,"implicitFlowEnabled":False,
 "serviceAccountsEnabled":False,"fullScopeAllowed":False,
 "redirectUris":[origin+"/hub/account/callback"],"webOrigins":[],
 "attributes":{"pkce.code.challenge.method":"S256","access.token.header.type.rfc9068":"true"},
 "protocolMappers":[
 {"name":"client-id","protocol":"openid-connect","protocolMapper":"oidc-hardcoded-claim-mapper","config":{"claim.name":"client_id","claim.value":"eco-hub","jsonType.label":"String","access.token.claim":"true","id.token.claim":"false","userinfo.token.claim":"false"}},
 {"name":"hub-audience","protocol":"openid-connect","protocolMapper":"oidc-audience-mapper","config":{"included.custom.audience":"eco-hub","access.token.claim":"true","id.token.claim":"false"}}
 ]}]
}
with open(os.environ["realmfile"],"x",encoding="utf-8") as f: json.dump(realm,f,indent=2)
PY
chown root:eco_p11_kc "$realmfile"
chmod 0640 "$realmfile"
# Never send password as an argument. The transient unit receives only the
# systemd credential. Import with no overwrite and restart only this instance.
[[ ! -e "$base/import-realm.sh" ]]
cat > "$base/import-realm.sh" <<'EOF'
#!/bin/sh
set -eu
export KC_DB_PASSWORD="$(cat "$CREDENTIALS_DIRECTORY/db-password")"
exec /opt/eco-identity/keycloak-26.8.3/bin/kc.sh import --optimized --file /etc/eco-p11/eco-realm.json --override=false
EOF
chmod 0755 "$base/import-realm.sh"
systemctl stop eco-p11-keycloak.service
trap 'systemctl start eco-p11-keycloak.service || true' EXIT
systemd-run --unit=eco-p11-realm-import --wait --collect --pipe \
  --uid=eco_p11_kc --gid=eco_p11_kc \
  --property=LoadCredential=db-password:"$conf/secrets/db-password" \
  --property=ProtectSystem=strict --property=ProtectHome=yes \
  --property=PrivateTmp=yes --property=NoNewPrivileges=yes \
  --property=ReadWritePaths=/var/lib/eco-p11/keycloak "$base/import-realm.sh"
systemctl start eco-p11-keycloak.service
trap - EXIT
for n in $(seq 1 90); do
  if curl --silent --fail --output /dev/null --max-time 3 http://127.0.0.1:17610/realms/eco/.well-known/openid-configuration; then break; fi
  sleep 2
done
curl --silent --fail --max-time 5 http://127.0.0.1:17610/realms/eco/.well-known/openid-configuration | \
python3 -c 'import json,sys,os; x=json.load(sys.stdin); o=os.environ["origin"]; assert x["issuer"]==o+"/realms/eco"; assert "S256" in x["code_challenge_methods_supported"]; assert all(x[k].startswith(o+"/realms/eco/") for k in ["authorization_endpoint","token_endpoint","jwks_uri","revocation_endpoint"]); print("Eco realm OIDC discovery: issuer, endpoints, S256 verified")'
systemctl is-active --quiet eco-p11-keycloak.service
systemctl is-active --quiet eco-p11-postgres.service
echo 'ECO REALM READY LOCAL ONLY: registration closed; no public route; no user credentials.'

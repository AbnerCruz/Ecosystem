# L04 · Política de instalação Hub, controle isolado

No checkout do SHA `6e90b2c7e260f1df00495561da2aa617fcd7a668` (ou checkout candidato sem alteração em apps/hub), preparar um diretório temporário. A release publicada é [hub-v0.0.1-dev.21](https://github.com/AbnerCruz/Ecosystem/releases/tag/hub-v0.0.1-dev.21). Não distribua o APK alterado nem use PackageInstaller com ele.

```bash
apk=ecosystem-hub-0.0.1-dev.21.apk
url=https://github.com/AbnerCruz/Ecosystem/releases/download/hub-v0.0.1-dev.21
curl -fsSLO "$url/$apk"
curl -fsSLO "$url/$apk.sha256"
sha256sum -c "$apk.sha256"
python3 - "$apk" <<'PY'
from pathlib import Path
import sys
data = bytearray(Path(sys.argv[1]).read_bytes())
data[len(data)//2] ^= 1
Path("tampered.apk").write_bytes(data)
PY
dotnet run --project <caminho-do-lab>/Verify.csproj -p:UseSharedCompilation=false -p:EcoClone=<checkout> -- "$apk" tampered.apk
```

SDK .NET 10.0.100, Linux x64. O harness compila fontes intactas do Hub.Core, excluindo somente renderização de notas de release (fora do caminho da prova). Registros sintéticos testam o comparador de certificado/downgrade/consentimento; não são certificado extraído, autenticação de chave do APK ou verificação no Android. Evidência: [saída](evidencia.txt).

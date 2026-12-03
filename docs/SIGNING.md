# Assinatura de código e o aviso do SmartScreen

## O que é exatamente o aviso

Quando o executável do WinCore Manager é aberto pela primeira vez depois de baixado, o Windows
pode mostrar **"O Windows protegeu o computador"** — o **Microsoft Defender SmartScreen** impede
o início de um aplicativo "não reconhecido". Isso é o aviso de **reputação** do SmartScreen:

- Ele aparece para binários **sem assinatura Authenticode** que chegam com a marca da web
  (Mark of the Web) e que ainda não têm histórico de instalações conhecido pelo serviço de
  reputação da Microsoft.
- **Não é uma detecção de malware** e não indica que algo foi encontrado no arquivo.
- Enquanto os binários não forem assinados, esse aviso é o comportamento esperado do Windows.
- **Nenhuma alteração no aplicativo esconde ou contorna esse aviso** — e nenhuma será feita.
  A única solução legítima é assinar o código e construir reputação de download.

## Caminho legítimo para eliminar o aviso

1. **Certificado de assinatura de código (Authenticode)**:
   - **SignPath Foundation** — gratuito para projetos de código aberto (mesmo caminho de
     projetos semelhantes). Requer aplicação e aprovação; a assinatura acontece na infraestrutura
     do SignPath a partir de builds do CI.
   - **Certificado OV** (Organizational Validation) de uma CA comercial — a reputação do
     SmartScreen **acumula com o tempo e o número de downloads**.
   - **Certificado EV** (Extended Validation) — **não garante mais reputação imediata**: a
     Microsoft mudou o comportamento do SmartScreen e hoje mesmo binários EV passam por um
     período de construção de reputação. Assinar com EV reduz a fricção e melhora a
     identificação do editor, mas **não elimina o aviso automaticamente** na primeira versão.
2. **Assinatura de todos os binários publicados**: o script de release já assina e já verifica
   `WinCoreManager.exe`, `WinCoreManager.dll`, `WinCoreManager.Update.exe`, `WinCore.SensorSetup.exe`
   e `WinCore.SensorHost.exe` (`signtool sign /fd SHA256` + carimbo de tempo HTTPS +
   `signtool verify /pa /all /tw`), desde que os parâmetros de assinatura sejam informados.
   Sem certificado, o release segue não assinado — e honesto quanto a isso.
3. **Reputação**: assinatura constante + downloads crescentes constroem a reputação; o aviso
   diminui e desaparece com o tempo. **Não há promessa de eliminação imediata do aviso.**

## Como rodar o release assinado

No ambiente do publicador (certificado em `Cert:\CurrentUser\My`, com chave privada e EKU de
Code Signing), confirmado pelo SHA-256 independente do certificado:

```powershell
tools\New-PortableRelease.ps1 `
  -SignTool "C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe" `
  -CodeSigningThumbprint <thumbprint-sha1> `
  -PublisherCertificateSha256 <sha256-do-certificado> `
  -TimestampUrl https://timestamp.digicert.com `
  -PublishedBuild
```

O script **falha o release** se a assinatura estiver configurada e qualquer binário sair sem
assinatura válida ou com assinante/carimbo inesperados (`Confirm-ProductionSignature`).

## Como qualquer pessoa pode verificar um download

Mesmo sem reputação do SmartScreen, a integridade é verificável por quem baixa:

- **SHA-256**: `SHA256SUMS.txt` publicado junto do release
  (`Get-FileHash .\WinCoreManager-<versão>-portable.zip -Algorithm SHA256`).
- **Assinatura P-256 do release** (`.zip.sig`), verificável com a chave pública embutida no
  aplicativo — ver `docs/UPDATER-P256.md`.
- **Propriedades do arquivo** → Assinaturas digitais (quando o release for assinado).

## Referências

- Documentação da Microsoft sobre o SmartScreen e reputação de aplicativos.
- `tools/New-PortableRelease.ps1` — pipeline de assinatura e verificação.
- `docs/UPDATER-P256.md` — assinatura das atualizações (canal próprio do WinCore).
- Política de assinatura do projeto: ver `SECURITY.md`.

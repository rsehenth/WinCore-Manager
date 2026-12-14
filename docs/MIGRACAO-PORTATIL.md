# Migração de segurança portátil / Portable security migration

## Português (Brasil)

A atualização no mesmo diretório de uma versão até 1.0.1 preservaria o recuperador antigo. Para receber o runtime corrigido, baixe o ZIP oficial, verifique seu SHA-256 e assinatura conforme o guia de verificação da release e extraia-o em uma pasta de preparação. Feche as duas cópias do WinCore Manager e resolva qualquer recuperação pendente na cópia antiga. Use uma sessão normal, sem elevação.

Execute pelo PowerShell, trocando os três caminhos. A pasta de destino deve ser nova e ficar em um diretório local existente fora das outras duas pastas.

```powershell
$helper = 'D:\Preparacao\WinCoreManager\WinCoreManager.Update.exe'
$argsForMigration = '--migrate-portable "D:\WinCoreAntigo" "D:\WinCoreCorrigido"'
(Start-Process -FilePath $helper -ArgumentList $argsForMigration -Wait -PassThru).ExitCode
```

O código 0 indica que a cópia nova foi verificada e está pronta. Abra WinCoreManager.exe no destino. A migração usa somente Data e settings.json da cópia anterior. Os binários, a declaração e o recuperador vêm do pacote novo assinado. A cópia antiga permanece disponível até você verificar seus dados. Se a migração falhar, mantenha a cópia antiga e corrija o problema antes de repetir.

## English (US)

An in-place update from 1.0.1 or earlier would keep the old recovery executable. Download the official ZIP, verify its SHA-256 and signature using the release verification guide, and extract it to a staging folder. Close both copies of WinCore Manager and resolve any pending recovery in the old copy. Use a standard, unelevated session.

Run the PowerShell example above with your own paths. The destination must be a new folder under an existing local directory, outside the other two folders. Exit code 0 means the new copy is verified and ready. Open WinCoreManager.exe in the destination. Only Data and settings.json come from the old copy. The binaries, recovery declaration and recovery executable come from the new signed package. Keep the old copy until you have checked your data. If migration fails, keep the old copy and resolve the issue before retrying.

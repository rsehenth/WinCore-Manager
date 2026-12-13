# Recuperação do WinCore Manager / WinCore Manager recovery / Recuperación de WinCore Manager

## Português (Brasil)

Se a nova versão não abrir a janela principal, o atualizador a encerra, restaura e verifica a versão anterior e a reabre sozinho. Use este assistente quando a atualização foi interrompida (por exemplo, desligamento) ou quando o aplicativo pedir.

1. Feche o WinCore Manager e aguarde o atualizador terminar. Na pasta portátil original, abra **Recovery\WinCoreManager.Recover.exe** na mesma conta Windows que iniciou a atualização, sem elevar. O assistente funciona mesmo quando WinCoreManager.exe não abre ou está ausente.
2. Consulte a mensagem ao final. O assistente grava o resultado em **Recovery\recovery-*.log** quando consegue abrir o diretório com acesso de gravação. A pasta portátil também precisa permitir acesso de gravação à sua trava **.wincore-portable.lock**. Se houver arquivos em uso, feche os programas indicados e tente novamente. Se faltar espaço, libere espaço fora da pasta portátil. Se o acesso for negado, use a conta original e verifique as permissões da pasta.
3. Após a confirmação de restauração, abra o aplicativo quando quiser. O assistente não inicia o aplicativo. Uma segunda execução verifica o pacote e informa que não há atualização pendente.

### Quando usar uma cópia nova

Siga este procedimento se o assistente estiver ausente, o Windows recusar abri-lo, o resultado pedir recuperação manual ou o aplicativo ou o atualizador informar que o assistente **não passou na verificação de autenticidade**. O assistente não comprova a própria autenticidade: o aplicativo e o atualizador conferem a declaração assinada pelo publicador antes de cada atualização e antes de indicá-lo. Se a pasta veio de origem não confiável ou houver suspeita de alteração, não execute o assistente local e use a cópia nova.

1. Preserve a pasta original inteira, incluindo `.wincore-update`, `Recovery`, `settings.json` e `Data`. Mantenha fechadas todas as instâncias que usam esses dados. Preserve também quaisquer arquivos pessoais que estejam fora de `Data`. Evite importar ou executar arquivos de uma transação interrompida.
2. Obtenha um pacote portátil íntegro de uma origem em que você confia. Confira sua assinatura ou compare o SHA-256 com uma referência recebida por um canal independente confiável. Extraia o pacote em uma pasta local **nova**, separada da original.
3. Na nova pasta, copie o `settings.json` legível e a árvore `Data` como um conjunto, incluindo os arquivos SQLite auxiliares `-wal` e `-shm` que existirem. Faça a cópia com as instâncias fechadas. Copie arquivos pessoais separadamente e mantenha os binários da extração nova. Se houver erro de leitura ou falta de espaço, preserve ambas as pastas e reúna o log de recuperação e os detalhes do erro para suporte.
4. Abra apenas o aplicativo na pasta nova. Confirme preferências, histórico e arquivos pessoais. Em uma instalação que usa dados locais da conta Windows, preserve também o diretório de dados da conta. Mantenha a pasta original até concluir a conferência.

## English (United States)

If the new version does not open its main window, the updater stops it, restores and verifies the previous version, and reopens it automatically. Use this helper when an update was interrupted (for example, by a shutdown) or when the app asks for it.

1. Close WinCore Manager and wait for the updater to finish. In the original portable folder, open **Recovery\WinCoreManager.Recover.exe** using the same Windows account that started the update, without elevation. The helper works when WinCoreManager.exe is missing or fails to start.
2. Read the result. The helper records it in **Recovery\recovery-*.log** when it can write to that directory. The portable folder must also allow write access to its **.wincore-portable.lock** file. If files are in use, close the programs using them and retry. If disk space is low, free space outside the portable folder. If access is denied, use the original account and check the directory permissions.
3. After recovery confirms that the previous package was restored, open the app when ready. The helper does not start the app. Running the helper again verifies the package and reports that no update is pending.

### When to use a fresh copy

Follow this procedure if the helper is missing, Windows rejects it, the result requests manual recovery, or the app or updater reports that the helper **failed its authenticity check**. The helper does not prove its own authenticity: the app and the updater check its publisher-signed declaration before every update and before recommending it. If the folder came from an untrusted source or may have been altered, do not run the local helper; use a fresh copy.

1. Keep the complete original folder, including `.wincore-update`, `Recovery`, `settings.json`, and `Data`. Keep all instances that use those data closed. Preserve any personal files outside `Data` as well. Avoid importing or running files from the interrupted transaction.
2. Obtain an intact portable package from a source you trust. Check its signature or compare its SHA-256 hash to a reference obtained over an independent trusted channel. Extract the package to a **new**, separate local directory.
3. Copy readable `settings.json` and the complete `Data` tree together, including any SQLite `-wal` and `-shm` files. Keep the app closed while copying. Copy personal files separately and retain the newly extracted binaries. If there is a read error or insufficient space, keep both folders and collect the recovery log and error details for support.
4. Open the app from the new directory. Verify preferences, history, and personal files. If the installation uses the Windows account's local data, preserve that directory too. Keep the original folder until these checks are complete.

## Español (internacional)

Si la nueva versión no abre su ventana principal, el actualizador la detiene, restaura y verifica la versión anterior y la vuelve a abrir automáticamente. Use este asistente cuando una actualización se haya interrumpido (por ejemplo, por un apagado) o cuando la aplicación lo solicite.

1. Cierre WinCore Manager y espere a que finalice el actualizador. En la carpeta portátil original, abra **Recovery\WinCoreManager.Recover.exe** con la misma cuenta de Windows que inició la actualización, sin elevación. El asistente funciona aunque WinCoreManager.exe no exista o no se inicie.
2. Lea el resultado. El asistente lo registra en **Recovery\recovery-*.log** cuando puede escribir en ese directorio. La carpeta portátil también debe permitir el acceso de escritura a su archivo **.wincore-portable.lock**. Si hay archivos en uso, cierre los programas que los usan y vuelva a intentarlo. Si queda poco espacio, libere espacio fuera de la carpeta portátil. Si se deniega el acceso, use la cuenta original y compruebe los permisos del directorio.
3. Cuando la recuperación confirme que se restauró el paquete anterior, abra la aplicación cuando quiera. El asistente no inicia la aplicación. Ejecutarlo de nuevo verifica el paquete e informa de que no hay ninguna actualización pendiente.

### Cuándo usar una copia nueva

Siga este procedimiento si falta el asistente, Windows lo rechaza, el resultado solicita recuperación manual o la aplicación o el actualizador informa de que el asistente **no superó la comprobación de autenticidad**. El asistente no demuestra su propia autenticidad: la aplicación y el actualizador comprueban su declaración firmada por el publicador antes de cada actualización y antes de recomendarlo. Si la carpeta procede de un origen no confiable o podría haber sido alterada, no ejecute el asistente local; use una copia nueva.

1. Conserve la carpeta original completa, incluidos `.wincore-update`, `Recovery`, `settings.json` y `Data`. Mantenga cerradas todas las instancias que usan esos datos. Conserve también los archivos personales que estén fuera de `Data`. Evite importar o ejecutar archivos de una transacción interrumpida.
2. Obtenga un paquete portátil íntegro de un origen en el que confíe. Compruebe su firma o compare su SHA-256 con una referencia obtenida por un canal independiente de confianza. Extraiga el paquete en un directorio local **nuevo**, separado del original.
3. Copie el `settings.json` legible y el árbol `Data` completo como un conjunto, incluidos los archivos SQLite `-wal` y `-shm` que existan. Mantenga la aplicación cerrada durante la copia. Copie los archivos personales por separado y conserve los binarios de la extracción nueva. Si hay un error de lectura o falta de espacio, conserve ambas carpetas y reúna el registro de recuperación y los detalles del error para el soporte.
4. Abra la aplicación desde el directorio nuevo. Compruebe las preferencias, el historial y los archivos personales. Si la instalación usa los datos locales de la cuenta de Windows, conserve también ese directorio. Mantenga la carpeta original hasta completar estas comprobaciones.

# Backup local + nuvem: como funciona e como configurar

Este guia é para o **desenvolvedor** que vai configurar o backup numa loja ou mexer no código. O
backup já faz parte do Nascomercio (biblioteca `NasLibackup`). Não existe programa separado para
instalar.

---

## Como funciona todo o processo

### Visão geral

```
 COMPUTADOR SERVIDOR DA LOJA                                       AWS S3
 ───────────────────────────                                       ──────
 1. Alguém faz login no sistema
 2. Backup automático começa sozinho (1x por dia)
    em segundo plano — o sistema continua livre
 3. mysqldump → arquivo .sql
 4. Compacta em .zip  ──►  C:\nascomercio\backup\  (cópia local)
 5. Envia o .zip       ─────────────────────────────────────►  nascombackup/
 6. Confere na nuvem (tamanho igual ao local)                    backup_nascomercio_<Cliente>_<Loja>_AAAAMMDD_HHMMSS.zip
 7. Apaga da nuvem os backups ANTERIORES desta loja  ─────────►  (fica só o último de cada loja)
 8. Apaga cópias locais com mais de 7 dias
 9. Grava o resultado no banco (tabela backupnuvem)
10. Mostra aviso no canto da tela; se falhou, manda e-mail
```

### As peças

| Peça | Onde fica | Função |
|---|---|---|
| `NasLibackup.dll` | Junto do `nascomercio.exe` | Faz o backup inteiro: dump, zip, envio, conferência, limpeza e e-mail. |
| `mysqldump.exe` | Na instalação do MySQL do servidor | Gera o arquivo `.sql` com o banco. |
| `backup.segredos.config` | No projeto: `nascom\segredos\`. Na loja: junto do `nascomercio.exe`. **Fora do Git.** | Chaves da AWS usadas para enviar o backup. |
| `nascomercio.exe.config` | Junto do `nascomercio.exe` | Liga/desliga o backup e diz o nome do cliente, da loja, do bucket e da pasta. |
| Tabela `backupnuvem` | Banco da loja (script 43) | Histórico de cada backup. Alimenta o Relatório de Backups e garante 1 automático por dia. |
| Bucket `nascombackup` | AWS S3, região us-east-1 | Onde ficam os backups na nuvem. **Não é público.** |

### Quando o backup roda

- **Automático:** com `BACKUPAUTOMATICO = SIM`, roda **depois do login**, em segundo plano.
  - Roda **uma vez por dia por loja**, mesmo com vários computadores: o primeiro que fizer login
    faz o backup, e os outros veem que o do dia já foi feito.
  - Se falhar, o próximo login tenta de novo, no máximo **3 tentativas automáticas por dia**.
  - Um backup "em andamento" há mais de 4 horas é considerado interrompido e conta como falha.
- **Manual:** na tela **Backup**, o botão **"Fazer backup agora (local + nuvem)"**. Roda sempre,
  sem limite por dia.
- **Computador sem MySQL** (caixa): o automático nem tenta, e o botão manual mostra o motivo.
  O backup **precisa rodar no servidor**, onde o MySQL está instalado.

### Etapas de cada backup

1. **Dump:** roda o `mysqldump.exe` com `--single-transaction --routines --triggers --hex-blob`.
   - A senha vai num arquivo temporário, apagado logo depois. Ela nunca aparece na linha de
     comando.
   - Confere se o arquivo termina com *"Dump completed"*. Se não terminar, é falha.
2. **Zip local:** compacta em `<directoryBackupPath>\backup_nascomercio_<Cliente>_<Loja>_AAAAMMDD_HHMMSS.zip`
   e confere o arquivo. O nome vai até o segundo, então nenhum backup sobrescreve outro.
3. **Envio para a nuvem:** sobe para o bucket, com até 3 tentativas.
4. **Conferência:** compara o tamanho do arquivo na nuvem com o local.
5. **Limpeza na nuvem:** apaga os backups **anteriores do mesmo Cliente + Loja**. Na nuvem fica
   **só o último** de cada loja. Os de outras lojas ou clientes nunca são tocados. Se o envio
   falhou, **nada** é apagado e o anterior continua lá.
6. **Limpeza local:** apaga `.zip` com mais de `BackupDiasRetencaoLocal` dias (padrão 7) e logs
   com mais de `BackupDiasRetencaoLogs` dias (padrão 30). Só faz isso **depois** de o backup do dia
   chegar na nuvem.
7. **Resultado:** grava no banco e avisa no canto da tela.

### Resultado de cada backup

| Situação | Significado |
|---|---|
| **S**: Sucesso | Cópia local feita **e** enviada para a nuvem. |
| **P**: Parcial | Cópia local feita, mas a nuvem falhou (internet, chave da AWS...). O próximo backup tenta de novo. |
| **F**: Falha | Nem a cópia local foi feita (MySQL, mysqldump, disco...). Manda e-mail, se configurado. |

Se o backup deu certo, mas não conseguiu conferir ou apagar os anteriores na nuvem (falta de
permissão), ele continua **S**, com uma mensagem *"Atenção: ..."* no relatório.

### Onde acompanhar

| Onde | O que mostra |
|---|---|
| Aviso no canto da tela | *"Backup em segundo plano"*, depois concluído, só no computador, ou não concluído. |
| Tela **Backup** | Último backup e último backup na nuvem, em verde ou vermelho. |
| **Relatórios → Backups** | Histórico por período e situação, com gráficos e total. Fica oculto para o perfil caixa. |
| `<directoryBackupPath>\logs\NasLibackup-*.txt` | Log detalhado de cada execução. Vai anexado ao e-mail de falha. |
| E-mail | Só em caso de falha, para os endereços de `BackupEmailDestinatarios`. |

### Garantias

- **O sistema nunca trava** por causa do backup: ele roda em segundo plano e nunca derruba o
  sistema.
- **Só um backup por vez** no computador.
- **A nuvem sempre tem pelo menos um backup bom.** O anterior só é apagado depois de o novo
  chegar e ser conferido.
- **Atenção:** como a nuvem guarda só o último backup, se ele estiver ruim não existe outro lá.
  As cópias locais dos últimos 7 dias cobrem esse caso.

---

## 1. Preparar a sua máquina de desenvolvimento (uma vez)

1. Peça ao responsável (hoje, o Iago) o arquivo **`backup.segredos.config`**, com as chaves da
   AWS do backup. Ele **não está no Git**, de propósito.
2. Coloque o arquivo na pasta de segredos do projeto: **`nascom\segredos\backup.segredos.config`**.
   A compilação copia esse arquivo sozinha para o `nascomercio\bin\Debug`. Os detalhes estão em
   `segredos\LEIAME.md`.
3. Compile em **Debug** com **Recompilar Solução**.
4. Rode o **script 43** (`scripts\new script\43 - backup_nuvem.sql`) no seu banco local. Se você
   já abriu o sistema com a atualização automática, ele já rodou sozinho.
5. Abra o sistema, entre na tela **Backup** e clique **"Fazer backup agora"**. Confira o resultado
   em **Relatórios → Backups**.

Se não tiver o `backup.segredos.config`, o backup ainda faz a cópia local. O resultado fica
**P** (Parcial), porque não consegue enviar para a nuvem.

Regras do `backup.segredos.config`:

- **Nunca** coloque esse arquivo no Git, em e-mail ou no chat.
- O modelo vazio, que está no Git, é o `nascom\segredos\backup.segredos.exemplo.config`.

---

## 2. Configurar o backup numa loja

### 2.1 Em qual computador

O backup roda **só no computador servidor**, o que tem o MySQL instalado.

| Computador | `BACKUPAUTOMATICO` |
|---|---|
| Servidor (tem o MySQL) | `SIM` |
| Caixas e terminais | `NAO` |

### 2.2 `nascomercio.exe.config` do servidor

Dentro de `<appSettings>`, confira estas chaves:

```xml
<add key="BACKUPAUTOMATICO" value="SIM" />
<add key="Cliente" value="NOMEDOCLIENTE" />
<add key="Loja" value="matriz" />
<add key="bucketName" value="nascombackup" />
<add key="directoryBackupPath" value="C:\nascomercio\backup\" />
<add key="BackupAwsRegiao" value="us-east-1" />
<add key="BackupEmailDestinatarios" value="suporte@nascom.com.br" />
```

> ⚠️ **`Cliente` + `Loja` precisam ser únicos para cada loja.** A nuvem guarda só o último
> backup de cada combinação. Se duas lojas usarem o mesmo Cliente e a mesma Loja, uma apaga o
> backup da outra.

A tag `<appSettings>` precisa estar assim, para ler as chaves secretas:
```xml
<appSettings file="backup.segredos.config">
```

### 2.3 `backup.segredos.config` na loja

Copie o `backup.segredos.config` (o de `nascom\segredos\`, ou o do `bin\Debug`) para a **mesma
pasta do `nascomercio.exe`** na loja. Sem ele a
nuvem não funciona e o resultado fica **P**.

> A atualização automática **não** leva esse arquivo, porque ele é protegido como arquivo do
> cliente. Em instalação nova, copie à mão. Nas atualizações ele é mantido.

### 2.4 Banco da loja

O **script 43** cria a tabela `backupnuvem`. Com a atualização automática, ele roda sozinho na
primeira abertura. Para conferir:
```sql
SELECT * FROM atualizacao_scripts WHERE script LIKE '43%';
```

### 2.5 mysqldump

O sistema procura o `mysqldump.exe` nesta ordem:
1. a chave `BackupMysqldump`, se tiver o caminho completo;
2. a pasta da chave `BD_APLICATIVO`;
3. `C:\Program Files\MySQL\...\bin`.

Se o MySQL estiver num lugar diferente, preencha:
```xml
<add key="BackupMysqldump" value="C:\Program Files\MySQL\MySQL Server 5.5\bin\mysqldump.exe" />
```

### 2.6 Testar na loja

1. Abra o sistema no servidor e entre na tela **Backup**.
2. Clique **"Fazer backup agora (local + nuvem)"**.
3. Espere o aviso no canto da tela. Tem que dar **concluído**.
4. Confira:
   - em **Relatórios → Backups**, a linha nova tem que estar como **S**;
   - na pasta `C:\nascomercio\backup\` tem que haver um `.zip` novo.

---

## 3. Restaurar um backup

Existem dois jeitos de restaurar. Nos dois, primeiro é preciso pegar o arquivo (3.1).

- **Pela tela Backup do sistema**, com o botão antigo **"Restore"** (3.3). Ele restaura
  **direto por cima** do banco da loja.
- **Manual, pelo MySQL** (3.2). É o recomendado, porque dá para conferir antes num banco
  separado.

### 3.1 Pegar o arquivo

- **Cópia local:** `C:\nascomercio\backup\backup_nascomercio_<Cliente>_<Loja>_AAAAMMDD_HHMMSS.zip`,
  com os últimos 7 dias.
- **Nuvem:** no console da AWS, abra **S3 → nascombackup**, procure pelo nome do cliente e loja
  e clique em **Fazer download**. Só existe o último backup de cada loja.

### 3.2 Restaurar

1. Extraia o `.zip`. Dentro dele há um arquivo `.sql`.
2. **Primeiro restaure num banco novo**, para conferir sem perder nada:
   ```
   cd "C:\Program Files\MySQL\MySQL Server 5.5\bin"
   mysql -u root -p -e "CREATE DATABASE nascomercio_restaurado"
   mysql -u root -p nascomercio_restaurado < C:\caminho\do\arquivo.sql
   ```
3. Confira os dados no Workbench, olhando as últimas vendas, o estoque etc.
4. Só depois, com o sistema **fechado em todos os computadores**, restaure no banco
   `nascomercio`, ou troque o nome do banco no `nascomercio.exe.config`.

### 3.3 Pelo botão "Restore" da tela Backup

A tela **Backup** ainda tem, na parte de cima, os botões antigos **"Backup"** e **"Restore"**,
separados do quadro *"Backup local + nuvem (AWS)"*.

1. Extraia o `.zip` (3.1). O botão usa o arquivo **`.sql`**, não o `.zip`.
2. Feche o sistema em **todos os outros computadores**.
3. Na tela **Backup**, clique em **"..."** e escolha o arquivo `.sql`.
4. Clique em **"Restore"** e confirme a pergunta *"Este comando irá substituir o banco de
   dados"*.

Como esse botão funciona por dentro:

- Ele roda o arquivo `backup\restore.bat`, que fica dentro da pasta do sistema. **Se esse
  arquivo não existir na loja, o botão não funciona.**
- O usuário, a senha e o nome do banco vêm da conexão `nascomercio` do
  `nascomercio.exe.config`, a mesma que o sistema usa para tudo (`ConexaoBanco.vb`).
- O sistema mostra *"Restauração concluída!"* logo que manda rodar o `.bat`, **antes** de ele
  terminar. Espere a janela preta do `.bat` fechar antes de abrir o sistema de novo.

> ⚠️ Restaurar por cima do `nascomercio` **apaga** o que foi feito depois daquele backup. Antes
> de restaurar, faça um backup do estado atual.

---

## 4. Se der erro

Primeiro olhe o **Relatório de Backups**, coluna mensagem, e o log em
`<directoryBackupPath>\logs\`.

| Sintoma / mensagem | Causa provável | O que fazer |
|---|---|---|
| Notificação *"backup automático está desativado"* | `BACKUPAUTOMATICO` diferente de `SIM` neste computador. | Se for o servidor, coloque `SIM`. Se for caixa, está certo. |
| Backup automático não roda num caixa | Computador sem MySQL: é o esperado. | Configure o backup no servidor. |
| *"mysqldump não encontrado"* | O MySQL está em outra pasta. | Preencha `BackupMysqldump` (seção 2.5). |
| **F** com erro de acesso ao banco | Usuário ou senha do MySQL. | Confira a conexão `nascomercio` no `nascomercio.exe.config`. |
| **P** (só local) | Sem internet, sem `backup.segredos.config` ou chave errada. | Confira se o arquivo está ao lado do `nascomercio.exe` e se a internet funciona. O próximo backup tenta de novo. |
| **S** com *"Atenção: ..."* | A chave da AWS não tem `s3:ListBucket`, `s3:GetObject` ou `s3:DeleteObject`. Os backups antigos ficam na nuvem. | Ajuste a política do usuário do backup (seção 5). |
| Backup de uma loja sumiu da nuvem | Duas lojas com o mesmo `Cliente` + `Loja`. | Deixe a combinação única em cada loja. |
| Não chega e-mail de falha | `BackupEmailDestinatarios` vazio. | Preencha com os e-mails, separados por vírgula. |
| Relatório de Backups vazio ou com erro | Falta a tabela `backupnuvem`. | Rode o script 43. |
| Disco cheio na pasta de backup | Retenção alta, ou a nuvem falhando: sem envio, os locais não são apagados. | Resolva a nuvem. Se precisar, diminua `BackupDiasRetencaoLocal`. |

---

## 5. Referência

### Chaves do `nascomercio.exe.config`

| Chave | Para que serve | Padrão |
|---|---|---|
| `BACKUPAUTOMATICO` | `SIM` liga o automático neste computador. | (desligado) |
| `Cliente` / `Loja` | Fazem parte do nome do arquivo. **Únicos por loja.** | — |
| `bucketName` | Bucket da AWS. | `nascombackup` |
| `directoryBackupPath` | Pasta da cópia local. Aceita pasta de rede `\\servidor\...`. | `C:\nascomercio\backup\` |
| `BackupAwsRegiao` | Região do bucket. | `us-east-1` |
| `BackupMysqldump` | Caminho completo do `mysqldump.exe`. | busca sozinho |
| `BackupDiasRetencaoLocal` | Dias para manter os `.zip` locais. | 7 |
| `BackupDiasRetencaoLogs` | Dias para manter os logs locais. | 30 |
| `BackupEmailDestinatarios` | Quem recebe o e-mail de falha, separado por vírgula. Vazio = não envia. | vazio |
| `BackupSmtpServidor` / `Porta` / `Usuario` / `Senha` / `BackupEmailRemetente` | Conta que envia o e-mail. Vazio = usa a conta do sistema (`nascomercioMail`). | porta 587 |
| `BackupAwsServiceUrl` | Só para testes com servidor compatível com S3. Não use em loja. | vazio |

### Chaves do `backup.segredos.config` (fora do Git)

| Chave | O que é |
|---|---|
| `BackupAwsAccessKeyId` | Chave de acesso do usuário IAM do backup. |
| `BackupAwsSecretAccessKey` | Chave secreta do mesmo usuário. |

### Permissões do usuário IAM do backup

A política deve citar **só** o bucket `nascombackup`. Essa chave vai instalada em todas as lojas,
então **não pode** ter acesso a outros buckets, principalmente o `nascom-atualizacoes`.

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Effect": "Allow",
      "Action": ["s3:PutObject", "s3:GetObject", "s3:DeleteObject"],
      "Resource": "arn:aws:s3:::nascombackup/*"
    },
    {
      "Effect": "Allow",
      "Action": "s3:ListBucket",
      "Resource": "arn:aws:s3:::nascombackup"
    }
  ]
}
```

### Nome dos arquivos

```
backup_nascomercio_<Cliente>_<Loja>_AAAAMMDD_HHMMSS.zip
ex.: backup_nascomercio_CALCIAKI_matriz_20261129_183012.zip
```

### Banco: histórico dos backups

```sql
SELECT * FROM backupnuvem ORDER BY cid DESC LIMIT 20;
```

### Código-fonte

| Arquivo | Conteúdo |
|---|---|
| `NasLibackup\Libackup.cs` | Fluxo completo: dump, zip, envio, conferência e limpeza. |
| `nascomercio\ConexaoBanco.vb` | Fonte única de usuário, senha e banco (conexão `nascomercio` do config). Usada pelo backup e pelos botões antigos da tela Backup. |
| `NasLibackup\DumpMySql.cs` | Execução do `mysqldump.exe`. |
| `NasLibackup\ConfiguracaoBackup.cs` | Leitura das chaves do config. |
| `NasLibackup\EmailDeFalha.cs` | E-mail de aviso de falha. |
| `nascomercio\formulario\mdiPrincipal.vb` | Backup automático após o login (`CarregarBackupAutomaticoAsync`) e botão manual (`ExecutarBackupNuvemAsync`). |
| `nascomercio\formulario\fNotificacao.vb` | Avisos no canto da tela. |
| `nascomercio\relatorio\fRelatorioBackups.vb` + `Backups.rdlc` | Relatório de Backups. |
| `ncDados/ncPersistencia/ncRegras\*BackupNuvem.vb` | Acesso à tabela `backupnuvem`. |
| `scripts\new script\43 - backup_nuvem.sql` | Cria a tabela `backupnuvem`. |

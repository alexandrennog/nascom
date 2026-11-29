# Atualização automática: como publicar uma versão

Este guia é para o **desenvolvedor** que vai publicar versões novas do Nascomercio a partir da
própria máquina. A infraestrutura já está pronta e funcionando: bucket na AWS, chaves de
assinatura e o atualizador dentro do sistema. Você só precisa preparar a sua máquina uma vez e
depois seguir o passo a passo de cada versão.

---

## Como funciona todo o processo

### Visão geral

```
 SUA MÁQUINA                          AWS S3                             LOJA (cada computador)
 ───────────                          ──────                             ──────────────────────
 1. Compila (bin\Debug)
 2. NasPublicador publicar
    ├─ monta o .zip            ───►  nascom-atualizacoes/
    ├─ calcula o SHA-256               nascomercio/
    ├─ assina o versao.xml               ├─ teste/
    └─ envia .zip e depois               │   ├─ versao.xml
       o versao.xml                      │   └─ nascomercio-X.X.X.X.zip
                                         └─ producao/
                                             ├─ versao.xml
                                             └─ nascomercio-X.X.X.X.zip
                                                            ◄───  3. Loja abre o sistema
                                                                  4. Lê o versao.xml do canal
                                                                  5. Confere a assinatura
                                                                  6. Pergunta "Atualizar agora?"
                                                                  7. Baixa e confere o .zip
                                                                  8. NasAtualizador troca os arquivos
                                                                  9. Abre a versão nova
                                                                 10. Roda os scripts do banco
```

### As peças

| Peça | Onde fica | Função |
|---|---|---|
| `NasPublicador.exe` | Só na máquina de quem publica | Monta o pacote, assina e envia para a AWS. |
| `chave_privada.xml` | Só na máquina de quem publica | "Carimbo" que assina cada versão. É segredo. |
| `NasAtualizacao\ChavePublica.cs` | Dentro do sistema, em todas as lojas | "Foto do carimbo": a loja confere a assinatura com ela. Não é segredo. |
| `NasAtualizacao.dll` | Na loja, junto do `nascomercio.exe` | Na abertura do sistema, procura versão nova, baixa e confere. Também roda os scripts do banco. |
| `NasAtualizador.exe` | Na loja, junto do `nascomercio.exe` | Troca os arquivos com o sistema fechado. Guarda a versão antiga e volta para ela se a nova falhar. |
| Bucket `nascom-atualizacoes` | AWS S3, região us-east-1 | Guarda os pacotes. A pasta `nascomercio/` é de leitura pública; só o usuário `nascom-publicador` pode gravar. |

### O que acontece quando você publica

1. O publicador lê a **versão** do `nascomercio.exe`, definida no `AssemblyInfo.vb`.
2. Confere se a `chave_privada.xml` combina com a chave pública que está dentro da
   `NasAtualizacao.dll`. Se não combinar, para: as lojas recusariam o pacote.
3. Consulta a AWS e **recusa** se a versão não for maior que a já publicada naquele canal.
4. Monta o `nascomercio-X.X.X.X.zip` com todo o `bin\Debug`, **menos** os arquivos de cliente:
   `*.config`, `NFs\`, `arquivos_sped\`, backups, logs, certificado e `fundo.jpg`.
5. Calcula o **SHA-256** do zip, a "impressão digital" do arquivo.
6. Gera o `versao.xml`, com versão, nome do zip, tamanho, SHA-256, se é obrigatória e as notas,
   e **assina** esse arquivo com a chave privada.
7. Envia **primeiro o zip** e **depois o versao.xml**. Assim nenhuma loja enxerga a versão nova
   antes de o pacote estar completo lá.

### O que acontece na loja ao abrir o sistema

Tudo isto roda **antes da tela de login**, no `ApplicationEvents.vb`:

1. **Consulta.** Baixa o `versao.xml` do canal da loja (`producao`, ou `teste` se estiver no
   config).
2. **Confere a assinatura** com a chave pública embutida. Se não bater, recusa e só anota no
   log. Isso impede que um pacote falso seja instalado, mesmo que alguém mexa no S3.
3. **Compara a versão.** Só continua se a publicada for **maior** que a instalada. O sistema
   nunca volta versão.
4. **Pergunta ao usuário** *"Atualizar agora?"*. Se a versão for obrigatória, só avisa.
5. **Baixa o zip** e confere o tamanho e o SHA-256. Se não bater, descarta e abre normal.
6. **Passa o trabalho para o NasAtualizador.** Copia o `NasAtualizador.exe` para a pasta
   temporária do Windows, inicia ele e **fecha o sistema**. O sistema precisa estar fechado para
   os arquivos poderem ser trocados.

### O que o NasAtualizador faz

1. Espera o Nascomercio fechar. Se houver outra janela do sistema aberta, pede para fechar.
2. Confere o SHA-256 do pacote de novo.
3. Extrai o zip, recusando caminhos suspeitos como `..\`.
4. Faz uma **cópia de segurança** dos arquivos que vão ser trocados, na pasta `_versao_anterior`.
5. Copia os arquivos novos, **pulando os do cliente**.
6. Abre o sistema novo e espera ele confirmar que abriu.
7. **Se a versão nova não abrir**, devolve os arquivos da `_versao_anterior`, anota a versão em
   `atualizacao\versoes_com_falha.txt` (para não tentar de novo em loop) e abre a versão antiga.
   Se o problema foi um arquivo preso por antivírus ou rede, ele desfaz **sem** anotar e tenta de
   novo na próxima abertura.

### Scripts do banco

Depois de abrir, o sistema roda os scripts `.sql` que vieram **dentro** da versão
(`NasAtualizacao.csproj`, bloco `ScriptsBD`) e que ainda não rodaram naquela loja:

- o controle fica na tabela `atualizacao_scripts`, com uma linha por script;
- os scripts rodam em ordem de número;
- se vários computadores abrirem juntos, só um roda; os outros seguem normal;
- se um script falhar, o sistema para nele, avisa (no máximo uma vez por dia), deixa o sistema
  abrir e tenta de novo na próxima abertura.

### Garantias

- **O sistema sempre abre.** Sem internet, com a AWS fora do ar ou com qualquer erro, ele abre na
  versão atual e só anota o problema em `atualizacao\atualizacao.log`.
- **Os arquivos da loja nunca são trocados.** A configuração, as notas, o certificado e os
  backups ficam como estão.
- **Só instala o que a Nascom assinou.**

### Os canais

| Canal | Quem recebe |
|---|---|
| `teste` | Só instalações com `<add key="AtualizacaoCanal" value="teste" />` no `nascomercio.exe.config`. |
| `producao` | Todas as outras lojas. |

**Sempre publique primeiro em `teste`.**

### Logs e pastas na loja

| Caminho (dentro da pasta do sistema) | O que é |
|---|---|
| `atualizacao\atualizacao.log` | Tudo que aconteceu: consulta, download, troca e scripts. |
| `atualizacao\versoes_com_falha.txt` | Versões que não abriram e foram desfeitas naquele computador. |
| `_versao_anterior\` | Cópia da versão antes da última atualização. |

Exemplo de log de uma atualização que deu certo:
```
Nova versao disponivel: 2.3.3.0 (atual 2.3.2.0, obrigatoria=N).
Iniciando o atualizador para a versao 2.3.3.0.
[NasAtualizador] ==== Atualizacao 2.3.2.0 -> 2.3.3.0 ====
[NasAtualizador] Pacote extraido: 74 arquivo(s), 0 protegido(s) ignorado(s).
[NasAtualizador] Copia de seguranca: 74 arquivo(s) em _versao_anterior.
[NasAtualizador] 74 arquivo(s) instalado(s).
Sistema aberto na versao 2.3.3.0 depois da atualizacao.
[NasAtualizador] Nova versao abriu e confirmou. Atualizacao concluida.
```

---

## 1. Preparar a sua máquina (uma vez só)

### 1.1 Pegar os arquivos secretos

Todos os segredos do projeto ficam numa pasta só: **`nascom\segredos\`**. A pasta e os modelos
`*.exemplo.config` estão no Git; os arquivos de verdade não estão, de propósito. Os detalhes
estão em `segredos\LEIAME.md`.

Peça ao responsável (hoje, o Iago) os arquivos abaixo e coloque os dois em `nascom\segredos\`:

| Arquivo | O que é |
|---|---|
| `chave_privada.xml` | Chave que assina as versões. Sem ela as lojas recusam a atualização. |
| `publicador.segredos.config` | Chaves da AWS do usuário `nascom-publicador`. |

O publicador acha os dois sozinho nessa pasta. Por isso os comandos não precisam de `--chave`
nem de `--origem`.

Regras:

- **Nunca** coloque esses arquivos no Git, em e-mail, no chat ou na pasta de uma loja.
- **Nunca** rode `NasPublicador gerar-chaves`. Ele cria uma chave nova, e com ela **todas as
  lojas param de aceitar atualizações**.
- Se você perder a `chave_privada.xml`, peça de novo. Não gere outra.

### 1.2 Compilar

1. Abra `nascomercio.sln` no Visual Studio.
2. Deixe em **Debug**. Não use Release: o ClickOnce do projeto falha.
3. Use **Compilar → Recompilar Solução**.
4. Confira se existe `nascom\NasPublicador\bin\Debug\publicador.segredos.config`. A compilação
   copia esse arquivo de `nascom\segredos\`. Se não estiver lá, confira se ele está em
   `segredos\` e recompile.

### 1.3 Testar se a sua máquina consegue publicar

Abra o **Git Bash** e rode:
```
cd /c/Users/<seu usuário>/Desktop/Projetos/nascom/NasPublicador/bin/Debug
./NasPublicador.exe conferir --canal producao
```
Tem que terminar com `[OK] ... Publicacao OK.` Se der erro, veja a seção 5.

### 1.4 Montar uma "loja de teste" (uma vez)

Serve para ver a atualização acontecer antes de liberar para as lojas.

1. Com o sistema compilado **na versão que já está publicada** (antes de aumentar a versão),
   copie **todo** o conteúdo de `nascom\nascomercio\bin\Debug` para uma pasta separada.
   - Exemplo: `C:\Users\<seu usuário>\Desktop\Projetos\nascomercio_teste`.
2. No `nascomercio.exe.config` **dessa pasta**:
   - aponte a conexão para um **banco de teste**;
   - coloque `<add key="AtualizacaoCanal" value="teste" />`.
3. Abra o `nascomercio.exe` dessa pasta uma vez para conferir que abre.

> Não teste rodando direto do `bin\Debug`. Ele já vira a versão nova quando você compila, então
> não sobra nada para atualizar.

---

## 2. Publicar uma versão nova (toda vez)

> Nos comandos, troque `<seu usuário>` pelo seu usuário do Windows.

**1. Aumente a versão.** Em `nascomercio\My Project\AssemblyInfo.vb`, aumente as duas linhas e
**salve (Ctrl+S)**:
```vb
<Assembly: AssemblyVersion("2.3.4.0")>
<Assembly: AssemblyFileVersion("2.3.4.0")>
```
A versão nova precisa ser **maior** que a última publicada.

**2. Script de banco?** Se a versão mexe no banco, siga a seção 3 antes de continuar.

**3. Recompile.** Use **Recompilar Solução**, em Debug.

**4. Gere o pacote sem enviar, para conferir.** No Git Bash:
```
cd /c/Users/<seu usuário>/Desktop/Projetos/nascom/NasPublicador/bin/Debug

./NasPublicador.exe publicar --canal teste --notas "O que mudou nesta versão" --sem-envio
```
Confira na saída:
- `Versao do nascomercio.exe:` mostra a **versão nova**. Se mostrar a antiga, você não salvou ou
  não recompilou.
- Na lista *"ficaram fora do pacote"* aparecem os `.config`, a pasta `NFs\` e a pasta
  `arquivos_sped\`.

**5. Publique no canal de teste.** Rode o mesmo comando **sem** o `--sem-envio`. Tem que terminar
com:
```
[OK] Versao X.X.X.X publicada no canal 'teste'.
```

**6. Teste na loja de teste.** Abra o `nascomercio.exe` da pasta de teste. Tem que acontecer
isto:
- *"Existe uma nova versão..."*: clique **Sim**;
- a barra de download e a janela *"Atualizando o Nascomercio..."*;
- o sistema abrir sozinho.

O arquivo `atualizacao\atualizacao.log` da pasta de teste tem que terminar com:
```
Nova versao abriu e confirmou. Atualizacao concluida.
```

**7. Publique em produção.** Siga a seção 2.1: é o mesmo comando do passo 5, trocando
`--canal teste` por `--canal producao`.

**8. Confira.**
```
./NasPublicador.exe conferir --canal producao
```

Pronto: cada loja atualiza na próxima vez que abrir o sistema.

### Opções úteis do `publicar`

| Opção | Para que serve |
|---|---|
| `--notas "texto"` | Aparece para o cliente em "O que mudou". Escreva em linguagem de cliente. |
| `--obrigatoria` | O cliente não pode adiar a atualização. Use para correções graves (NFC-e etc.). |
| `--versao-minima 2.3.3.0` | Obrigatória só para quem está abaixo dessa versão. |
| `--sem-envio` | Só gera o pacote em `publicacao\<canal>`, sem enviar. |
| `--origem <pasta>` | Outra pasta de origem. Padrão: `nascom\nascomercio\bin\Debug`. |
| `--chave <arquivo>` | Outra chave privada. Padrão: `nascom\segredos\chave_privada.xml`. |

> **Não existe voltar versão.** Se publicar com defeito, corrija e publique uma versão **maior**.

---

## 2.1 Passar uma versão de TESTE para PRODUÇÃO

Na AWS **não se muda nada**. O bucket é o mesmo. O que separa teste de produção é só a pasta
do canal:

```
nascom-atualizacoes/nascomercio/teste/      ← só a loja de teste e as lojas piloto leem
nascom-atualizacoes/nascomercio/producao/   ← todas as lojas leem
```

Depois que a versão funcionou na loja de teste, publique **a mesma versão**, sem recompilar,
trocando só o canal para **`producao`**.

**Git Bash:**
```
cd /c/Users/<seu usuário>/Desktop/Projetos/nascom/NasPublicador/bin/Debug

./NasPublicador.exe publicar --canal producao --notas "O que mudou nesta versão"

./NasPublicador.exe conferir --canal producao
```

**cmd:**
```
cd C:\Users\<seu usuário>\Desktop\Projetos\nascom\NasPublicador\bin\Debug
NasPublicador.exe publicar --canal producao --notas "O que mudou nesta versão"
NasPublicador.exe conferir --canal producao
```

O `conferir` tem que terminar com `[OK] ... Publicacao OK.` A partir daí, as lojas recebem a
versão na próxima vez que abrirem o sistema.

> ⚠️ Entre o teste e a produção **não recompile e não mude nada**. O `bin\Debug` precisa ser
> exatamente o que foi testado.

### Trocar o canal de uma instalação

O canal de cada computador fica no `nascomercio.exe.config` **daquele computador**, dentro de
`<appSettings>`:

| Para o computador receber… | Deixe assim |
|---|---|
| só as versões de **teste** (loja de teste, lojas piloto) | `<add key="AtualizacaoCanal" value="teste" />` |
| as versões de **produção** (padrão de todas as lojas) | `<add key="AtualizacaoCanal" value="producao" />`, ou apague a linha |

Depois de trocar, feche e abra o sistema. Ele passa a consultar o canal novo na próxima
abertura.

### Primeira vez numa loja

Lojas com uma versão **antiga, sem o atualizador**, não recebem nada sozinhas. Elas ainda não
têm o código que consulta a AWS. Nelas, a primeira versão com atualização automática precisa ser
instalada **manualmente**, uma vez só:

1. Instale pelo instalador, ou copie o `bin\Debug` para a pasta do sistema. **Não sobrescreva o
   `nascomercio.exe.config` da loja.**
2. Confira se `NasAtualizacao.dll` e `NasAtualizador.exe` ficaram na pasta.
3. Se o sistema estiver em `C:\Program Files (x86)\Nascomercio`, rode uma vez no **cmd como
   administrador**:
   ```
   icacls "C:\Program Files (x86)\Nascomercio" /grant *S-1-5-32-545:(OI)(CI)M /T
   ```

Da versão seguinte em diante, a loja atualiza sozinha.

---

## 3. Versão com script de banco

1. Crie o script em `scripts\new script\` com o **número seguinte**. Exemplo:
   `46 - nome_do_ajuste.sql`.
2. O script **tem que poder rodar mais de uma vez sem erro**. Use:
   - `CREATE TABLE IF NOT EXISTS`;
   - `DROP PROCEDURE IF EXISTS` antes de `CREATE PROCEDURE`;
   - os procedimentos `nc_add_coluna` e `nc_add_indice` (copie o começo do script 44).
3. Inclua o script em `NasAtualizacao\NasAtualizacao.csproj`, no bloco `ScriptsBD`:
   ```xml
   <EmbeddedResource Include="..\scripts\new script\46 - nome_do_ajuste.sql">
     <Link>ScriptsBD\46 - nome_do_ajuste.sql</Link>
     <LogicalName>ScriptsBD.46 - nome_do_ajuste.sql</LogicalName>
   </EmbeddedResource>
   ```
4. Rode o script **duas vezes** no seu banco pelo Workbench. As duas têm que dar certo.
5. **Nunca altere um script já publicado.** O sistema roda cada script uma vez por loja. Para
   corrigir, crie outro com o número seguinte.
6. Script que altera tabela grande, como `vendas`, trava essa tabela enquanto roda. Publique
   esse tipo de versão **fora do horário de venda**.

Na loja, os scripts rodam sozinhos ao abrir, em ordem. O controle fica na tabela
`atualizacao_scripts`.

---

## 4. Comandos no cmd (se não usar Git Bash)

No Git Bash os caminhos usam `/` e o executável é chamado com `./`. No **cmd** é assim:
```
cd C:\Users\<seu usuário>\Desktop\Projetos\nascom\NasPublicador\bin\Debug
NasPublicador.exe publicar --canal teste --notas "O que mudou"
NasPublicador.exe conferir --canal producao
```

---

## 5. Se der erro

| Erro | Solução |
|---|---|
| Mostra a versão antiga em `Versao do nascomercio.exe` | Salve o `AssemblyInfo.vb` e use **Recompilar Solução**. |
| *"nao e maior que a publicada"* | Aumente a versão no `AssemblyInfo.vb` e recompile. |
| *"chave privada ... NAO corresponde"* | Você está usando a `chave_privada.xml` errada. Peça a oficial. |
| *"SEM chave publica"* | O `NasAtualizacao\ChavePublica.cs` foi apagado ou alterado. Restaure pelo Git. |
| *"Nao achei nascomercio.exe"* ou *"Nao achei nascom\nascomercio\bin\Debug"* | A solução não foi compilada em Debug. Compile, ou informe a pasta com `--origem <pasta>`. |
| *"Nao achei a chave_privada.xml"* | Falta a `chave_privada.xml` em `nascom\segredos\`. Peça ao responsável. |
| Erro de acesso negado ou credencial na AWS | Falta o `publicador.segredos.config` em `nascom\segredos\` (e recompilar), ou as chaves estão erradas. |
| `cd C:\...` deu *"No such file or directory"* | No Git Bash use `/c/Users/...`. Ou use o cmd (seção 4). |
| *"NasPublicador.exe: command not found"* | No Git Bash é `./NasPublicador.exe`. |
| A loja de teste mostra *"Tempo de uso expirado"* | É a licença do banco de teste, não a atualização. **Só no banco de teste**: `UPDATE parametros SET valor='' WHERE descricao LIKE 'Chave de Valida%';` e entre de novo. O sistema gera uma chave de 90 dias. |
| A loja de teste não oferece a versão nova | No `nascomercio.exe.config` da pasta de teste, confira `AtualizacaoCanal=teste`. Veja o `atualizacao\atualizacao.log` da pasta. |

Se uma **loja** reclamar de algo, o primeiro lugar para olhar é o
`<pasta do sistema>\atualizacao\atualizacao.log` daquele computador.

# Publicar uma versão nova na AWS (passo a passo)

Guia rápido para mandar uma versão nova do Nascomercio para as lojas pela atualização
automática. A explicação completa de como tudo funciona está em
`MANUAL_ATUALIZACAO_AUTOMATICA.md`.

> **Antes da primeira vez nesta máquina:** a pasta `nascom\segredos\` precisa ter a
> `chave_privada.xml` e o `publicador.segredos.config`. Veja `segredos\LEIAME.md`.

---

## 1. Aumentar a versão

O publicador só aceita uma versão **maior** que a que já está publicada no canal.

Em `nascomercio\My Project\AssemblyInfo.vb`, aumente as **duas** linhas (exemplo: de 2.3.3.0
para 2.3.4.0):

```vb
<Assembly: AssemblyVersion("2.3.4.0")>
<Assembly: AssemblyFileVersion("2.3.4.0")>
```

Salve (Ctrl+S).

**A versão mexe no banco?** Antes de recompilar, siga a seção 3 do
`MANUAL_ATUALIZACAO_AUTOMATICA.md` (script de banco).

Use **Compilação → Recompilar Solução**, em **Debug**.

---

## 2. Abrir o publicador no Git Bash

```
cd /c/Users/<seu usuário>/Desktop/Projetos/nascom/NasPublicador/bin/Debug
```

---

## 3. Conferir o pacote (sem enviar nada)

```
./NasPublicador.exe publicar --canal teste --notas "O que mudou nesta versão" --sem-envio
```

Confira na saída:
- `Versao do nascomercio.exe:` mostra a versão nova (ex.: `2.3.4.0`);
- `Chave:` aponta para `...\segredos\chave_privada.xml`;
- na lista *"ficaram fora do pacote"* aparecem os `.config`, a pasta `NFs\` e a pasta
  `arquivos_sped\`;
- termina com `[OK] versao.xml assinado`.

---

## 4. Publicar no canal TESTE

```
./NasPublicador.exe publicar --canal teste --notas "O que mudou nesta versão"
```

Tem que terminar com `[OK] Versao X.X.X.X publicada no canal 'teste'.`

---

## 5. Conferir o que ficou publicado

```
./NasPublicador.exe conferir --canal teste
```

Tem que terminar com `[OK] ... Publicacao OK.`

---

## 6. Testar na loja de teste

Abra o sistema na loja de teste (configurada com `AtualizacaoCanal=teste`):

1. Ele pergunta se quer atualizar. Responda **Sim**.
2. O sistema fecha, atualiza e abre sozinho na versão nova.
3. Teste o que mudou.

O `atualizacao\atualizacao.log` da pasta de teste tem que terminar com:
```
Nova versao abriu e confirmou. Atualizacao concluida.
```

---

## 7. Publicar em PRODUÇÃO

Só depois de testar. **Não recompile e não mude nada** entre o teste e a produção: o
`bin\Debug` precisa ser exatamente o que foi testado.

```
./NasPublicador.exe publicar --canal producao --notas "O que mudou nesta versão"
./NasPublicador.exe conferir --canal producao
```

As lojas recebem a versão na próxima vez que abrirem o sistema.

> **Não existe voltar versão.** Se publicar com defeito, corrija e publique uma versão **maior**.

---

## Opções úteis

| Opção | Para quê |
|---|---|
| `--notas "texto"` | Aparece para o cliente em "O que mudou". Escreva em linguagem de cliente. |
| `--obrigatoria` | A loja não pode deixar para depois: só avisa e atualiza. |
| `--versao-minima 2.3.3.0` | Obrigatória só para quem está **abaixo** dessa versão. |
| `--sem-envio` | Só monta e confere o pacote (em `publicacao\<canal>`), sem mandar para a AWS. |
| `--origem <pasta>` | Outra pasta de origem. Padrão: `nascom\nascomercio\bin\Debug`. |
| `--chave <arquivo>` | Outra chave privada. Padrão: `nascom\segredos\chave_privada.xml`. |

No **cmd** (em vez do Git Bash) é assim:
```
cd C:\Users\<seu usuário>\Desktop\Projetos\nascom\NasPublicador\bin\Debug
NasPublicador.exe publicar --canal teste --notas "O que mudou nesta versão"
NasPublicador.exe conferir --canal teste
```

---

## Se der erro

| Mensagem | O que fazer |
|---|---|
| *"nao e maior que a publicada"* | Aumente a versão no `AssemblyInfo.vb` (passo 1) e recompile. |
| Mostra a versão antiga em `Versao do nascomercio.exe` | Salve o `AssemblyInfo.vb` e use **Recompilar Solução**. |
| *"Nao achei a chave_privada.xml"* | Falta a `chave_privada.xml` em `nascom\segredos\`. Peça ao responsável. |
| *"chave privada ... NAO corresponde"* | A `chave_privada.xml` não é a oficial. Peça a correta. |
| Acesso negado / credencial na AWS | Falta o `publicador.segredos.config` em `nascom\segredos\` (e recompilar), ou as chaves estão erradas. |
| `cd` deu *"No such file or directory"* | No Git Bash use `/c/Users/...`, com `/`. |
| *"NasPublicador.exe: command not found"* | No Git Bash é `./NasPublicador.exe`. |
| A loja de teste não oferece a versão | Confira `AtualizacaoCanal=teste` no `nascomercio.exe.config` dela e veja o `atualizacao\atualizacao.log`. |

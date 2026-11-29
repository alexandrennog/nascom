# Pasta `segredos`

Todos os arquivos secretos do projeto ficam **aqui, num lugar só**.

O Git guarda **só este LEIAME e os modelos `*.exemplo.*`**. Todo o resto desta pasta é
ignorado pelo Git (`.gitignore`), de propósito.

## O que deve ter aqui

| Arquivo | Vai para o Git? | Para que serve | Quem usa |
|---|---|---|---|
| `LEIAME.md` | ✅ sim | Este guia. | — |
| `backup.segredos.exemplo.config` | ✅ sim | Modelo vazio do arquivo abaixo. | — |
| `publicador.segredos.exemplo.config` | ✅ sim | Modelo vazio do arquivo abaixo. | — |
| `chave_privada.exemplo.xml` | ✅ sim | Modelo, só com o formato, da `chave_privada.xml`. **Não é uma chave de verdade.** | — |
| `chave_publica.exemplo.xml` | ✅ sim | Modelo, só com o formato, da `chave_publica.xml`. | — |
| `backup.segredos.config` | ❌ **não** | Chaves AWS do **backup**. | `nascomercio`: copiado para o `bin\Debug` e instalado nas lojas. |
| `publicador.segredos.config` | ❌ **não** | Chaves AWS do usuário `nascom-publicador`. | `NasPublicador`: copiado para o `bin\Debug` dele. **Nunca vai para as lojas.** |
| `chave_privada.xml` | ❌ **não** | Assina as versões da atualização automática. | `NasPublicador`, que acha sozinho aqui. |
| `chave_publica.xml` | ❌ não (não é segredo) | Cópia da chave que já está em `NasAtualizacao\ChavePublica.cs`. | Só referência. |

## Máquina nova

1. Peça ao responsável (hoje, o Iago) os arquivos secretos:
   - `backup.segredos.config`;
   - `publicador.segredos.config`;
   - `chave_privada.xml`.
2. Coloque os três **nesta pasta**, `nascom\segredos\`.
3. No Visual Studio, use **Recompilar Solução** em Debug.

Se faltar um dos `.config`, crie a partir do modelo `.exemplo.config` e preencha. Os `.exemplo.xml` mostram só o formato das chaves e não servem para assinar. **Nunca gere uma
`chave_privada.xml` nova**: ela faz as lojas pararem de aceitar atualizações.

## Regras

- Não mande esses arquivos por e-mail, chat ou Git. Use pen drive ou cofre de senhas.
- Se alguma chave vazar, troque na AWS (IAM → usuário → Credenciais de segurança) e atualize o
  arquivo aqui.
- Manuais: `MANUAL_ATUALIZACAO_AUTOMATICA.md` e `MANUAL_BACKUP.md`, na raiz do repositório.

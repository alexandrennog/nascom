# NasPublicador

Ferramenta **interna da Nascom** para publicar versões novas do Nascomercio na atualização
automática. Ela não vai para o cliente.

**O passo a passo completo está no manual, na raiz do repositório:**
`MANUAL_ATUALIZACAO_AUTOMATICA.md`

Resumo do dia a dia (Git Bash, compilado em **Debug**):

```
cd /c/Users/<usuário>/Desktop/Projetos/nascom/NasPublicador/bin/Debug

# 1) conferir o pacote sem enviar
./NasPublicador.exe publicar --origem "C:/Users/<usuário>/Desktop/Projetos/nascom/nascomercio/bin/Debug" --chave "C:/Users/<usuário>/nascom-chaves/chave_privada.xml" --canal teste --notas "o que mudou" --sem-envio

# 2) publicar (teste e, depois de testar, producao)
./NasPublicador.exe publicar --origem "C:/Users/<usuário>/Desktop/Projetos/nascom/nascomercio/bin/Debug" --chave "C:/Users/<usuário>/nascom-chaves/chave_privada.xml" --canal teste --notas "o que mudou"

# 3) conferir o que está publicado
./NasPublicador.exe conferir --canal producao
```

Arquivos que **nunca** vão para o Git:

- `publicador.segredos.config`, com as chaves AWS do usuário `nascom-publicador`. O modelo é o
  `publicador.segredos.exemplo.config`.
- `chave_privada.xml`, que fica em `C:\Users\<usuário>\nascom-chaves\`.

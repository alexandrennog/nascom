# NasPublicador

Ferramenta **interna da Nascom** para publicar versões novas do Nascomercio na atualização
automática. Ela não vai para o cliente.

**Passo a passo para publicar:** `PUBLICAR_VERSAO.md`, na raiz do repositório.
**Como tudo funciona e preparar a máquina:** `MANUAL_ATUALIZACAO_AUTOMATICA.md`.

Resumo do dia a dia (Git Bash, compilado em **Debug**):

```
cd /c/Users/<usuário>/Desktop/Projetos/nascom/NasPublicador/bin/Debug

# 1) conferir o pacote sem enviar
./NasPublicador.exe publicar --canal teste --notas "o que mudou" --sem-envio

# 2) publicar (teste e, depois de testar, producao)
./NasPublicador.exe publicar --canal teste --notas "o que mudou"

# 3) conferir o que está publicado
./NasPublicador.exe conferir --canal producao
```

Os segredos (`publicador.segredos.config` e `chave_privada.xml`) ficam em **`nascom\segredos\`**,
fora do Git. O publicador acha os dois sozinho. Veja `segredos\LEIAME.md`.

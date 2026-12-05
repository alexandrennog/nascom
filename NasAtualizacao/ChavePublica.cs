namespace NasAtualizacao
{
    /// <summary>
    /// Chave PUBLICA da Nascom usada para conferir a assinatura do versao.xml.
    ///
    /// COMO PREENCHER (uma vez so -- JA ESTA PREENCHIDA, nao mexa):
    ///   1. Rode:  NasPublicador.exe gerar-chaves
    ///      (cria chave_privada.xml e chave_publica.xml em nascom\segredos)
    ///   2. Copie o conteudo de chave_publica.xml para a constante abaixo.
    ///   3. Guarde uma copia da chave_privada.xml em lugar seguro (pen drive / cofre de
    ///      senhas). NUNCA coloque ela no Git, no S3 ou na pasta do sistema.
    ///
    /// Enquanto estiver vazia, a atualizacao automatica fica DESLIGADA (o sistema
    /// nao aceita nenhum pacote sem conseguir conferir a assinatura).
    ///
    /// Trocar a chave: as lojas so conhecem a chave publica que esta na dll delas.
    /// Coloque a NOVA aqui e publique essa versao assinando com a privada ANTIGA
    /// (--chave <antiga>); depois que as lojas atualizarem, passe a usar a nova.
    /// Sem a privada antiga, cada loja precisa de instalacao manual.
    /// </summary>
    public static class ChavePublica
    {
        public const string Xml = "<RSAKeyValue><Modulus>0/aNQYCzkUomXQrmuEsCTchvwZF6MY62ovLExwibr7QzhpdGIPtc6+ih6Rkb8oti9Rxti6wGpOtD3sGWovi5tX3AakzrDt2cwAgi5IltGxwPEFf2pAUtKwsBSHXZiNNrfZP5LO12gm96NToqkv+Cx8dAh548euFsDWT3qsFLHvqruOlJyGDefepx+XnRR3L25KESg27qDWdnZVvo5SkKGQUxzBqEdypamID2ADX+IijS7F3cpZcm96QHBQORT89YcRtOgUmsmDIrIPYqVkfroe87Jbx4z2phlm+OMXDS6me5JNPXwTF6ihQ3btLHKOUBhWJ8VMQqeG3WWGOc3+wqVH8X+cazLh+xEWNvNq+DFwLiDGJJMC2NiLBYFKNrXjh7YLTl7B2NKzH9RRT1vUJqK5qjT0iwLanZTMjBj7SIOGUa/p+ZwIJ1hOIFL2TKlDFjkPcDm2goXdgY3nLj6KGTJU+9AC7h5xok30BqMC34hBPYE/Y8VfD8Pk2kKlTg/vDB</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
    }
}

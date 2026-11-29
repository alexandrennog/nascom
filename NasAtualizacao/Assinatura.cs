using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NasAtualizacao
{
    // Este arquivo tambem entra (por link) no NasAtualizador.exe. La a classe fica
    // "internal": o nascomercio referencia as duas saidas (NasAtualizacao.dll e
    // NasAtualizador.exe) e, se as duas tivessem a mesma classe publica, o VB acusaria
    // "ambiguous in the namespace" ao compilar.
    /// <summary>
    /// Assinatura digital do arquivo de versao (RSA 3072 + SHA-256) e SHA-256 do pacote.
    ///
    ///  - A CHAVE PRIVADA fica so com a Nascom (fora do Git, fora da nuvem). E usada
    ///    pelo NasPublicador para assinar cada publicacao.
    ///  - A CHAVE PUBLICA fica embutida no sistema (ChavePublica.cs). Com ela o sistema
    ///    confere se o versao.xml foi mesmo publicado pela Nascom.
    /// </summary>
#if NASATUALIZADOR
    internal static class Assinatura
#else
    public static class Assinatura
#endif
    {
        public const int TamanhoChave = 3072;

        // PROV_RSA_AES: provedor do Windows que suporta SHA-256 (o padrao antigo,
        // PROV_RSA_FULL, da "algoritmo invalido" com SHA-256 em algumas maquinas).
        private const int ProvedorRsaAes = 24;

        private static RSACryptoServiceProvider NovoRsa(int bits)
        {
            RSACryptoServiceProvider rsa;
            try
            {
                rsa = new RSACryptoServiceProvider(bits, new CspParameters(ProvedorRsaAes));
            }
            catch (CryptographicException)
            {
                rsa = new RSACryptoServiceProvider(bits);
            }

            // Nunca grava a chave no repositorio de chaves do Windows (so em memoria).
            rsa.PersistKeyInCsp = false;
            return rsa;
        }

        /// <summary>
        /// Carrega uma chave (XML) tentando, nesta ordem: chave so em memoria no provedor
        /// AES (nao cria nada no perfil do usuario -- funciona em perfil temporario/
        /// restrito); provedor AES normal; provedor padrao.
        /// </summary>
        private static RSACryptoServiceProvider CarregarChave(string xml)
        {
            CryptographicException ultimoErro = null;
            for (int tentativa = 0; tentativa < 3; tentativa++)
            {
                RSACryptoServiceProvider rsa = null;
                try
                {
                    if (tentativa == 0)
                    {
                        var csp = new CspParameters(ProvedorRsaAes);
                        csp.Flags = CspProviderFlags.CreateEphemeralKey;
                        rsa = new RSACryptoServiceProvider(csp);
                    }
                    else if (tentativa == 1)
                    {
                        rsa = new RSACryptoServiceProvider(new CspParameters(ProvedorRsaAes));
                        rsa.PersistKeyInCsp = false;
                    }
                    else
                    {
                        rsa = new RSACryptoServiceProvider();
                        rsa.PersistKeyInCsp = false;
                    }

                    rsa.FromXmlString(xml);
                    return rsa;
                }
                catch (CryptographicException ex)
                {
                    ultimoErro = ex;
                    if (rsa != null)
                    {
                        rsa.Dispose();
                    }
                }
            }

            throw ultimoErro;
        }

        /// <summary>Gera um novo par de chaves. Retorna (privadaXml, publicaXml).</summary>
        public static void GerarChaves(out string privadaXml, out string publicaXml)
        {
            using (RSACryptoServiceProvider rsa = NovoRsa(TamanhoChave))
            {
                privadaXml = rsa.ToXmlString(true);
                publicaXml = rsa.ToXmlString(false);
            }
        }

        public static string Assinar(byte[] dados, string chavePrivadaXml)
        {
            using (RSACryptoServiceProvider rsa = CarregarChave(chavePrivadaXml))
            {
                if (rsa.PublicOnly)
                {
                    throw new CryptographicException("O arquivo informado tem so a chave PUBLICA; para assinar e preciso a chave PRIVADA.");
                }

                byte[] assinatura = rsa.SignData(dados, CryptoConfig.MapNameToOID("SHA256"));
                return Convert.ToBase64String(assinatura);
            }
        }

        public static bool Verificar(byte[] dados, string assinaturaBase64, string chavePublicaXml)
        {
            if (string.IsNullOrWhiteSpace(assinaturaBase64) || string.IsNullOrWhiteSpace(chavePublicaXml))
            {
                return false;
            }

            byte[] assinatura;
            try
            {
                assinatura = Convert.FromBase64String(assinaturaBase64.Trim());
            }
            catch (FormatException)
            {
                return false;
            }

            using (RSACryptoServiceProvider rsa = CarregarChave(chavePublicaXml))
            {
                return rsa.VerifyData(dados, CryptoConfig.MapNameToOID("SHA256"), assinatura);
            }
        }

        public static string Sha256Arquivo(string caminho)
        {
            using (FileStream fs = File.OpenRead(caminho))
            using (SHA256 sha = SHA256.Create())
            {
                return Hex(sha.ComputeHash(fs));
            }
        }

        public static string Hex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
            {
                sb.Append(b.ToString("x2"));
            }

            return sb.ToString();
        }

        /// <summary>Compara dois hashes em hexadecimal sem diferenciar maiusculas.</summary>
        public static bool HashIgual(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
                   string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}

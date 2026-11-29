using System;
using System.IO;

namespace NasAtualizacao
{
    // Este arquivo tambem entra (por link) no NasAtualizador.exe. La a classe fica
    // "internal": o nascomercio referencia as duas saidas (NasAtualizacao.dll e
    // NasAtualizador.exe) e, se as duas tivessem a mesma classe publica, o VB acusaria
    // "ambiguous in the namespace" ao compilar.
    /// <summary>
    /// Arquivos e pastas da instalacao que pertencem ao CLIENTE e nunca podem ser
    /// trocados por uma atualizacao (configuracao da loja, notas fiscais, certificado,
    /// backups, logs...).
    ///
    /// Esta mesma regra e usada em dois lugares (arquivo compartilhado por link):
    ///   - NasPublicador: nem coloca esses arquivos no pacote (.zip);
    ///   - NasAtualizador: mesmo que algum venha no pacote, pula na hora de copiar.
    /// </summary>
#if NASATUALIZADOR
    internal static class Protecao
#else
    public static class Protecao
#endif
    {
        // Pastas (primeiro nivel dentro da pasta do sistema) que nunca sao tocadas.
        private static readonly string[] PastasProtegidas =
        {
            "NFs", "NFe", "NFCe", "XML", "Xmls",
            "backup", "backups", "log", "logs", "Logs",
            "atualizacao", "_versao_anterior",
            "arquivos_sped",   // arquivos SPED gerados pela loja
        };

        // Extensoes que sao sempre do cliente.
        private static readonly string[] ExtensoesProtegidas =
        {
            ".config",      // nascomercio.exe.config, backup.segredos.config, *.dll.config
            ".pfx", ".p12", // certificado digital
            ".ini",
            ".log",
            ".sql", ".zip", ".bak",
            ".vshost.exe",
        };

        // Arquivos especificos que o cliente pode ter personalizado.
        private static readonly string[] ArquivosProtegidos =
        {
            "fundo.jpg",
            "DarumaFrameWork_SAT.xml",
        };

        /// <summary>
        /// caminhoRelativo: caminho dentro da pasta do sistema, ex. "nascomercio.exe",
        /// "pt-BR\nascomercio.resources.dll". Aceita "/" ou "\".
        /// </summary>
        public static bool EhProtegido(string caminhoRelativo)
        {
            if (string.IsNullOrWhiteSpace(caminhoRelativo))
            {
                return true;
            }

            string rel = caminhoRelativo.Replace('/', '\\').TrimStart('\\');
            string nome = rel;
            int barra = rel.LastIndexOf('\\');
            if (barra >= 0)
            {
                nome = rel.Substring(barra + 1);
            }

            int primeiraBarra = rel.IndexOf('\\');
            if (primeiraBarra > 0)
            {
                string primeiraPasta = rel.Substring(0, primeiraBarra);
                foreach (string p in PastasProtegidas)
                {
                    if (string.Equals(p, primeiraPasta, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            foreach (string a in ArquivosProtegidos)
            {
                if (string.Equals(a, nome, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            foreach (string ext in ExtensoesProtegidas)
            {
                if (nome.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            // Arquivos de configuracao temporarios do Visual Studio
            if (nome.IndexOf(".vshost.", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Confere se um caminho relativo vindo de dentro do pacote e seguro
        /// (sem "..", sem caminho absoluto, sem unidade "C:").
        /// </summary>
        public static bool CaminhoSeguro(string caminhoRelativo)
        {
            if (string.IsNullOrWhiteSpace(caminhoRelativo))
            {
                return false;
            }

            string rel = caminhoRelativo.Replace('/', '\\');
            if (rel.StartsWith("\\") || rel.IndexOf(':') >= 0)
            {
                return false;
            }

            foreach (string parte in rel.Split('\\'))
            {
                if (parte == "..")
                {
                    return false;
                }
            }

            return rel.IndexOfAny(Path.GetInvalidPathChars()) < 0;
        }
    }
}

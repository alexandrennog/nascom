using System;
using System.IO;
using System.Text;

namespace NasAtualizacao
{
    // Este arquivo tambem entra (por link) no NasAtualizador.exe. La a classe fica
    // "internal": o nascomercio referencia as duas saidas (NasAtualizacao.dll e
    // NasAtualizador.exe) e, se as duas tivessem a mesma classe publica, o VB acusaria
    // "ambiguous in the namespace" ao compilar.
    /// <summary>
    /// Log simples em &lt;pasta do sistema&gt;\atualizacao\atualizacao.log. Nunca lanca
    /// excecao (log nao pode derrubar a abertura do sistema). Mantem o arquivo pequeno:
    /// passando de 1 MB, renomeia para atualizacao.log.1 e comeca outro.
    /// </summary>
#if NASATUALIZADOR
    internal static class LogAtualizacao
#else
    public static class LogAtualizacao
#endif
    {
        private static readonly object Trava = new object();
        private const long TamanhoMaximo = 1024 * 1024;

        public static string PastaSistema
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/'); }
        }

        public static string PastaAtualizacao(string pastaSistema)
        {
            return Path.Combine(pastaSistema, "atualizacao");
        }

        public static void Gravar(string pastaSistema, string mensagem)
        {
            try
            {
                lock (Trava)
                {
                    string pasta = PastaAtualizacao(pastaSistema);
                    Directory.CreateDirectory(pasta);
                    string arquivo = Path.Combine(pasta, "atualizacao.log");

                    var info = new FileInfo(arquivo);
                    if (info.Exists && info.Length > TamanhoMaximo)
                    {
                        string antigo = arquivo + ".1";
                        if (File.Exists(antigo))
                        {
                            File.Delete(antigo);
                        }

                        File.Move(arquivo, antigo);
                    }

                    string linha = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + Environment.MachineName + "] " +
                                   mensagem + Environment.NewLine;
                    File.AppendAllText(arquivo, linha, new UTF8Encoding(false));
                }
            }
            catch
            {
                // log e best-effort
            }
        }

        public static void Gravar(string mensagem)
        {
            Gravar(PastaSistema, mensagem);
        }
    }
}

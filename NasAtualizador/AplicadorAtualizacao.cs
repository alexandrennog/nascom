using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NasAtualizacao;

namespace NasAtualizador
{
    public sealed class OpcoesAtualizacao
    {
        public int Pid { get; set; }
        public string Pasta { get; set; }
        public string Exe { get; set; }
        public string Pacote { get; set; }
        public string Sha256 { get; set; }
        public string Versao { get; set; }
        public string VersaoAnterior { get; set; }
        public bool Silencioso { get; set; }
        public int SegundosConfirmacao { get; set; }

        public OpcoesAtualizacao()
        {
            SegundosConfirmacao = 180;
        }

        public static OpcoesAtualizacao Ler(string[] args)
        {
            var o = new OpcoesAtualizacao();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                string v = i + 1 < args.Length ? args[i + 1] : null;
                switch (a)
                {
                    case "--pid": o.Pid = int.Parse(v); i++; break;
                    case "--pasta": o.Pasta = v.TrimEnd('\\', '/'); i++; break;
                    case "--exe": o.Exe = v; i++; break;
                    case "--pacote": o.Pacote = v; i++; break;
                    case "--sha256": o.Sha256 = v; i++; break;
                    case "--versao": o.Versao = v; i++; break;
                    case "--versao-anterior": o.VersaoAnterior = v; i++; break;
                    case "--segundos-confirmacao": o.SegundosConfirmacao = int.Parse(v); i++; break;
                    case "--silencioso": o.Silencioso = true; break;
                }
            }

            if (string.IsNullOrEmpty(o.Pasta) || string.IsNullOrEmpty(o.Exe) || string.IsNullOrEmpty(o.Pacote) ||
                string.IsNullOrEmpty(o.Sha256) || string.IsNullOrEmpty(o.Versao))
            {
                throw new ArgumentException("Parâmetros incompletos. Este programa é iniciado pelo Nascomercio.");
            }

            if (o.Exe.IndexOfAny(new[] { '\\', '/', ':' }) >= 0)
            {
                throw new ArgumentException("Nome do executável inválido.");
            }

            return o;
        }
    }

    /// <summary>
    /// Interface com a tela (ou nada, no modo silencioso usado em testes).
    /// </summary>
    public interface ITelaAtualizacao
    {
        void Status(string texto);

        /// <summary>Pergunta "Tentar novamente / Cancelar". True = tentar de novo.</summary>
        bool TentarNovamente(string texto);

        void Aviso(string texto, bool erro);

        /// <summary>Esconde a janela (continua trabalhando em segundo plano).</summary>
        void Ocultar();
    }

    /// <summary>
    /// Faz a troca dos arquivos com seguranca:
    ///  1. espera o Nascomercio fechar (todas as janelas abertas desta pasta);
    ///  2. confere o SHA-256 do pacote de novo;
    ///  3. extrai para atualizacao\novo e confere os caminhos;
    ///  4. guarda os arquivos que serao trocados em _versao_anterior;
    ///  5. copia os novos (pulando os protegidos: configs, NFs, certificado...);
    ///  6. abre o sistema novo e espera ele confirmar que abriu (ok_&lt;versao&gt;.txt);
    ///  7. se algo der errado em 5 ou 6: desfaz tudo (volta _versao_anterior), anota a
    ///     versao em versoes_com_falha.txt (para nao ficar tentando em loop) e abre a
    ///     versao anterior.
    /// </summary>
    public sealed class AplicadorAtualizacao
    {
        // Iguais aos de NasAtualizacao.VerificadorAtualizacao (o atualizador roda
        // sozinho na pasta temporaria, sem a NasAtualizacao.dll do lado).
        public const string ArgumentoPular = "--pular-atualizacao";
        public const string ArgumentoAtualizado = "--atualizado";
        public const string ArquivoVersoesComFalha = "versoes_com_falha.txt";
        public const string PastaBackup = "_versao_anterior";
        private const string ArquivoLista = "_lista_atualizacao.txt";
        private const int MinutosVigia = 30;

        private readonly OpcoesAtualizacao o;
        private readonly ITelaAtualizacao tela;
        private readonly string pastaAtualizacao;
        private readonly string pastaNovo;
        private readonly string pastaBackup;

        public AplicadorAtualizacao(OpcoesAtualizacao opcoes, ITelaAtualizacao tela)
        {
            o = opcoes;
            this.tela = tela;
            pastaAtualizacao = LogAtualizacao.PastaAtualizacao(o.Pasta);
            pastaNovo = Path.Combine(pastaAtualizacao, "novo");
            pastaBackup = Path.Combine(o.Pasta, PastaBackup);
        }

        /// <summary>0 = atualizado; 1 = cancelado sem mudar nada; 2 = falhou e voltou a versao anterior.</summary>
        public int Executar()
        {
            Log("==== Atualizacao " + (o.VersaoAnterior ?? "?") + " -> " + o.Versao + " ====");

            // 1. Esperar o sistema fechar ----------------------------------------------
            tela.Status("Aguardando o Nascomercio fechar...");
            if (!EsperarSistemaFechar())
            {
                Log("Cancelado: o sistema continuou aberto.");
                AbrirSistema(ArgumentoPular);
                return 1;
            }

            // 2/3. Conferir e extrair -------------------------------------------------
            List<string> arquivos;
            try
            {
                tela.Status("Conferindo o pacote da versão " + o.Versao + "...");
                if (!Assinatura.HashIgual(Sha256(o.Pacote), o.Sha256))
                {
                    throw new InvalidDataException("O pacote baixado não confere (SHA-256).");
                }

                tela.Status("Preparando os arquivos...");
                arquivos = Extrair();
            }
            catch (Exception ex)
            {
                Log("Cancelado antes de trocar arquivos: " + ex.Message);
                tela.Aviso("Não foi possível preparar a atualização:" + Environment.NewLine + ex.Message +
                           Environment.NewLine + Environment.NewLine + "O sistema vai abrir na versão atual.", true);
                ApagarSemErro(pastaNovo);
                AbrirSistema(ArgumentoPular);
                return 1;
            }

            // 4/5. Copia de seguranca e troca -----------------------------------------
            var lista = new List<string>(); // "S|rel" = existia (tem backup), "N|rel" = arquivo novo
            try
            {
                tela.Status("Fazendo cópia de segurança da versão atual...");
                FazerBackup(arquivos, lista);

                tela.Status("Instalando a versão " + o.Versao + "...");
                foreach (string rel in arquivos)
                {
                    string destino = Path.Combine(o.Pasta, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(destino));
                    CopiarComRetentativa(Path.Combine(pastaNovo, rel), destino);
                }

                Log(arquivos.Count + " arquivo(s) instalado(s).");
            }
            catch (Exception ex)
            {
                Log("ERRO ao instalar: " + ex.Message);
                // Arquivo preso (antivirus, outra maquina usando a pasta pela rede...) e problema
                // do ambiente, nao da versao: desfaz mas NAO marca a versao como "com falha",
                // para tentar de novo na proxima abertura.
                return Desfazer(lista, "Erro ao copiar os arquivos: " + ex.Message, false);
            }

            // 6. Abrir e esperar confirmacao ------------------------------------------
            tela.Status("Abrindo o Nascomercio " + o.Versao + "...");
            string marca = Path.Combine(pastaAtualizacao, "ok_" + o.Versao + ".txt");
            ApagarArquivoSemErro(marca);

            Process novo;
            try
            {
                novo = AbrirSistema(ArgumentoAtualizado + " " + o.Versao);
            }
            catch (Exception ex)
            {
                return Desfazer(lista, "Não foi possível abrir a nova versão: " + ex.Message, true);
            }

            // Espera a confirmacao. Depois de SegundosConfirmacao a janela do atualizador
            // some (pode ser so uma mensagem esperando clique, ou scripts do banco demorados)
            // mas continua vigiando por ate MinutosVigia: se o sistema novo fechar sem nunca
            // ter confirmado (ex.: travou na abertura e o usuario fechou o erro), desfaz.
            DateTime inicio = DateTime.Now;
            bool oculto = false;
            while (true)
            {
                if (File.Exists(marca))
                {
                    Log("Nova versao abriu e confirmou. Atualizacao concluida.");
                    Limpar();
                    return 0;
                }

                if (novo != null && novo.HasExited)
                {
                    // Pode ter confirmado no ultimo instante
                    if (File.Exists(marca))
                    {
                        continue;
                    }

                    Log("A nova versao fechou sem confirmar (codigo " + SafeExitCode(novo) + ").");
                    return Desfazer(lista, "A nova versão fechou logo ao abrir.", true);
                }

                double segundos = (DateTime.Now - inicio).TotalSeconds;
                if (!oculto && segundos > o.SegundosConfirmacao)
                {
                    Log("Sem confirmacao em " + o.SegundosConfirmacao + "s; sistema aberto. Continua vigiando em segundo plano.");
                    tela.Ocultar();
                    oculto = true;
                }

                if (segundos > MinutosVigia * 60)
                {
                    Log("Sistema continua aberto depois de " + MinutosVigia + " min sem confirmar: considerado concluido.");
                    Limpar();
                    return 0;
                }

                Thread.Sleep(500);
            }
        }

        // ------------------------------------------------------------------ etapas

        private bool EsperarSistemaFechar()
        {
            while (true)
            {
                if (o.Pid > 0)
                {
                    try
                    {
                        using (Process p = Process.GetProcessById(o.Pid))
                        {
                            if (!p.WaitForExit(60000))
                            {
                                // pede para fechar com educacao (como clicar no X)
                                p.CloseMainWindow();
                                p.WaitForExit(30000);
                            }
                        }
                    }
                    catch (ArgumentException)
                    {
                        // ja fechou
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }

                List<Process> abertos = InstanciasAbertas();
                if (abertos.Count == 0)
                {
                    Thread.Sleep(500); // folga para o Windows soltar os arquivos
                    return true;
                }

                foreach (Process p in abertos)
                {
                    p.Dispose();
                }

                if (!tela.TentarNovamente(
                        "Ainda existe(m) " + abertos.Count + " janela(s) do Nascomercio aberta(s) neste computador." + Environment.NewLine +
                        "Feche todas e clique em Tentar novamente." + Environment.NewLine + Environment.NewLine +
                        "Cancelar = atualizar outra hora."))
                {
                    return false;
                }

                o.Pid = 0;
            }
        }

        private List<Process> InstanciasAbertas()
        {
            var lista = new List<Process>();
            string nome = Path.GetFileNameWithoutExtension(o.Exe);
            string exeCompleto = Path.GetFullPath(Path.Combine(o.Pasta, o.Exe));
            int meuPid = Process.GetCurrentProcess().Id;

            foreach (Process p in Process.GetProcessesByName(nome))
            {
                if (p.Id == meuPid)
                {
                    p.Dispose();
                    continue;
                }

                bool mesmaPasta = true; // na duvida, considera que e desta instalacao
                try
                {
                    mesmaPasta = string.Equals(Path.GetFullPath(p.MainModule.FileName), exeCompleto, StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                }

                if (mesmaPasta && !p.HasExited)
                {
                    lista.Add(p);
                }
                else
                {
                    p.Dispose();
                }
            }

            return lista;
        }

        private List<string> Extrair()
        {
            ApagarSemErro(pastaNovo);
            Directory.CreateDirectory(pastaNovo);
            string raiz = Path.GetFullPath(pastaNovo).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;

            var arquivos = new List<string>();
            int ignorados = 0;
            bool temExe = false;

            using (ZipArchive zip = ZipFile.OpenRead(o.Pacote))
            {
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name))
                    {
                        continue; // pasta
                    }

                    string rel = e.FullName.Replace('/', '\\');
                    if (!Protecao.CaminhoSeguro(rel))
                    {
                        throw new InvalidDataException("Caminho inválido dentro do pacote: " + e.FullName);
                    }

                    string relLocal = rel.Replace('\\', Path.DirectorySeparatorChar);
                    string destino = Path.GetFullPath(Path.Combine(pastaNovo, relLocal));
                    if (!destino.StartsWith(raiz, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException("Caminho inválido dentro do pacote: " + e.FullName);
                    }

                    if (Protecao.EhProtegido(rel))
                    {
                        ignorados++;
                        Log("Pulado (arquivo do cliente): " + rel);
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destino));
                    e.ExtractToFile(destino, true);
                    arquivos.Add(relLocal);

                    if (string.Equals(rel, o.Exe, StringComparison.OrdinalIgnoreCase))
                    {
                        temExe = true;
                    }
                }
            }

            if (!temExe)
            {
                throw new InvalidDataException("O pacote não contém o " + o.Exe + ".");
            }

            Log("Pacote extraido: " + arquivos.Count + " arquivo(s), " + ignorados + " protegido(s) ignorado(s).");
            return arquivos;
        }

        private void FazerBackup(List<string> arquivos, List<string> lista)
        {
            ApagarSemErro(pastaBackup);
            Directory.CreateDirectory(pastaBackup);

            foreach (string rel in arquivos)
            {
                string atual = Path.Combine(o.Pasta, rel);
                if (File.Exists(atual))
                {
                    string copia = Path.Combine(pastaBackup, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(copia));
                    File.Copy(atual, copia, true);
                    lista.Add("S|" + rel);
                }
                else
                {
                    lista.Add("N|" + rel);
                }
            }

            File.WriteAllLines(Path.Combine(pastaBackup, ArquivoLista), lista.ToArray(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(pastaBackup, "_versao.txt"), (o.VersaoAnterior ?? "") + Environment.NewLine, new UTF8Encoding(false));
            Log("Copia de seguranca: " + lista.Count + " arquivo(s) em " + PastaBackup + ".");
        }

        private int Desfazer(List<string> lista, string motivo, bool registrarFalha)
        {
            tela.Status("Voltando para a versão anterior...");
            Log("Desfazendo a atualizacao: " + motivo);

            // A nova versao pode ter ficado aberta (ex.: travou): fecha antes de restaurar
            foreach (Process p in InstanciasAbertas())
            {
                try
                {
                    p.Kill();
                    p.WaitForExit(10000);
                }
                catch
                {
                }

                p.Dispose();
            }

            var falhas = new List<string>();
            for (int i = lista.Count - 1; i >= 0; i--)
            {
                string tipo = lista[i].Substring(0, 1);
                string rel = lista[i].Substring(2);
                string destino = Path.Combine(o.Pasta, rel);
                try
                {
                    if (tipo == "S")
                    {
                        CopiarComRetentativa(Path.Combine(pastaBackup, rel), destino);
                    }
                    else if (File.Exists(destino))
                    {
                        File.Delete(destino);
                    }
                }
                catch (Exception ex)
                {
                    falhas.Add(rel + ": " + ex.Message);
                }
            }

            if (registrarFalha)
            {
                RegistrarFalha(motivo);
            }

            ApagarSemErro(pastaNovo);

            if (falhas.Count > 0)
            {
                Log("ATENCAO: " + falhas.Count + " arquivo(s) nao voltaram: " + string.Join(" | ", falhas.ToArray()));
                tela.Aviso(
                    "A atualização para a versão " + o.Versao + " falhou e NÃO foi possível voltar todos os arquivos." + Environment.NewLine +
                    "Os arquivos da versão anterior estão em:" + Environment.NewLine + pastaBackup + Environment.NewLine + Environment.NewLine +
                    "Entre em contato com o suporte da Nascom.", true);
            }
            else
            {
                Log("Versao anterior restaurada.");
                tela.Aviso(
                    "A atualização para a versão " + o.Versao + " não deu certo e o sistema voltou para a versão anterior." + Environment.NewLine +
                    "Motivo: " + motivo + Environment.NewLine + Environment.NewLine +
                    (registrarFalha
                        ? "O Nascomercio vai abrir normalmente. Avise o suporte da Nascom."
                        : "O Nascomercio vai abrir normalmente e tenta atualizar de novo na próxima vez que for aberto."), true);
            }

            try
            {
                AbrirSistema(ArgumentoPular);
            }
            catch (Exception ex)
            {
                Log("Nao foi possivel abrir a versao anterior: " + ex.Message);
            }

            return 2;
        }

        private void RegistrarFalha(string motivo)
        {
            try
            {
                Directory.CreateDirectory(pastaAtualizacao);
                File.AppendAllText(Path.Combine(pastaAtualizacao, ArquivoVersoesComFalha),
                    o.Versao + ";" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ";" + motivo.Replace(Environment.NewLine, " ") + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        private void Limpar()
        {
            ApagarSemErro(pastaNovo);
            ApagarArquivoSemErro(o.Pacote);
        }

        private Process AbrirSistema(string argumentos)
        {
            var psi = new ProcessStartInfo(Path.Combine(o.Pasta, o.Exe), argumentos);
            psi.WorkingDirectory = o.Pasta;
            psi.UseShellExecute = false;
            return Process.Start(psi);
        }

        // ------------------------------------------------------------------ apoio

        private static void CopiarComRetentativa(string origem, string destino)
        {
            for (int tentativa = 1; ; tentativa++)
            {
                try
                {
                    if (File.Exists(destino))
                    {
                        File.SetAttributes(destino, FileAttributes.Normal);
                    }

                    File.Copy(origem, destino, true);
                    return;
                }
                catch (IOException)
                {
                    if (tentativa >= 10)
                    {
                        throw;
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    if (tentativa >= 10)
                    {
                        throw;
                    }
                }

                Thread.Sleep(1000); // antivirus / Windows ainda segurando o arquivo
            }
        }

        private static string Sha256(string arquivo)
        {
            using (FileStream fs = File.OpenRead(arquivo))
            using (SHA256 sha = SHA256.Create())
            {
                return Assinatura.Hex(sha.ComputeHash(fs));
            }
        }

        private static int SafeExitCode(Process p)
        {
            try
            {
                return p.ExitCode;
            }
            catch
            {
                return -1;
            }
        }

        private static void ApagarSemErro(string pasta)
        {
            try
            {
                if (Directory.Exists(pasta))
                {
                    Directory.Delete(pasta, true);
                }
            }
            catch
            {
            }
        }

        private static void ApagarArquivoSemErro(string arquivo)
        {
            try
            {
                if (File.Exists(arquivo))
                {
                    File.Delete(arquivo);
                }
            }
            catch
            {
            }
        }

        private void Log(string msg)
        {
            LogAtualizacao.Gravar(o.Pasta, "[NasAtualizador] " + msg);
        }
    }
}

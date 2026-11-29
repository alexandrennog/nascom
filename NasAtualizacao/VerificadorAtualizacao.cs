using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace NasAtualizacao
{
    /// <summary>
    /// Atualizacao automatica do Nascomercio -- lado do sistema (roda na abertura,
    /// antes da tela de login; chamado pelo ApplicationEvents.vb).
    ///
    /// 1. Baixa &lt;UrlBase&gt;/&lt;canal&gt;/versao.xml (S3, HTTPS).
    /// 2. Confere a ASSINATURA com a chave publica embutida (ChavePublica.cs).
    /// 3. Se a versao publicada for maior que a deste nascomercio.exe, pergunta
    ///    (ou avisa, se for obrigatoria), baixa o .zip e confere tamanho + SHA-256.
    /// 4. Copia o NasAtualizador.exe para a pasta temporaria, inicia ele e o sistema
    ///    fecha. O NasAtualizador espera o sistema fechar, faz copia de seguranca,
    ///    troca os arquivos, abre o sistema novo e, se ele nao abrir, desfaz tudo.
    ///
    /// Qualquer problema (sem internet, S3 fora, arquivo ainda nao publicado...)
    /// so vai para o log: o sistema abre normalmente. Nunca lanca excecao.
    /// </summary>
    public static class VerificadorAtualizacao
    {
        /// <summary>
        /// Endereco padrao (bucket S3 da Nascom). Pode ser trocado pela chave
        /// AtualizacaoUrlBase do app.config; "DESATIVADO" desliga a atualizacao.
        /// </summary>
        public const string UrlBasePadrao = "https://nascom-atualizacoes.s3.amazonaws.com/nascomercio";

        public const string CanalPadrao = "producao";
        public const string ArgumentoAtualizado = "--atualizado";
        public const string ArgumentoPular = "--pular-atualizacao";
        public const string NomeAtualizador = "NasAtualizador.exe";
        public const string ArquivoVersoesComFalha = "versoes_com_falha.txt";

        private const int TimeoutManifestoMs = 8000;
        private const int TimeoutPacoteMs = 60000;

        /// <summary>
        /// Chamar no evento Startup do sistema. Retorna True quando o atualizador foi
        /// iniciado e o sistema deve FECHAR (e.Cancel = True).
        /// </summary>
        public static bool VerificarNaAbertura(string[] argumentos, string urlBaseConfig, string canalConfig)
        {
            string pasta = LogAtualizacao.PastaSistema;
            try
            {
                Version versaoAtual = VersaoDoSistema();
                LimparTemporarios();

                string versaoAtualizada = ValorDoArgumento(argumentos, ArgumentoAtualizado);
                if (versaoAtualizada != null)
                {
                    // Aberto pelo NasAtualizador logo depois de trocar os arquivos:
                    // avisa a ele (arquivo ok_<versao>.txt) que o sistema novo abriu.
                    MarcarAberturaOk(pasta, versaoAtual.ToString());
                    LogAtualizacao.Gravar(pasta, "Sistema aberto na versao " + versaoAtual + " depois da atualizacao.");
                    return false;
                }

                if (ValorDoArgumento(argumentos, ArgumentoPular) != null)
                {
                    // Aberto pelo NasAtualizador depois de cancelar/desfazer: nao pergunta de novo agora.
                    return false;
                }

                string urlBase = (urlBaseConfig ?? "").Trim();
                if (urlBase.Length == 0)
                {
                    urlBase = UrlBasePadrao;
                }

                if (urlBase.Equals("DESATIVADO", StringComparison.OrdinalIgnoreCase) ||
                    urlBase.Equals("NAO", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (!urlBase.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    LogAtualizacao.Gravar(pasta, "AtualizacaoUrlBase precisa comecar com https:// -- atualizacao ignorada.");
                    return false;
                }

                string canal = (canalConfig ?? "").Trim().ToLowerInvariant();
                if (canal.Length == 0)
                {
                    canal = CanalPadrao;
                }

                if (!Regex.IsMatch(canal, "^[a-z0-9_-]{1,30}$"))
                {
                    LogAtualizacao.Gravar(pasta, "AtualizacaoCanal invalido: '" + canal + "' -- atualizacao ignorada.");
                    return false;
                }

                if (string.IsNullOrWhiteSpace(ChavePublica.Xml))
                {
                    // Sem chave publica nao da para conferir nada: desligado.
                    return false;
                }

                return Verificar(pasta, urlBase.TrimEnd('/') + "/" + canal + "/", canal, versaoAtual);
            }
            catch (Exception ex)
            {
                LogAtualizacao.Gravar(pasta, "Erro inesperado na verificacao de atualizacao: " + ex);
                return false;
            }
        }

        /// <summary>
        /// Consulta o versao.xml do canal e diz se existe versao nova VALIDA (assinatura
        /// conferida, canal certo, maior que a atual, nao falhou antes neste computador).
        /// Nao mostra nada na tela. Retorna null quando nao ha o que instalar.
        /// </summary>
        public static Manifesto ConsultarNovaVersao(string pasta, string urlCanal, string canal, Version versaoAtual, string chavePublicaXml)
        {
            HabilitarTls12();

            string xml;
            try
            {
                xml = BaixarTexto(urlCanal + "versao.xml");
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp != null && (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Forbidden))
                {
                    LogAtualizacao.Gravar(pasta, "Nenhuma versao publicada no canal '" + canal + "' (" + (int)resp.StatusCode + ").");
                }
                else
                {
                    LogAtualizacao.Gravar(pasta, "Sem acesso ao servidor de atualizacao: " + ex.Message);
                }

                return null;
            }

            Manifesto m;
            try
            {
                m = Manifesto.DeXml(xml);
                m.ValidarCampos();
            }
            catch (Exception ex)
            {
                LogAtualizacao.Gravar(pasta, "versao.xml invalido: " + ex.Message);
                return null;
            }

            if (!Assinatura.Verificar(m.BytesAssinados(), m.Assinatura, chavePublicaXml))
            {
                LogAtualizacao.Gravar(pasta, "ATENCAO: assinatura do versao.xml NAO confere -- atualizacao recusada.");
                return null;
            }

            if (!string.Equals(m.Canal, canal, StringComparison.OrdinalIgnoreCase))
            {
                LogAtualizacao.Gravar(pasta, "versao.xml e do canal '" + m.Canal + "', esperado '" + canal + "' -- recusado.");
                return null;
            }

            Version nova = m.VersaoComoVersion();
            if (nova <= versaoAtual)
            {
                return null; // ja esta atualizado (nunca "volta" versao)
            }

            if (VersaoJaFalhou(pasta, m.Versao))
            {
                LogAtualizacao.Gravar(pasta, "Versao " + m.Versao + " ja falhou neste computador (desfeita automaticamente) -- nao tenta de novo. " +
                                             "Para tentar outra vez apague a linha em atualizacao\\" + ArquivoVersoesComFalha + ".");
                return null;
            }

            return m;
        }

        private static bool Verificar(string pasta, string urlCanal, string canal, Version versaoAtual)
        {
            // 1. versao.xml ----------------------------------------------------------
            Manifesto m = ConsultarNovaVersao(pasta, urlCanal, canal, versaoAtual, ChavePublica.Xml);
            if (m == null)
            {
                return false;
            }

            bool obrigatoria = m.ObrigatoriaPara(versaoAtual);
            LogAtualizacao.Gravar(pasta, "Nova versao disponivel: " + m.Versao + " (atual " + versaoAtual + ", obrigatoria=" + (obrigatoria ? "S" : "N") + ").");

            // 2. Pode gravar na pasta do sistema? ------------------------------------
            if (!PastaGravavel(pasta))
            {
                LogAtualizacao.Gravar(pasta, "Pasta do sistema sem permissao de gravacao: " + pasta);
                if (!PrimeiraVezHoje("aviso_permissao.txt"))
                {
                    return false; // ja avisou hoje neste computador
                }

                MessageBox.Show(
                    "Existe uma nova versão do Nascomercio (" + m.Versao + "), mas este computador não tem permissão para " +
                    "gravar na pasta do sistema:" + Environment.NewLine + pasta + Environment.NewLine + Environment.NewLine +
                    "Peça ao suporte para liberar a pasta (ou abra o sistema uma vez como administrador).",
                    "Atualização do Nascomercio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            string atualizador = Path.Combine(pasta, NomeAtualizador);
            if (!File.Exists(atualizador))
            {
                LogAtualizacao.Gravar(pasta, NomeAtualizador + " nao encontrado na pasta do sistema -- atualizacao ignorada.");
                return false;
            }

            // 3. Pergunta / avisa ----------------------------------------------------
            if (!Confirmar(m, versaoAtual, obrigatoria))
            {
                LogAtualizacao.Gravar(pasta, "Usuario escolheu atualizar depois.");
                return false;
            }

            // 4. Baixa e confere o pacote --------------------------------------------
            string temp = PastaTemporaria();
            string pacote = Path.Combine(temp, m.Arquivo);
            string erro = BaixarPacote(urlCanal + Uri.EscapeDataString(m.Arquivo), pacote, m);
            if (erro != null)
            {
                LogAtualizacao.Gravar(pasta, "Falha ao baixar a versao " + m.Versao + ": " + erro);
                MessageBox.Show(
                    "Não foi possível baixar a nova versão do Nascomercio." + Environment.NewLine + erro + Environment.NewLine + Environment.NewLine +
                    "O sistema vai abrir na versão atual e tentar de novo na próxima vez.",
                    "Atualização do Nascomercio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            // 5. Inicia o atualizador (copiado para fora da pasta do sistema, para poder
            //    trocar inclusive o proprio NasAtualizador.exe) ----------------------
            string atualizadorTemp = Path.Combine(temp, NomeAtualizador);
            File.Copy(atualizador, atualizadorTemp, true);

            var args = new StringBuilder();
            args.Append("--pid ").Append(Process.GetCurrentProcess().Id);
            args.Append(" --pasta ").Append(Aspas(pasta));
            args.Append(" --exe ").Append(Aspas(Path.GetFileName(Application.ExecutablePath)));
            args.Append(" --pacote ").Append(Aspas(pacote));
            args.Append(" --sha256 ").Append(m.Sha256);
            args.Append(" --versao ").Append(m.Versao);
            args.Append(" --versao-anterior ").Append(versaoAtual);

            var psi = new ProcessStartInfo(atualizadorTemp, args.ToString());
            psi.UseShellExecute = false;
            psi.WorkingDirectory = temp; // nunca a pasta do sistema (ficaria presa)

            LogAtualizacao.Gravar(pasta, "Iniciando o atualizador para a versao " + m.Versao + ".");
            Process.Start(psi);
            return true;
        }

        // ------------------------------------------------------------------ telas

        private static bool Confirmar(Manifesto m, Version atual, bool obrigatoria)
        {
            var texto = new StringBuilder();
            texto.AppendLine("Existe uma nova versão do Nascomercio.");
            texto.AppendLine();
            texto.AppendLine("Versão instalada:  " + atual);
            texto.AppendLine("Nova versão:          " + m.Versao);

            if (!string.IsNullOrWhiteSpace(m.Notas))
            {
                texto.AppendLine();
                texto.AppendLine("O que mudou:");
                string notas = m.Notas.Trim();
                texto.AppendLine(notas.Length > 800 ? notas.Substring(0, 800) + "..." : notas);
            }

            texto.AppendLine();
            if (obrigatoria)
            {
                texto.AppendLine("Esta atualização é OBRIGATÓRIA e será instalada agora.");
                texto.AppendLine("O sistema vai fechar e abrir sozinho em seguida (leva poucos minutos).");
                MessageBox.Show(texto.ToString(), "Atualização do Nascomercio", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return true;
            }

            texto.AppendLine("Atualizar agora? O sistema vai fechar e abrir sozinho em seguida (leva poucos minutos).");
            texto.AppendLine("Se escolher Não, o sistema abre normalmente e pergunta de novo na próxima vez.");
            return MessageBox.Show(texto.ToString(), "Atualização do Nascomercio", MessageBoxButtons.YesNo,
                                   MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) == DialogResult.Yes;
        }

        /// <summary>Baixa o pacote com uma janela de progresso. Retorna null se deu certo, ou a mensagem de erro.</summary>
        private static string BaixarPacote(string url, string destino, Manifesto m)
        {
            string parcial = destino + ".parcial";
            try
            {
                if (File.Exists(destino) && new FileInfo(destino).Length == m.Tamanho &&
                    Assinatura.HashIgual(Assinatura.Sha256Arquivo(destino), m.Sha256))
                {
                    return null; // ja baixado antes (ex.: tentou e o usuario cancelou)
                }

                if (File.Exists(parcial))
                {
                    File.Delete(parcial);
                }

                using (var tela = new TelaDownload(url, parcial, m))
                {
                    tela.ShowDialog();
                    if (tela.Erro != null)
                    {
                        return tela.Erro;
                    }
                }

                var info = new FileInfo(parcial);
                if (!info.Exists || info.Length != m.Tamanho)
                {
                    return "Arquivo baixado com tamanho diferente do esperado.";
                }

                if (!Assinatura.HashIgual(Assinatura.Sha256Arquivo(parcial), m.Sha256))
                {
                    return "Arquivo baixado está corrompido (SHA-256 não confere).";
                }

                if (File.Exists(destino))
                {
                    File.Delete(destino);
                }

                File.Move(parcial, destino);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                try
                {
                    if (File.Exists(parcial))
                    {
                        File.Delete(parcial);
                    }
                }
                catch
                {
                }
            }
        }

        private sealed class TelaDownload : Form
        {
            private readonly string url;
            private readonly string destino;
            private readonly ProgressBar barra = new ProgressBar();
            private readonly Label rotulo = new Label();
            private readonly Button cancelar = new Button();
            private readonly Timer vigia = new Timer();
            private WebClient cliente;
            private DateTime ultimoProgresso = DateTime.Now;
            private bool parado;

            public string Erro { get; private set; }

            public TelaDownload(string url, string destino, Manifesto m)
            {
                this.url = url;
                this.destino = destino;

                Text = "Atualização do Nascomercio";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                ControlBox = false;
                MinimizeBox = false;
                MaximizeBox = false;
                ShowInTaskbar = true;
                TopMost = true;
                ClientSize = new Size(420, 110);

                rotulo.Text = "Baixando a versão " + m.Versao + " (" + (m.Tamanho / 1024.0 / 1024.0).ToString("0.0") + " MB)...";
                rotulo.SetBounds(12, 12, 396, 20);
                barra.SetBounds(12, 40, 396, 24);
                barra.Minimum = 0;
                barra.Maximum = 100;

                // Cancelar = abre o sistema na versao atual (pergunta de novo na proxima vez)
                cancelar.Text = "Cancelar";
                cancelar.SetBounds(318, 74, 90, 26);
                cancelar.Click += (s, e) => Parar("Download cancelado pelo usuário.");

                // Internet caiu no meio: sem progresso por 60s, desiste
                vigia.Interval = 5000;
                vigia.Tick += (s, e) =>
                {
                    if ((DateTime.Now - ultimoProgresso).TotalMilliseconds > TimeoutPacoteMs)
                    {
                        Parar("A conexão parou de responder durante o download.");
                    }
                };

                Controls.Add(rotulo);
                Controls.Add(barra);
                Controls.Add(cancelar);
                CancelButton = cancelar;
            }

            private void Parar(string motivo)
            {
                if (parado)
                {
                    return;
                }

                parado = true;
                Erro = motivo;
                vigia.Stop();
                if (cliente != null)
                {
                    cliente.CancelAsync(); // DownloadFileCompleted fecha a tela
                }
                else
                {
                    Close();
                }
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                cliente = new ClienteComTimeout(TimeoutPacoteMs);
                cliente.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                cliente.DownloadProgressChanged += (s, a) =>
                {
                    ultimoProgresso = DateTime.Now;
                    barra.Value = Math.Max(0, Math.Min(100, a.ProgressPercentage));
                };
                cliente.DownloadFileCompleted += Concluido;
                ultimoProgresso = DateTime.Now;
                vigia.Start();
                cliente.DownloadFileAsync(new Uri(url), destino);
            }

            private void Concluido(object sender, AsyncCompletedEventArgs e)
            {
                vigia.Stop();
                if (Erro == null)
                {
                    if (e.Error != null)
                    {
                        Erro = e.Error.Message;
                    }
                    else if (e.Cancelled)
                    {
                        Erro = "Download cancelado.";
                    }
                }

                Close();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    vigia.Dispose();
                    if (cliente != null)
                    {
                        cliente.Dispose();
                    }
                }

                base.Dispose(disposing);
            }
        }

        private sealed class ClienteComTimeout : WebClient
        {
            private readonly int timeout;

            public ClienteComTimeout(int timeoutMs)
            {
                timeout = timeoutMs;
            }

            protected override WebRequest GetWebRequest(Uri address)
            {
                WebRequest r = base.GetWebRequest(address);
                if (r != null)
                {
                    r.Timeout = timeout;
                    r.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                    var http = r as HttpWebRequest;
                    if (http != null)
                    {
                        http.ReadWriteTimeout = timeout;
                    }
                }

                return r;
            }
        }

        // ------------------------------------------------------------------ apoio

        private static string BaixarTexto(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = TimeoutManifestoMs;
            req.ReadWriteTimeout = TimeoutManifestoMs;
            req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            req.Headers[HttpRequestHeader.CacheControl] = "no-cache";
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (var sr = new StreamReader(s, Encoding.UTF8))
            {
                char[] buffer = new char[64 * 1024];
                int lidos = sr.ReadBlock(buffer, 0, buffer.Length); // versao.xml e pequeno; limita a 64 KB
                return new string(buffer, 0, lidos);
            }
        }

        public static void HabilitarTls12()
        {
            try
            {
                // O S3 so aceita TLS 1.2+. Em Windows 7 / .NET antigo isso nao vem ligado.
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch
            {
            }
        }

        public static Version VersaoDoSistema()
        {
            Assembly asm = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            return asm.GetName().Version;
        }

        private static string ValorDoArgumento(string[] argumentos, string nome)
        {
            if (argumentos == null)
            {
                return null;
            }

            for (int i = 0; i < argumentos.Length; i++)
            {
                if (string.Equals(argumentos[i], nome, StringComparison.OrdinalIgnoreCase))
                {
                    return i + 1 < argumentos.Length ? argumentos[i + 1] : "";
                }
            }

            return null;
        }

        private static void MarcarAberturaOk(string pasta, string versao)
        {
            // Espera o sistema chegar no "loop" de mensagens (a tela principal ja foi
            // criada sem erro) para so entao dizer ao atualizador que deu certo.
            EventHandler aoFicarOcioso = null;
            aoFicarOcioso = (s, e) =>
            {
                Application.Idle -= aoFicarOcioso;
                try
                {
                    string dir = LogAtualizacao.PastaAtualizacao(pasta);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "ok_" + versao + ".txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                }
                catch
                {
                }
            };
            Application.Idle += aoFicarOcioso;
        }

        private static bool VersaoJaFalhou(string pasta, string versao)
        {
            try
            {
                string arq = Path.Combine(LogAtualizacao.PastaAtualizacao(pasta), ArquivoVersoesComFalha);
                if (!File.Exists(arq))
                {
                    return false;
                }

                foreach (string linha in File.ReadAllLines(arq))
                {
                    string v = linha.Split(';')[0].Trim().TrimStart('\uFEFF');
                    if (v == versao)
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private static bool PastaGravavel(string pasta)
        {
            try
            {
                string teste = Path.Combine(pasta, "_teste_gravacao_" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(teste, "ok");
                File.Delete(teste);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// True so na primeira chamada do dia (marca na pasta temporaria do usuario,
        /// porque a pasta do sistema pode nao ser gravavel).
        /// </summary>
        private static bool PrimeiraVezHoje(string nomeMarca)
        {
            try
            {
                string marca = Path.Combine(PastaTemporaria(), nomeMarca);
                string hoje = DateTime.Today.ToString("yyyy-MM-dd");
                if (File.Exists(marca) && File.ReadAllText(marca).Trim() == hoje)
                {
                    return false;
                }

                File.WriteAllText(marca, hoje);
            }
            catch
            {
            }

            return true;
        }

        private static string PastaTemporaria()
        {
            string dir = Path.Combine(Path.GetTempPath(), "nascomercio_atualizacao");
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>Apaga sobras de atualizacoes antigas (mais de 2 dias) na pasta temporaria.</summary>
        private static void LimparTemporarios()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "nascomercio_atualizacao");
                if (!Directory.Exists(dir))
                {
                    return;
                }

                foreach (string arq in Directory.GetFiles(dir))
                {
                    try
                    {
                        if (File.GetLastWriteTime(arq) < DateTime.Now.AddDays(-2))
                        {
                            File.Delete(arq);
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        private static string Aspas(string valor)
        {
            return "\"" + (valor ?? "").TrimEnd('\\') + "\"";
        }
    }
}

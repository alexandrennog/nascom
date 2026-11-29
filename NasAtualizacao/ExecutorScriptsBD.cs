using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using MySql.Data.MySqlClient;

namespace NasAtualizacao
{
    /// <summary>
    /// Roda sozinho, na abertura do sistema, os scripts .sql que vieram embutidos
    /// nesta versao (pasta scripts\new script, ver NasAtualizacao.csproj) e que ainda
    /// nao rodaram no banco desta loja. Assim, quando uma versao nova chega pela
    /// atualizacao automatica, o banco e ajustado junto -- ninguem precisa abrir o
    /// Workbench em cada loja.
    ///
    ///  - Controle na tabela atualizacao_scripts (1 linha por script).
    ///  - Varios computadores abrindo ao mesmo tempo: GET_LOCK garante que so 1 roda;
    ///    os outros seguem a abertura normal.
    ///  - Ordem pelo numero do nome ("43 - ...", "44 - ..."). Se um falhar, para ali
    ///    (os seguintes podem depender dele) e tenta de novo na proxima abertura.
    ///  - Falha NUNCA impede o sistema de abrir: so avisa (1 vez por dia por computador).
    ///  - Os scripts sao feitos para poder rodar mais de uma vez (lojas onde ja foram
    ///    rodados a mao pelo Workbench nao tem problema).
    /// </summary>
    public static class ExecutorScriptsBD
    {
        public const string PrefixoRecurso = "ScriptsBD.";
        private const string NomeTrava = "nascomercio_atualizacao_scripts";
        private const int SegundosEsperaTrava = 5;
        private const int TimeoutComandoSegundos = 900;

        public sealed class Resultado
        {
            public int Executados { get; set; }
            public int JaExecutados { get; set; }
            public bool OutroComputadorExecutando { get; set; }
            public string ScriptComErro { get; set; }
            public string Erro { get; set; }

            public bool Sucesso
            {
                get { return string.IsNullOrEmpty(Erro); }
            }
        }

        /// <summary>
        /// Versao para chamar na abertura do sistema: roda e, se der erro, avisa
        /// (no maximo 1 vez por dia neste computador). Nunca lanca excecao.
        /// </summary>
        public static Resultado ExecutarNaAbertura(string connectionString, string versaoSistema)
        {
            Resultado r;
            Form aviso = null;
            try
            {
                // So aparece se tiver script para rodar (ALTER TABLE em tabela grande pode
                // demorar e, sem nada na tela, o usuario acha que travou e abre de novo).
                r = Executar(connectionString, versaoSistema, nome =>
                {
                    try
                    {
                        if (aviso == null)
                        {
                            aviso = CriarAviso();
                            aviso.Show();
                        }

                        aviso.Controls[0].Text = "Atualizando o banco de dados da loja..." + Environment.NewLine +
                                                 nome + Environment.NewLine + Environment.NewLine +
                                                 "Aguarde, isso pode levar alguns minutos. Não feche o sistema.";
                        aviso.Refresh();
                    }
                    catch
                    {
                        // aviso e so informativo
                    }
                });
            }
            catch (Exception ex)
            {
                r = new Resultado { Erro = ex.Message };
            }
            finally
            {
                if (aviso != null)
                {
                    try
                    {
                        aviso.Close();
                        aviso.Dispose();
                    }
                    catch
                    {
                    }
                }
            }

            if (!r.Sucesso)
            {
                LogAtualizacao.Gravar("Scripts do banco: ERRO em '" + (r.ScriptComErro ?? "-") + "': " + r.Erro);
                AvisarErroUmaVezPorDia(r);
            }
            else if (r.Executados > 0)
            {
                LogAtualizacao.Gravar("Scripts do banco: " + r.Executados + " executado(s) com sucesso.");
            }

            return r;
        }

        public static Resultado Executar(string connectionString, string versaoSistema)
        {
            return Executar(connectionString, versaoSistema, null);
        }

        /// <param name="aoIniciarScript">Chamado antes de cada script que vai rodar (para mostrar na tela).</param>
        public static Resultado Executar(string connectionString, string versaoSistema, Action<string> aoIniciarScript)
        {
            var resultado = new Resultado();
            List<KeyValuePair<string, string>> scripts = ScriptsEmbutidos();
            if (scripts.Count == 0)
            {
                return resultado;
            }

            string conexao = PrepararConexao(connectionString);

            using (var trava = new MySqlConnection(conexao))
            {
                trava.Open();

                object obtida = Escalar(trava, "SELECT GET_LOCK('" + NomeTrava + "', " + SegundosEsperaTrava + ")");
                if (obtida == null || obtida == DBNull.Value || Convert.ToInt32(obtida) != 1)
                {
                    resultado.OutroComputadorExecutando = true;
                    LogAtualizacao.Gravar("Scripts do banco: outro computador esta executando; pulando nesta abertura.");
                    return resultado;
                }

                try
                {
                    CriarTabelaControle(trava);
                    HashSet<string> feitos = ScriptsJaExecutados(trava);

                    foreach (KeyValuePair<string, string> script in scripts)
                    {
                        if (feitos.Contains(script.Key))
                        {
                            resultado.JaExecutados++;
                            continue;
                        }

                        string hash = Sha256Texto(script.Value);
                        try
                        {
                            LogAtualizacao.Gravar("Scripts do banco: executando '" + script.Key + "'...");
                            if (aoIniciarScript != null)
                            {
                                aoIniciarScript(script.Key);
                            }

                            ExecutarScript(conexao, script.Value);
                            Registrar(trava, script.Key, hash, versaoSistema, true, null);
                            resultado.Executados++;
                        }
                        catch (Exception ex)
                        {
                            resultado.ScriptComErro = script.Key;
                            resultado.Erro = ex.Message;
                            try
                            {
                                Registrar(trava, script.Key, hash, versaoSistema, false, ex.Message);
                            }
                            catch
                            {
                                // o erro original e o que importa
                            }

                            break; // os proximos podem depender deste
                        }
                    }
                }
                finally
                {
                    try
                    {
                        Escalar(trava, "SELECT RELEASE_LOCK('" + NomeTrava + "')");
                    }
                    catch
                    {
                        // fechando a conexao a trava e liberada de qualquer jeito
                    }
                }
            }

            return resultado;
        }

        /// <summary>
        /// Scripts embutidos nesta DLL, na ordem de execucao. Key = nome do arquivo
        /// (ex. "44 - nfce_historico_emissao.sql"), Value = conteudo.
        /// </summary>
        public static List<KeyValuePair<string, string>> ScriptsEmbutidos()
        {
            Assembly asm = typeof(ExecutorScriptsBD).Assembly;
            var lista = new List<KeyValuePair<string, string>>();

            foreach (string recurso in asm.GetManifestResourceNames())
            {
                if (!recurso.StartsWith(PrefixoRecurso, StringComparison.Ordinal) ||
                    !recurso.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using (Stream s = asm.GetManifestResourceStream(recurso))
                using (var sr = new StreamReader(s, Encoding.UTF8, true))
                {
                    lista.Add(new KeyValuePair<string, string>(recurso.Substring(PrefixoRecurso.Length), sr.ReadToEnd()));
                }
            }

            lista.Sort((a, b) => CompararNomes(a.Key, b.Key));
            return lista;
        }

        /// <summary>Ordena por numero do inicio do nome ("9 - x" antes de "10 - y").</summary>
        public static int CompararNomes(string a, string b)
        {
            long na = NumeroInicial(a);
            long nb = NumeroInicial(b);
            if (na != nb)
            {
                return na.CompareTo(nb);
            }

            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static long NumeroInicial(string nome)
        {
            Match m = Regex.Match(nome ?? "", @"^\s*(\d+)");
            long n;
            return m.Success && long.TryParse(m.Groups[1].Value, out n) ? n : long.MaxValue;
        }

        /// <summary>
        /// Ajusta a connection string do sistema para rodar scripts:
        ///  - Allow User Variables: os scripts usam @variaveis (sem isso o MySql.Data
        ///    acha que sao parametros e da erro);
        ///  - CharSet utf8: os scripts tem acentos (e fazem SET NAMES utf8);
        ///  - Pooling false: sessao nova a cada script.
        /// </summary>
        public static string PrepararConexao(string connectionString)
        {
            var b = new DbConnectionStringBuilder();
            b.ConnectionString = connectionString;
            b["Allow User Variables"] = "true";
            b["CharSet"] = "utf8";
            // Sem pool: cada script precisa de uma sessao limpa (o MySql.Data antigo nao
            // reseta SET/variaveis/tabelas temporarias ao reaproveitar conexao do pool).
            b["Pooling"] = "false";
            return b.ConnectionString;
        }

        private static void ExecutarScript(string conexao, string script)
        {
            List<string> comandos = DivisorScriptSql.Dividir(script);

            // Conexao propria por script: SET SQL_SAFE_UPDATES, SET NAMES, variaveis...
            // de um script nao vazam para o proximo.
            using (var con = new MySqlConnection(conexao))
            {
                con.Open();
                int numero = 0;
                foreach (string comando in comandos)
                {
                    numero++;
                    try
                    {
                        using (var cmd = new MySqlCommand(comando, con))
                        {
                            cmd.CommandTimeout = TimeoutComandoSegundos;
                            using (MySqlDataReader r = cmd.ExecuteReader())
                            {
                                // consome todos os resultados (SELECTs informativos dos scripts)
                                do
                                {
                                    while (r.Read())
                                    {
                                    }
                                }
                                while (r.NextResult());
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        throw new Exception("Comando " + numero + " de " + comandos.Count + ": " + ex.Message +
                                            " | " + Resumo(comando), ex);
                    }
                }
            }
        }

        private static string Resumo(string comando)
        {
            string s = Regex.Replace(comando, @"\s+", " ").Trim();
            return s.Length > 150 ? s.Substring(0, 150) + "..." : s;
        }

        private static void CriarTabelaControle(MySqlConnection con)
        {
            Executar(con,
                "CREATE TABLE IF NOT EXISTS `atualizacao_scripts` (" +
                "  `script`        VARCHAR(150)  NOT NULL," +
                "  `sha256`        CHAR(64)      NULL," +
                "  `sucesso`       CHAR(1)       NOT NULL DEFAULT 'N'," +
                "  `dataExecucao`  DATETIME      NOT NULL," +
                "  `versaoSistema` VARCHAR(20)   NULL," +
                "  `computador`    VARCHAR(60)   NULL," +
                "  `tentativas`    INT(11)       NOT NULL DEFAULT 1," +
                "  `mensagem`      VARCHAR(1000) NULL," +
                "  PRIMARY KEY (`script`)" +
                ") ENGINE=InnoDB DEFAULT CHARSET=utf8");
        }

        private static HashSet<string> ScriptsJaExecutados(MySqlConnection con)
        {
            var feitos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = new MySqlCommand("SELECT script FROM atualizacao_scripts WHERE sucesso = 'S'", con))
            using (MySqlDataReader r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    feitos.Add(r.GetString(0));
                }
            }

            return feitos;
        }

        private static void Registrar(MySqlConnection con, string script, string hash, string versao, bool sucesso, string mensagem)
        {
            if (mensagem != null && mensagem.Length > 1000)
            {
                mensagem = mensagem.Substring(0, 1000);
            }

            // Sem parametros (o MySql.Data antigo do sistema trata marcadores de forma
            // diferente entre versoes); textos escapados do mesmo jeito do SqlTexto.
            string sql =
                "INSERT INTO atualizacao_scripts (script, sha256, sucesso, dataExecucao, versaoSistema, computador, tentativas, mensagem) " +
                "VALUES (" + Texto(script) + ", " + Texto(hash) + ", '" + (sucesso ? "S" : "N") + "', NOW(), " +
                Texto(versao ?? "") + ", " + Texto(Cortar(Environment.MachineName, 60)) + ", 1, " +
                (mensagem == null ? "NULL" : Texto(mensagem)) + ") " +
                "ON DUPLICATE KEY UPDATE sha256 = VALUES(sha256), sucesso = VALUES(sucesso), dataExecucao = NOW(), " +
                "versaoSistema = VALUES(versaoSistema), computador = VALUES(computador), tentativas = tentativas + 1, " +
                "mensagem = VALUES(mensagem)";
            Executar(con, sql);
        }

        /// <summary>Literal de texto SQL: escapa \ e ' (igual ao SqlTexto do sistema).</summary>
        public static string Texto(string valor)
        {
            if (valor == null)
            {
                return "NULL";
            }

            return "'" + valor.Replace("\\", "\\\\").Replace("'", "''") + "'";
        }

        private static string Cortar(string s, int max)
        {
            return s != null && s.Length > max ? s.Substring(0, max) : s;
        }

        private static void Executar(MySqlConnection con, string sql)
        {
            using (var cmd = new MySqlCommand(sql, con))
            {
                cmd.CommandTimeout = TimeoutComandoSegundos;
                cmd.ExecuteNonQuery();
            }
        }

        private static object Escalar(MySqlConnection con, string sql)
        {
            using (var cmd = new MySqlCommand(sql, con))
            {
                cmd.CommandTimeout = SegundosEsperaTrava + 30;
                return cmd.ExecuteScalar();
            }
        }

        private static string Sha256Texto(string texto)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return Assinatura.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(texto ?? "")));
            }
        }

        private static Form CriarAviso()
        {
            var f = new Form();
            f.Text = "Nascomercio";
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterScreen;
            f.ControlBox = false;
            f.ShowInTaskbar = true;
            f.TopMost = true;
            f.ClientSize = new System.Drawing.Size(440, 110);
            var l = new Label();
            l.SetBounds(16, 16, 408, 80);
            f.Controls.Add(l);
            return f;
        }

        private static void AvisarErroUmaVezPorDia(Resultado r)
        {
            try
            {
                // Na pasta temporaria do usuario: a pasta do sistema pode nao ser gravavel
                string pasta = Path.Combine(Path.GetTempPath(), "nascomercio_atualizacao");
                Directory.CreateDirectory(pasta);
                string marca = Path.Combine(pasta, "aviso_scripts.txt");
                string hoje = DateTime.Today.ToString("yyyy-MM-dd");
                if (File.Exists(marca) && File.ReadAllText(marca).Trim() == hoje)
                {
                    return;
                }

                File.WriteAllText(marca, hoje);
            }
            catch
            {
                // se nao conseguir marcar, avisa mesmo assim
            }

            MessageBox.Show(
                "Não foi possível atualizar o banco de dados desta loja." + Environment.NewLine + Environment.NewLine +
                "Script: " + (r.ScriptComErro ?? "-") + Environment.NewLine +
                "Erro: " + r.Erro + Environment.NewLine + Environment.NewLine +
                "O sistema vai abrir normalmente, mas algumas telas novas podem não funcionar. " +
                "Entre em contato com o suporte da Nascom. (Detalhes em atualizacao\\atualizacao.log)",
                "Atualização do banco de dados", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}

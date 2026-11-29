using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace NasAtualizacao
{
    /// <summary>
    /// Quebra um script .sql (do jeito que roda no Workbench / mysql.exe) em comandos
    /// individuais para executar pelo MySql.Data, que nao entende "DELIMITER".
    ///
    ///  - respeita DELIMITER $$ / DELIMITER ; (procedures, functions, triggers);
    ///  - ignora o delimitador dentro de 'textos', "textos", `nomes` e comentarios;
    ///  - remove comentarios de linha (-- e #); mantem /* */ (inclusive /*! ... */);
    ///  - remove "DEFINER=usuario@host" (o usuario do sistema nem sempre e root
    ///    e, sem privilegio SUPER, o MySQL recusa criar procedure com outro DEFINER).
    /// </summary>
    public static class DivisorScriptSql
    {
        private static readonly Regex RegexDelimiter =
            new Regex(@"^[ \t]*DELIMITER[ \t]+(\S+)[ \t]*\r?$", RegexOptions.IgnoreCase | RegexOptions.Multiline);

        private static readonly Regex RegexDefiner =
            new Regex(@"\bDEFINER\s*=\s*(`[^`]*`|'[^']*'|""[^""]*""|[\w.$-]+)\s*@\s*(`[^`]*`|'[^']*'|""[^""]*""|[\w.%$-]+)\s*",
                      RegexOptions.IgnoreCase);

        private static readonly Regex RegexDefinerCurrentUser =
            new Regex(@"\bDEFINER\s*=\s*CURRENT_USER(\s*\(\s*\))?\s*", RegexOptions.IgnoreCase);

        private static readonly Regex RegexComentarioBloco =
            new Regex(@"/\*(?!!).*?\*/", RegexOptions.Singleline);

        public static List<string> Dividir(string script)
        {
            var comandos = new List<string>();
            if (string.IsNullOrEmpty(script))
            {
                return comandos;
            }

            script = script.TrimStart('﻿');
            string delimitador = ";";
            var atual = new StringBuilder();
            int i = 0;
            int n = script.Length;
            bool inicioDeLinha = true;

            while (i < n)
            {
                char c = script[i];

                // DELIMITER so vale no comeco de uma linha, fora de texto/comentario
                if (inicioDeLinha && (c == 'D' || c == 'd' || c == ' ' || c == '\t'))
                {
                    Match m = RegexDelimiter.Match(script, i);
                    if (m.Success && m.Index == i)
                    {
                        Emitir(comandos, atual);
                        delimitador = m.Groups[1].Value;
                        i += m.Length;
                        continue;
                    }
                }

                // Delimitador atual
                if (string.CompareOrdinal(script, i, delimitador, 0, delimitador.Length) == 0)
                {
                    Emitir(comandos, atual);
                    i += delimitador.Length;
                    inicioDeLinha = false;
                    continue;
                }

                // Comentario de linha: "-- " (com espaco/tab/fim de linha depois) ou "#"
                if ((c == '-' && i + 1 < n && script[i + 1] == '-' &&
                     (i + 2 >= n || script[i + 2] == ' ' || script[i + 2] == '\t' || script[i + 2] == '\r' || script[i + 2] == '\n'))
                    || c == '#')
                {
                    while (i < n && script[i] != '\n')
                    {
                        i++;
                    }

                    continue; // o '\n' e tratado na proxima volta
                }

                // Comentario de bloco (mantido no texto)
                if (c == '/' && i + 1 < n && script[i + 1] == '*')
                {
                    int fim = script.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    fim = fim < 0 ? n : fim + 2;
                    atual.Append(script, i, fim - i);
                    i = fim;
                    inicioDeLinha = false;
                    continue;
                }

                // Textos e nomes entre aspas/crases
                if (c == '\'' || c == '"' || c == '`')
                {
                    int fim = FimDoTexto(script, i, c);
                    atual.Append(script, i, fim - i);
                    i = fim;
                    inicioDeLinha = false;
                    continue;
                }

                atual.Append(c);
                if (c == '\n')
                {
                    inicioDeLinha = true;
                }
                else if (c != ' ' && c != '\t' && c != '\r')
                {
                    inicioDeLinha = false;
                }

                i++;
            }

            Emitir(comandos, atual);
            return comandos;
        }

        /// <summary>Posicao logo depois da aspa que fecha o texto iniciado em "inicio".</summary>
        private static int FimDoTexto(string s, int inicio, char aspa)
        {
            int i = inicio + 1;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '\\' && aspa != '`')
                {
                    i += 2;
                    continue;
                }

                if (c == aspa)
                {
                    // aspa dobrada ('' ou "" ou ``) = aspa literal
                    if (i + 1 < s.Length && s[i + 1] == aspa)
                    {
                        i += 2;
                        continue;
                    }

                    return i + 1;
                }

                i++;
            }

            return s.Length;
        }

        private static void Emitir(List<string> comandos, StringBuilder atual)
        {
            string cmd = atual.ToString().Trim();
            atual.Length = 0;

            if (cmd.Length == 0)
            {
                return;
            }

            // So comentario /* */ (sem /*! */) e espaco? Nao e comando.
            if (RegexComentarioBloco.Replace(cmd, "").Trim().Length == 0)
            {
                return;
            }

            comandos.Add(RemoverDefiner(cmd));
        }

        public static string RemoverDefiner(string comando)
        {
            // Rapido: so mexe em CREATE ... (procedure/function/trigger/view/event)
            if (comando.IndexOf("DEFINER", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return comando;
            }

            Match create = Regex.Match(comando, @"^\s*(/\*.*?\*/\s*)*CREATE\b", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!create.Success)
            {
                return comando;
            }

            // So o primeiro DEFINER (o do cabecalho do CREATE), nunca dentro do corpo
            string resultado = RegexDefiner.Replace(comando, "", 1);
            if (ReferenceEquals(resultado, comando) || resultado == comando)
            {
                resultado = RegexDefinerCurrentUser.Replace(comando, "", 1);
            }

            return resultado;
        }
    }
}

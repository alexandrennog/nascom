using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace NasAtualizacao
{
    /// <summary>
    /// O arquivo "versao.xml" publicado na nuvem (um por canal: producao / teste).
    /// Diz qual e a versao mais nova, qual pacote baixar, o SHA-256 dele e se a
    /// atualizacao e obrigatoria. Vem ASSINADO com a chave privada da Nascom: o
    /// sistema so aceita se a assinatura bater com a chave publica embutida nele
    /// (ChavePublica.cs) -- assim, mesmo que alguem consiga trocar arquivos no S3,
    /// nao consegue fazer os clientes instalarem um pacote falso.
    /// </summary>
    public sealed class Manifesto
    {
        public const string Formato = "nascomercio-atualizacao-v1";

        public string Canal { get; set; }
        public string Versao { get; set; }
        public string Arquivo { get; set; }
        public long Tamanho { get; set; }
        public string Sha256 { get; set; }
        public bool Obrigatoria { get; set; }

        /// <summary>Quem estiver ABAIXO desta versao e obrigado a atualizar (vazio = ninguem).</summary>
        public string VersaoMinima { get; set; }

        public DateTime DataPublicacao { get; set; }
        public string Notas { get; set; }

        /// <summary>Assinatura RSA (SHA-256, PKCS#1) do TextoAssinado(), em Base64.</summary>
        public string Assinatura { get; set; }

        /// <summary>
        /// Texto exato que e assinado. Todos os campos entram -- trocar qualquer um
        /// (inclusive o canal ou as notas) invalida a assinatura.
        /// </summary>
        public string TextoAssinado()
        {
            var sb = new StringBuilder();
            sb.Append(Formato).Append('\n');
            sb.Append("canal=").Append(Canal ?? "").Append('\n');
            sb.Append("versao=").Append(Versao ?? "").Append('\n');
            sb.Append("arquivo=").Append(Arquivo ?? "").Append('\n');
            sb.Append("tamanho=").Append(Tamanho.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("sha256=").Append((Sha256 ?? "").ToLowerInvariant()).Append('\n');
            sb.Append("obrigatoria=").Append(Obrigatoria ? "S" : "N").Append('\n');
            sb.Append("versaoMinima=").Append(VersaoMinima ?? "").Append('\n');
            sb.Append("data=").Append(DataPublicacao.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)).Append('\n');
            sb.Append("notas=").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(NotasNormalizadas(Notas)))).Append('\n');
            return sb.ToString();
        }

        /// <summary>
        /// O XML troca \r\n por \n e descarta texto so de espacos ao ler. Para a assinatura
        /// feita no publicador bater com a conferida no cliente, as notas entram sempre
        /// normalizadas (quebras = \n, sem espacos nas pontas).
        /// </summary>
        public static string NotasNormalizadas(string notas)
        {
            return (notas ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Trim();
        }

        public byte[] BytesAssinados()
        {
            return Encoding.UTF8.GetBytes(TextoAssinado());
        }

        /// <summary>A atualizacao e obrigatoria para quem esta na versaoAtual?</summary>
        public bool ObrigatoriaPara(Version versaoAtual)
        {
            if (Obrigatoria)
            {
                return true;
            }

            Version minima;
            if (!string.IsNullOrWhiteSpace(VersaoMinima) && Version.TryParse(VersaoMinima, out minima))
            {
                return versaoAtual < minima;
            }

            return false;
        }

        public Version VersaoComoVersion()
        {
            Version v;
            return Version.TryParse(Versao, out v) ? v : null;
        }

        // ------------------------------------------------------------------ XML

        public string ParaXml()
        {
            var cfg = new XmlWriterSettings();
            cfg.Indent = true;
            cfg.Encoding = new UTF8Encoding(false);
            cfg.NewLineChars = "\r\n";

            using (var ms = new MemoryStream())
            {
                using (XmlWriter w = XmlWriter.Create(ms, cfg))
                {
                    w.WriteStartDocument();
                    w.WriteComment(" Gerado pelo NasPublicador. NAO EDITE A MAO: qualquer mudanca invalida a assinatura. ");
                    w.WriteStartElement("atualizacao");
                    w.WriteAttributeString("formato", Formato);
                    w.WriteElementString("canal", Canal ?? "");
                    w.WriteElementString("versao", Versao ?? "");
                    w.WriteElementString("arquivo", Arquivo ?? "");
                    w.WriteElementString("tamanho", Tamanho.ToString(CultureInfo.InvariantCulture));
                    w.WriteElementString("sha256", (Sha256 ?? "").ToLowerInvariant());
                    w.WriteElementString("obrigatoria", Obrigatoria ? "S" : "N");
                    w.WriteElementString("versaoMinima", VersaoMinima ?? "");
                    w.WriteElementString("data", DataPublicacao.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
                    w.WriteElementString("notas", Notas ?? "");
                    w.WriteElementString("assinatura", Assinatura ?? "");
                    w.WriteEndElement();
                    w.WriteEndDocument();
                }

                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static Manifesto DeXml(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                throw new InvalidDataException("Arquivo de versao vazio.");
            }

            var cfg = new XmlReaderSettings();
            cfg.DtdProcessing = DtdProcessing.Prohibit;
            cfg.XmlResolver = null;

            var doc = new XmlDocument();
            doc.XmlResolver = null;
            using (var sr = new StringReader(xml.TrimStart('﻿')))
            using (XmlReader r = XmlReader.Create(sr, cfg))
            {
                doc.Load(r);
            }

            XmlElement raiz = doc.DocumentElement;
            if (raiz == null || raiz.Name != "atualizacao" || raiz.GetAttribute("formato") != Formato)
            {
                throw new InvalidDataException("Arquivo de versao em formato desconhecido.");
            }

            var m = new Manifesto();
            m.Canal = Texto(raiz, "canal");
            m.Versao = Texto(raiz, "versao");
            m.Arquivo = Texto(raiz, "arquivo");
            m.Tamanho = long.Parse(Texto(raiz, "tamanho"), CultureInfo.InvariantCulture);
            m.Sha256 = Texto(raiz, "sha256").ToLowerInvariant();
            m.Obrigatoria = Texto(raiz, "obrigatoria") == "S";
            m.VersaoMinima = Texto(raiz, "versaoMinima");
            m.DataPublicacao = DateTime.ParseExact(Texto(raiz, "data"), "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            m.Notas = Texto(raiz, "notas");
            m.Assinatura = Texto(raiz, "assinatura");
            return m;
        }

        private static string Texto(XmlElement raiz, string nome)
        {
            XmlNode n = raiz.SelectSingleNode(nome);
            return n == null ? "" : n.InnerText;
        }

        /// <summary>
        /// Validacoes de formato (independentes da assinatura). Lanca excecao se algo
        /// estiver fora do esperado.
        /// </summary>
        public void ValidarCampos()
        {
            if (VersaoComoVersion() == null)
            {
                throw new InvalidDataException("Versao invalida no arquivo de versao: " + Versao);
            }

            if (string.IsNullOrWhiteSpace(Arquivo) || Arquivo.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 ||
                Arquivo.Contains("..") || !Arquivo.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Nome de pacote invalido no arquivo de versao: " + Arquivo);
            }

            if (Tamanho <= 0)
            {
                throw new InvalidDataException("Tamanho de pacote invalido.");
            }

            if (Sha256 == null || Sha256.Length != 64)
            {
                throw new InvalidDataException("SHA-256 invalido no arquivo de versao.");
            }

            foreach (char c in Sha256)
            {
                if (!Uri.IsHexDigit(c))
                {
                    throw new InvalidDataException("SHA-256 invalido no arquivo de versao.");
                }
            }
        }
    }
}

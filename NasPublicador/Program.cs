using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using NasAtualizacao;

namespace NasPublicador
{
    /// <summary>
    /// NasPublicador.exe -- ferramenta da NASCOM (nao vai para o cliente) que publica
    /// uma versao nova do Nascomercio para a atualizacao automatica.
    ///
    ///   NasPublicador gerar-chaves
    ///   NasPublicador publicar [--canal producao|teste] [--notas "texto"] [--obrigatoria]
    ///                          [--versao-minima 2.3.2.0] [--sem-envio] [--saida pasta]
    ///                          [--origem <bin\Debug do nascomercio>] [--chave <chave_privada.xml>]
    ///      (sem --origem/--chave usa nascom\nascomercio\bin\Debug e nascom\segredos\chave_privada.xml)
    ///   NasPublicador conferir [--canal producao]
    ///
    /// Configuracao (bucket, regiao) no NasPublicador.exe.config; chaves AWS do PUBLICADOR
    /// no publicador.segredos.config (nascom\segredos, fora do Git).
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Ajuda();
                return 1;
            }

            try
            {
                var a = new Argumentos(args);
                switch (args[0].ToLowerInvariant())
                {
                    case "gerar-chaves":
                        return GerarChaves(a);
                    case "publicar":
                        return Publicar(a);
                    case "conferir":
                        return Conferir(a);
                    default:
                        Ajuda();
                        return 1;
                }
            }
            catch (Exception ex)
            {
                Erro(ex.Message);
                return 2;
            }
        }

        private static void Ajuda()
        {
            Console.WriteLine("NasPublicador - publica versoes do Nascomercio para a atualizacao automatica");
            Console.WriteLine();
            Console.WriteLine("  gerar-chaves [--pasta <dir>] [--fonte <caminho do ChavePublica.cs>]");
            Console.WriteLine("      Cria o par de chaves (uma vez so). Padrao: pasta nascom\\segredos");
            Console.WriteLine();
            Console.WriteLine("  publicar [--origem <pasta bin\\Debug do nascomercio>] [--chave <chave_privada.xml>]");
            Console.WriteLine("      Sem --origem usa nascom\\nascomercio\\bin\\Debug; sem --chave usa nascom\\segredos\\chave_privada.xml");
            Console.WriteLine("           [--canal producao|teste] [--obrigatoria] [--versao-minima X.X.X.X]");
            Console.WriteLine("           [--notas \"o que mudou\"] [--saida <pasta>] [--sem-envio] [--forcar]");
            Console.WriteLine("      Gera o pacote .zip + versao.xml assinado e envia para o S3");
            Console.WriteLine("      (primeiro o .zip, depois o versao.xml).");
            Console.WriteLine();
            Console.WriteLine("  conferir [--canal producao]");
            Console.WriteLine("      Baixa o versao.xml publicado (HTTPS, como o cliente) e confere a assinatura.");
        }

        // ================================================================ gerar-chaves

        private static int GerarChaves(Argumentos a)
        {
            string pasta = a.Valor("--pasta") ?? PastaSegredos() ??
                           Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "nascom-chaves");
            Directory.CreateDirectory(pasta);

            string privada = Path.Combine(pasta, "chave_privada.xml");
            string publica = Path.Combine(pasta, "chave_publica.xml");
            if (File.Exists(privada))
            {
                throw new InvalidOperationException(
                    "Ja existe " + privada + ". Gerar outra chave faz TODAS as instalacoes pararem de aceitar " +
                    "atualizacoes. Se for mesmo isso, apague/mova o arquivo antes.");
            }

            string xmlPrivada, xmlPublica;
            Assinatura.GerarChaves(out xmlPrivada, out xmlPublica);
            File.WriteAllText(privada, xmlPrivada, new UTF8Encoding(false));
            File.WriteAllText(publica, xmlPublica, new UTF8Encoding(false));

            Ok("Chaves criadas em " + pasta);
            Console.WriteLine("  chave_privada.xml -> GUARDE EM LUGAR SEGURO. Nunca no Git, no S3 ou no cliente.");
            Console.WriteLine("  chave_publica.xml -> vai dentro do sistema (NasAtualizacao\\ChavePublica.cs).");

            string fonte = a.Valor("--fonte");
            if (fonte != null)
            {
                AtualizarChavePublicaCs(fonte, xmlPublica);
                Ok("ChavePublica.cs atualizado: " + fonte + " (recompile a solucao).");
            }
            else
            {
                Console.WriteLine();
                Console.WriteLine("Cole isto na constante Xml de NasAtualizacao\\ChavePublica.cs:");
                Console.WriteLine(xmlPublica);
            }

            return 0;
        }

        private static void AtualizarChavePublicaCs(string arquivo, string xmlPublica)
        {
            string texto = File.ReadAllText(arquivo);
            const string marca = "public const string Xml = ";
            int i = texto.IndexOf(marca, StringComparison.Ordinal);
            int fim = i < 0 ? -1 : texto.IndexOf(';', i);
            if (i < 0 || fim < 0)
            {
                throw new InvalidDataException("Nao achei 'public const string Xml = ...;' em " + arquivo);
            }

            string novo = texto.Substring(0, i) + marca + "\"" + xmlPublica.Replace("\"", "\\\"") + "\"" + texto.Substring(fim);
            File.WriteAllText(arquivo, novo, new UTF8Encoding(true));
        }

        // ================================================================ publicar

        private static int Publicar(Argumentos a)
        {
            string origem = a.Valor("--origem") ?? OrigemPadrao();
            string arqChave = a.Valor("--chave") ?? ChavePrivadaPadrao();
            Info("Origem: " + origem);
            Info("Chave:  " + arqChave);
            string canal = (a.Valor("--canal") ?? VerificadorAtualizacao.CanalPadrao).ToLowerInvariant();
            bool semEnvio = a.Tem("--sem-envio");
            bool forcar = a.Tem("--forcar");
            string exe = a.Valor("--exe") ?? "nascomercio.exe";

            origem = Path.GetFullPath(origem).TrimEnd('\\', '/');
            if (!Directory.Exists(origem))
            {
                throw new DirectoryNotFoundException("Pasta de origem nao existe: " + origem);
            }

            if (!System.Text.RegularExpressions.Regex.IsMatch(canal, "^[a-z0-9_-]{1,30}$"))
            {
                throw new ArgumentException("Canal invalido: " + canal);
            }

            // ---- conferencias da pasta de origem
            string caminhoExe = Path.Combine(origem, exe);
            if (!File.Exists(caminhoExe))
            {
                throw new FileNotFoundException("Nao achei " + exe + " em " + origem + " (compilou?)");
            }

            foreach (string necessario in new[] { VerificadorAtualizacao.NomeAtualizador, "NasAtualizacao.dll" })
            {
                if (!File.Exists(Path.Combine(origem, necessario)))
                {
                    throw new FileNotFoundException(
                        necessario + " nao esta em " + origem + ". Sem ele as PROXIMAS atualizacoes param de funcionar.");
                }
            }

            Version versao = AssemblyName.GetAssemblyName(caminhoExe).Version;
            Info("Versao do " + exe + ": " + versao + "   (AssemblyVersion em nascomercio\\My Project\\AssemblyInfo.vb)");

            // ---- chave privada x chave publica embutida
            string xmlPrivada = File.ReadAllText(arqChave).Trim().TrimStart('\uFEFF');
            string publicaDaPrivada = PublicaDe(xmlPrivada);
            string publicaEmbutida = ChavePublicaEmbutida(origem);
            if (string.IsNullOrWhiteSpace(publicaEmbutida))
            {
                Aviso("A NasAtualizacao.dll desta versao esta SEM chave publica (ChavePublica.cs vazio):");
                Aviso("os clientes com esta versao NAO vao conseguir receber as proximas atualizacoes.");
                if (!forcar)
                {
                    throw new InvalidOperationException("Preencha ChavePublica.cs e recompile (ou use --forcar).");
                }
            }
            else if (!MesmaChave(publicaEmbutida, publicaDaPrivada))
            {
                throw new InvalidOperationException(
                    "A chave privada informada NAO corresponde a chave publica embutida na NasAtualizacao.dll. " +
                    "Os clientes recusariam esta publicacao.");
            }

            // ---- versao ja publicada
            ConfigS3 cfg = null;
            if (!semEnvio)
            {
                cfg = ConfigS3.Ler();
                Manifesto publicado = LerPublicado(cfg, canal);
                if (publicado != null)
                {
                    Info("Publicado hoje no canal '" + canal + "': " + publicado.Versao + " (" + publicado.DataPublicacao.ToString("dd/MM/yyyy HH:mm") + ")");
                    Version vp = publicado.VersaoComoVersion();
                    if (vp != null && versao <= vp)
                    {
                        throw new InvalidOperationException(
                            "A versao " + versao + " nao e maior que a publicada (" + vp + "). Aumente o AssemblyVersion " +
                            "(nascomercio\\My Project\\AssemblyInfo.vb), recompile e publique de novo. Os clientes nunca voltam versao.");
                    }
                }
                else
                {
                    Info("Nenhuma versao publicada ainda no canal '" + canal + "'.");
                }
            }

            // ---- pacote
            string saida = Path.GetFullPath(a.Valor("--saida") ?? Path.Combine("publicacao", canal));
            Directory.CreateDirectory(saida);
            string nomeZip = "nascomercio-" + versao + ".zip";
            string zip = Path.Combine(saida, nomeZip);
            List<string> ignorados = CriarZip(origem, zip, saida);

            var m = new Manifesto();
            m.Canal = canal;
            m.Versao = versao.ToString();
            m.Arquivo = nomeZip;
            m.Tamanho = new FileInfo(zip).Length;
            m.Sha256 = Assinatura.Sha256Arquivo(zip);
            m.Obrigatoria = a.Tem("--obrigatoria");
            m.VersaoMinima = a.Valor("--versao-minima") ?? "";
            m.DataPublicacao = DateTime.Now;
            m.Notas = Manifesto.NotasNormalizadas(a.Valor("--notas"));

            Version vmin;
            if (m.VersaoMinima.Length > 0 && !Version.TryParse(m.VersaoMinima, out vmin))
            {
                throw new ArgumentException("--versao-minima invalida: " + m.VersaoMinima);
            }

            m.ValidarCampos();
            m.Assinatura = Assinatura.Assinar(m.BytesAssinados(), xmlPrivada);
            if (!Assinatura.Verificar(m.BytesAssinados(), m.Assinatura, publicaDaPrivada))
            {
                throw new CryptographicException("A assinatura gerada nao confere (chave corrompida?).");
            }

            string manifesto = Path.Combine(saida, "versao.xml");
            File.WriteAllText(manifesto, m.ParaXml(), new UTF8Encoding(false));

            // Confere o ARQUIVO gerado do jeito que o cliente vai ler (XML -> campos ->
            // assinatura): pega qualquer diferenca de ida e volta do XML.
            Manifesto relido = Manifesto.DeXml(File.ReadAllText(manifesto, Encoding.UTF8));
            relido.ValidarCampos();
            if (relido.TextoAssinado() != m.TextoAssinado() ||
                !Assinatura.Verificar(relido.BytesAssinados(), relido.Assinatura, publicaDaPrivada))
            {
                throw new CryptographicException("O versao.xml gerado nao confere ao ser lido de volta. Nada foi enviado.");
            }

            Ok("Pacote: " + zip + " (" + (m.Tamanho / 1024.0 / 1024.0).ToString("0.0") + " MB)");
            Info("SHA-256: " + m.Sha256);
            Info("Arquivos do cliente que ficaram fora do pacote: " + ignorados.Count);
            foreach (string ig in ignorados)
            {
                Console.WriteLine("    - " + ig);
            }

            Ok("versao.xml assinado: " + manifesto);

            if (semEnvio)
            {
                Aviso("--sem-envio: nada foi enviado. Para publicar, envie primeiro o .zip e DEPOIS o versao.xml para");
                Aviso("  s3://<bucket>/<prefixo>/" + canal + "/");
                return 0;
            }

            // ---- envio: primeiro o pacote, depois o versao.xml (quem baixar o versao.xml
            //      novo sempre encontra o pacote la)
            Enviar(cfg, canal, zip, nomeZip, manifesto, m);
            Ok("Versao " + m.Versao + " publicada no canal '" + canal + "'" + (m.Obrigatoria ? " (OBRIGATORIA)" : "") + ".");
            Info("Os computadores recebem na proxima vez que abrirem o sistema.");
            return 0;
        }

        private static List<string> CriarZip(string origem, string zip, string saida)
        {
            var ignorados = new List<string>();
            if (File.Exists(zip))
            {
                File.Delete(zip);
            }

            using (FileStream fs = File.Create(zip))
            using (var arquivo = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string caminho in Directory.GetFiles(origem, "*", SearchOption.AllDirectories))
                {
                    // Se a pasta de saida ficar dentro da origem, nao empacota publicacoes antigas
                    if (caminho.StartsWith(saida.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string rel = caminho.Substring(origem.Length).TrimStart('\\', '/').Replace('/', '\\');
                    if (Protecao.EhProtegido(rel) || rel.StartsWith("app.publish\\", StringComparison.OrdinalIgnoreCase))
                    {
                        ignorados.Add(rel);
                        continue;
                    }

                    arquivo.CreateEntryFromFile(caminho, rel.Replace('\\', '/'), CompressionLevel.Optimal);
                }
            }

            return ignorados;
        }

        // ================================================================ conferir

        private static int Conferir(Argumentos a)
        {
            string canal = (a.Valor("--canal") ?? VerificadorAtualizacao.CanalPadrao).ToLowerInvariant();
            string urlBase = a.Valor("--url-base") ?? ConfigurationManager.AppSettings["AtualizacaoUrlBase"];
            if (string.IsNullOrWhiteSpace(urlBase))
            {
                urlBase = VerificadorAtualizacao.UrlBasePadrao;
            }

            string url = urlBase.TrimEnd('/') + "/" + canal + "/versao.xml";
            Info("Baixando " + url);
            VerificadorAtualizacao.HabilitarTls12();
            string xml;
            using (var wc = new System.Net.WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                xml = wc.DownloadString(url);
            }

            Manifesto m = Manifesto.DeXml(xml);
            m.ValidarCampos();
            Info("Versao publicada: " + m.Versao + " | pacote " + m.Arquivo + " | obrigatoria " + (m.Obrigatoria ? "S" : "N") +
                 " | " + m.DataPublicacao.ToString("dd/MM/yyyy HH:mm"));

            if (string.IsNullOrWhiteSpace(ChavePublica.Xml))
            {
                Aviso("Este NasPublicador foi compilado sem chave publica: nao da para conferir a assinatura.");
                return 1;
            }

            if (!Assinatura.Verificar(m.BytesAssinados(), m.Assinatura, ChavePublica.Xml))
            {
                Erro("Assinatura NAO confere: os clientes vao recusar esta versao.");
                return 2;
            }

            Ok("Assinatura confere.");

            string urlZip = urlBase.TrimEnd('/') + "/" + canal + "/" + Uri.EscapeDataString(m.Arquivo);
            string temp = Path.Combine(Path.GetTempPath(), "naspublicador_" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                Info("Baixando o pacote para conferir o SHA-256...");
                using (var wc = new System.Net.WebClient())
                {
                    wc.DownloadFile(urlZip, temp);
                }

                if (new FileInfo(temp).Length != m.Tamanho || !Assinatura.HashIgual(Assinatura.Sha256Arquivo(temp), m.Sha256))
                {
                    Erro("O pacote publicado NAO confere com o versao.xml.");
                    return 2;
                }

                Ok("Pacote confere (tamanho e SHA-256). Publicacao OK.");
                return 0;
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        // ================================================================ S3

        private sealed class ConfigS3
        {
            public string Bucket;
            public string Prefixo;
            public string Regiao;
            public string AccessKey;
            public string SecretKey;

            public static ConfigS3 Ler()
            {
                var c = new ConfigS3();
                c.Bucket = Config("PublicadorBucket", "nascom-atualizacoes");
                c.Prefixo = Config("PublicadorPrefixo", "nascomercio").Trim('/');
                c.Regiao = Config("PublicadorAwsRegiao", "us-east-1");
                c.AccessKey = Config("PublicadorAwsAccessKeyId", "");
                c.SecretKey = Config("PublicadorAwsSecretAccessKey", "");
                return c;
            }

            public AmazonS3Client Cliente()
            {
                RegionEndpoint regiao = RegionEndpoint.GetBySystemName(Regiao);
                if (AccessKey.Length > 0 && SecretKey.Length > 0)
                {
                    return new AmazonS3Client(new BasicAWSCredentials(AccessKey, SecretKey), regiao);
                }

                // Sem chave no config: usa o perfil padrao da AWS na maquina (aws configure)
                return new AmazonS3Client(regiao);
            }

            public string Chave(string canal, string arquivo)
            {
                return (Prefixo.Length > 0 ? Prefixo + "/" : "") + canal + "/" + arquivo;
            }
        }

        private static string Config(string chave, string padrao)
        {
            string v = ConfigurationManager.AppSettings[chave];
            return string.IsNullOrWhiteSpace(v) ? padrao : v.Trim();
        }

        private static Manifesto LerPublicado(ConfigS3 cfg, string canal)
        {
            using (AmazonS3Client s3 = cfg.Cliente())
            {
                try
                {
                    using (GetObjectResponse r = s3.GetObject(cfg.Bucket, cfg.Chave(canal, "versao.xml")))
                    using (var sr = new StreamReader(r.ResponseStream, Encoding.UTF8))
                    {
                        return Manifesto.DeXml(sr.ReadToEnd());
                    }
                }
                catch (AmazonS3Exception ex)
                {
                    if (ex.StatusCode == System.Net.HttpStatusCode.NotFound || ex.ErrorCode == "NoSuchKey")
                    {
                        return null;
                    }

                    throw new InvalidOperationException("Erro ao ler a versao publicada no S3 (" + cfg.Bucket + "): " + ex.Message, ex);
                }
            }
        }

        private static void Enviar(ConfigS3 cfg, string canal, string zip, string nomeZip, string manifesto, Manifesto m)
        {
            using (AmazonS3Client s3 = cfg.Cliente())
            {
                string chaveZip = cfg.Chave(canal, nomeZip);
                Info("Enviando s3://" + cfg.Bucket + "/" + chaveZip + " ...");
                var pz = new PutObjectRequest();
                pz.BucketName = cfg.Bucket;
                pz.Key = chaveZip;
                pz.FilePath = zip;
                pz.ContentType = "application/zip";
                s3.PutObject(pz);

                // Confere se chegou inteiro antes de "ligar" a versao
                GetObjectMetadataResponse meta = s3.GetObjectMetadata(cfg.Bucket, chaveZip);
                if (meta.ContentLength != m.Tamanho)
                {
                    throw new IOException("O pacote no S3 ficou com tamanho diferente (" + meta.ContentLength + " x " + m.Tamanho + "). Publicacao interrompida.");
                }

                string chaveXml = cfg.Chave(canal, "versao.xml");
                Info("Enviando s3://" + cfg.Bucket + "/" + chaveXml + " ...");
                var px = new PutObjectRequest();
                px.BucketName = cfg.Bucket;
                px.Key = chaveXml;
                px.FilePath = manifesto;
                px.ContentType = "application/xml; charset=utf-8";
                px.Headers.CacheControl = "no-cache, no-store, max-age=0";
                s3.PutObject(px);
            }
        }

        // ================================================================ apoio

        private static string PublicaDe(string xmlPrivada)
        {
            using (var rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(xmlPrivada);
                if (rsa.PublicOnly)
                {
                    throw new CryptographicException("O arquivo de --chave tem so a chave PUBLICA. Informe a chave_privada.xml.");
                }

                return rsa.ToXmlString(false);
            }
        }

        private static bool MesmaChave(string xmlA, string xmlB)
        {
            using (var a = new RSACryptoServiceProvider())
            using (var b = new RSACryptoServiceProvider())
            {
                a.PersistKeyInCsp = false;
                b.PersistKeyInCsp = false;
                a.FromXmlString(xmlA);
                b.FromXmlString(xmlB);
                RSAParameters pa = a.ExportParameters(false);
                RSAParameters pb = b.ExportParameters(false);
                return Convert.ToBase64String(pa.Modulus) == Convert.ToBase64String(pb.Modulus) &&
                       Convert.ToBase64String(pa.Exponent) == Convert.ToBase64String(pb.Exponent);
            }
        }

        /// <summary>Le a chave publica da NasAtualizacao.dll QUE VAI NO PACOTE (nao a deste publicador).</summary>
        private static string ChavePublicaEmbutida(string origem)
        {
            string dll = Path.Combine(origem, "NasAtualizacao.dll");
            Assembly asm = Assembly.ReflectionOnlyLoadFrom(dll);
            Type t = asm.GetType("NasAtualizacao.ChavePublica", true);
            FieldInfo f = t.GetField("Xml", BindingFlags.Public | BindingFlags.Static);
            object valor = f == null ? null : f.GetRawConstantValue();
            return valor as string;
        }

        // ---------------------------------------------------------------- segredos

        /// <summary>
        /// Pasta nascom\segredos (fora do Git): sobe a partir da pasta do NasPublicador.exe
        /// (nascom\NasPublicador\bin\Debug) ate achar uma pasta "segredos". Null se nao achar.
        /// </summary>
        private static string PastaSegredos()
        {
            string configurada = ConfigurationManager.AppSettings["PublicadorPastaSegredos"];
            if (!string.IsNullOrWhiteSpace(configurada) && Directory.Exists(configurada.Trim()))
            {
                return Path.GetFullPath(configurada.Trim());
            }

            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
            {
                string candidata = Path.Combine(dir.FullName, "segredos");
                if (Directory.Exists(candidata))
                {
                    return candidata;
                }
            }

            return null;
        }

        private static string ChavePrivadaPadrao()
        {
            string segredos = PastaSegredos();
            if (segredos != null && File.Exists(Path.Combine(segredos, "chave_privada.xml")))
            {
                return Path.Combine(segredos, "chave_privada.xml");
            }

            // lugar antigo (antes da pasta segredos)
            string antiga = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "nascom-chaves", "chave_privada.xml");
            if (File.Exists(antiga))
            {
                return antiga;
            }

            throw new FileNotFoundException(
                "Nao achei a chave_privada.xml. Coloque ela em nascom\\segredos\\chave_privada.xml " +
                "(peca ao responsavel) ou informe --chave <caminho>.");
        }

        private static string OrigemPadrao()
        {
            string segredos = PastaSegredos();
            if (segredos != null)
            {
                string origem = Path.Combine(Path.GetDirectoryName(segredos), "nascomercio", "bin", "Debug");
                if (Directory.Exists(origem))
                {
                    return origem;
                }
            }

            throw new DirectoryNotFoundException(
                "Nao achei nascom\\nascomercio\\bin\\Debug. Compile a solucao ou informe --origem <pasta>.");
        }

        private static string Obrigatorio(Argumentos a, string nome)
        {
            string v = a.Valor(nome);
            if (string.IsNullOrWhiteSpace(v))
            {
                throw new ArgumentException("Informe " + nome + ". Rode sem parametros para ver a ajuda.");
            }

            return v;
        }

        private static void Ok(string s)
        {
            Cor(ConsoleColor.Green, "[OK] " + s);
        }

        private static void Info(string s)
        {
            Console.WriteLine("     " + s);
        }

        private static void Aviso(string s)
        {
            Cor(ConsoleColor.Yellow, "[!]  " + s);
        }

        private static void Erro(string s)
        {
            Cor(ConsoleColor.Red, "[ERRO] " + s);
        }

        private static void Cor(ConsoleColor c, string s)
        {
            ConsoleColor antes = Console.ForegroundColor;
            Console.ForegroundColor = c;
            Console.WriteLine(s);
            Console.ForegroundColor = antes;
        }
    }

    internal sealed class Argumentos
    {
        private readonly string[] args;

        public Argumentos(string[] args)
        {
            this.args = args;
        }

        public string Valor(string nome)
        {
            for (int i = 1; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], nome, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        public bool Tem(string nome)
        {
            for (int i = 1; i < args.Length; i++)
            {
                if (string.Equals(args[i], nome, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

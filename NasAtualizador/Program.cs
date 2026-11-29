using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using NasAtualizacao;

namespace NasAtualizador
{
    /// <summary>
    /// NasAtualizador.exe -- troca os arquivos do Nascomercio por uma versao nova.
    /// Nao e aberto pelo usuario: o proprio Nascomercio copia este .exe para a pasta
    /// temporaria do Windows e inicia ele com os parametros (ver VerificadorAtualizacao).
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            OpcoesAtualizacao opcoes;
            try
            {
                opcoes = OpcoesAtualizacao.Ler(args);
            }
            catch (Exception ex)
            {
                if (Array.IndexOf(args, "--silencioso") < 0)
                {
                    MessageBox.Show(ex.Message, "Atualizador do Nascomercio", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }

                return 1;
            }

            if (opcoes.Silencioso)
            {
                return new AplicadorAtualizacao(opcoes, new TelaSilenciosa()).Executar();
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var tela = new TelaAtualizacao(opcoes))
            {
                Application.Run(tela);
                return tela.Resultado;
            }
        }
    }

    internal sealed class TelaSilenciosa : ITelaAtualizacao
    {
        public void Status(string texto)
        {
            Console.WriteLine(texto);
        }

        public bool TentarNovamente(string texto)
        {
            Console.WriteLine("? " + texto);
            return false;
        }

        public void Aviso(string texto, bool erro)
        {
            Console.WriteLine((erro ? "ERRO: " : "") + texto);
        }

        public void Ocultar()
        {
            Console.WriteLine("(janela oculta)");
        }
    }

    internal sealed class TelaAtualizacao : Form, ITelaAtualizacao
    {
        private readonly OpcoesAtualizacao opcoes;
        private readonly Label rotulo = new Label();
        private readonly ProgressBar barra = new ProgressBar();

        private volatile bool trabalhando = true;

        public int Resultado { get; private set; }

        public TelaAtualizacao(OpcoesAtualizacao opcoes)
        {
            this.opcoes = opcoes;
            Resultado = 1;

            Text = "Atualizando o Nascomercio para a versão " + opcoes.Versao;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            ControlBox = false;
            MaximizeBox = false;
            MinimizeBox = false;
            TopMost = true;
            ClientSize = new Size(460, 100);

            var aviso = new Label();
            aviso.Text = "Não desligue o computador. O sistema abre sozinho ao terminar.";
            aviso.SetBounds(12, 10, 436, 20);

            rotulo.SetBounds(12, 36, 436, 20);
            rotulo.Text = "Iniciando...";

            barra.SetBounds(12, 64, 436, 22);
            barra.Style = ProgressBarStyle.Marquee;
            barra.MarqueeAnimationSpeed = 30;

            Controls.Add(aviso);
            Controls.Add(rotulo);
            Controls.Add(barra);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var t = new Thread(() =>
            {
                try
                {
                    Resultado = new AplicadorAtualizacao(opcoes, this).Executar();
                }
                catch (Exception ex)
                {
                    LogAtualizacao.Gravar(opcoes.Pasta, "[NasAtualizador] Erro inesperado: " + ex);
                    Aviso("Erro inesperado na atualização: " + ex.Message, true);
                    Resultado = 2;
                }

                trabalhando = false;
                NaTela(Close);
            });
            t.IsBackground = false;
            t.Start();
        }

        // Alt+F4 no meio da troca de arquivos deixaria a atualizacao pela metade
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (trabalhando && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                return;
            }

            base.OnFormClosing(e);
        }

        public void Status(string texto)
        {
            NaTela(() =>
            {
                rotulo.Text = texto;
                if (!Visible)
                {
                    Show(); // voltou a ter algo para mostrar (ex.: desfazendo)
                }
            });
        }

        public void Ocultar()
        {
            NaTela(Hide);
        }

        public bool TentarNovamente(string texto)
        {
            DialogResult r = DialogResult.Cancel;
            NaTela(() => r = MessageBox.Show(this, texto, Text, MessageBoxButtons.RetryCancel, MessageBoxIcon.Warning));
            return r == DialogResult.Retry;
        }

        public void Aviso(string texto, bool erro)
        {
            NaTela(() =>
            {
                if (!Visible)
                {
                    Show();
                }

                MessageBox.Show(this, texto, Text, MessageBoxButtons.OK, erro ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            });
        }

        // Nunca deixa um problema de tela interromper a troca de arquivos no meio
        private void NaTela(Action acao)
        {
            try
            {
                if (IsDisposed || Disposing)
                {
                    return;
                }

                if (InvokeRequired)
                {
                    Invoke(acao);
                }
                else
                {
                    acao();
                }
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }
    }
}
